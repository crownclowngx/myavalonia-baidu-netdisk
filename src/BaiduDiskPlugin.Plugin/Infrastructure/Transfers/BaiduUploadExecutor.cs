using System.Diagnostics;
using System.Security.Cryptography;
using BaiduDiskPlugin.Application.Authentication;
using BaiduDiskPlugin.Application.Common;
using BaiduDiskPlugin.Application.Ports;
using BaiduDiskPlugin.Application.RemoteFiles;
using BaiduDiskPlugin.Application.Transfers;
using BaiduDiskPlugin.Domain.Accounts;
using BaiduDiskPlugin.Domain.Errors;
using BaiduDiskPlugin.Domain.RemoteFiles;
using BaiduDiskPlugin.Domain.Transfers;

namespace BaiduDiskPlugin.Infrastructure.Transfers;

/// <summary>执行百度上传链；单次内存上限由账号对应的 4/16/32 MiB 分片计划决定。</summary>
internal sealed class BaiduUploadExecutor(
    IBaiduAccountSession session,
    IBaiduUploadApi uploadApi,
    IBaiduRemoteFileApi remoteFileApi,
    IRemoteDirectoryChangePublisher changes,
    IRemotePathScope? pathScope = null,
    IUploadPlanFactory? planFactory = null) : ITransferTaskExecutor
{
    private readonly IRemotePathScope _pathScope = pathScope ?? new AccountRemotePathScope(session);
    private readonly IUploadPlanFactory _planFactory = planFactory ?? new UploadPlanFactory();
    internal const int PartSize = 4 * 1024 * 1024;
    public TransferDirection Direction => TransferDirection.Upload;

    public async Task<TransferExecutionResult> ExecuteAsync(TransferTaskRecord task, IProgress<TransferProgress> progress, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(task);
        var account = EnsureAccount(task);
        var destination = new RemotePath(task.Target);
        _pathScope.EnsureContains(destination);
        var directory = destination.Parent ?? RemotePath.Root;
        _pathScope.EnsureContains(directory);
        var original = CaptureFile(task.Source);
        if (original.Length != task.TotalBytes) throw ChangedFile();
        var plan = _planFactory.Create(account, original.Length);

        var blockMd5 = await CalculateBlockMd5Async(task.Source, original, plan.PartSize, cancellationToken).ConfigureAwait(false);
        EnsureUnchanged(task.Source, original);
        var precreate = await session.ExecuteAsync(
            (token, operationToken) => uploadApi.PrecreateAsync(
                token, destination, original.Length, blockMd5, UploadConflictPolicy.AutoRename, operationToken),
            replayAllowed: true,
            cancellationToken).ConfigureAwait(false);

        if (precreate.RapidUploadSucceeded)
        {
            EnsureUnchanged(task.Source, original);
            changes.Publish(new RemoteDirectoryChanged(directory, task.Id));
            return new TransferExecutionResult();
        }
        if (string.IsNullOrWhiteSpace(precreate.UploadId))
            throw new BaiduApiException(BaiduErrorCategory.Validation, "百度服务未返回 uploadid。");
        var route = await session.ExecuteAsync(
            (token, operationToken) => uploadApi.LocateUploadAsync(token, destination, precreate.UploadId, operationToken),
            replayAllowed: true,
            cancellationToken).ConfigureAwait(false);

        var stopwatch = Stopwatch.StartNew();
        long transferred = 0;
        foreach (var partIndex in precreate.MissingParts.Distinct().Order())
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (partIndex < 0 || partIndex >= blockMd5.Count)
                throw new BaiduApiException(BaiduErrorCategory.Validation, "百度服务返回了无效分片序号。");
            EnsureUnchanged(task.Source, original);
            var content = await ReadPartAsync(task.Source, partIndex, original.Length, plan.PartSize, cancellationToken).ConfigureAwait(false);
            await using var stream = new MemoryStream(content, writable: false);
            var uploaded = await session.ExecuteAsync(
                (token, operationToken) => uploadApi.UploadSliceAsync(
                    token, route, destination, precreate.UploadId, partIndex, stream, content.LongLength, operationToken),
                replayAllowed: true,
                cancellationToken).ConfigureAwait(false);
            if (!string.Equals(uploaded.Md5, blockMd5[partIndex], StringComparison.OrdinalIgnoreCase))
                throw new BaiduApiException(BaiduErrorCategory.Integrity, $"第 {partIndex} 个分片校验失败。");
            transferred += content.LongLength;
            progress.Report(new TransferProgress(
                Math.Min(original.Length, transferred), original.Length,
                stopwatch.Elapsed.TotalSeconds <= 0 ? 0 : transferred / stopwatch.Elapsed.TotalSeconds));
        }

        EnsureUnchanged(task.Source, original);
        RemotePath? actualPath = null;
        try
        {
            var created = await session.ExecuteAsync(
                (token, operationToken) => uploadApi.CreateAsync(
                    token, destination, original.Length, precreate.UploadId, blockMd5,
                    UploadConflictPolicy.AutoRename, operationToken),
                // create 的结果若在响应前丢失，重放会制造歧义；只允许下方目录核对。
                replayAllowed: false,
                cancellationToken).ConfigureAwait(false);
            // 自动重命名时服务端返回路径可能与请求路径不同，因此不能再要求完全相等；但返回路径
            // 必须仍在同一父目录和 RemoteRoot 内，大小也必须一致，否则按完整性错误失败关闭。
            _pathScope.EnsureContains(created.Path);
            if (created.Path.Parent != directory || created.Size != original.Length)
                throw new BaiduApiException(BaiduErrorCategory.Integrity, "百度创建结果与上传文件事实不一致。");
            actualPath = created.Path;
        }
        catch (Exception exception) when (exception is BaiduApiException && !cancellationToken.IsCancellationRequested)
        {
            if (!await ReconcileAsync(destination, original.Length, blockMd5, cancellationToken).ConfigureAwait(false)) throw;
        }

        changes.Publish(new RemoteDirectoryChanged(directory, task.Id));
        return new TransferExecutionResult(actualPath?.Value);
    }

    private AccountSnapshot EnsureAccount(TransferTaskRecord task)
    {
        var account = session.Snapshot.Account;
        if (account is null || account.AccountId != task.AccountId || account.Generation != task.AccountGeneration)
            throw new BaiduApiException(BaiduErrorCategory.Authentication, "任务所属账号已变化，请重新提交。");
        return account;
    }

    private async Task<bool> ReconcileAsync(RemotePath destination, long length, IReadOnlyList<string> blockMd5, CancellationToken cancellationToken)
    {
        var directory = destination.Parent ?? RemotePath.Root;
        var start = 0;
        for (var pageNumber = 0; pageNumber < 20; pageNumber++)
        {
            var page = await session.ExecuteAsync(
                (token, operationToken) => remoteFileApi.ListAsync(token, directory, start, 1000, RemoteSortField.Name, false, operationToken),
                replayAllowed: true,
                cancellationToken).ConfigureAwait(false);
            var match = page.Items.FirstOrDefault(item => item.Path == destination && !item.IsDirectory);
            if (match is not null)
            {
                var wholeMd5 = blockMd5.Count == 1 ? blockMd5[0] : null;
                return match.Size == length && (wholeMd5 is null || match.Md5 is null || string.Equals(match.Md5, wholeMd5, StringComparison.OrdinalIgnoreCase));
            }
            if (!page.HasMore) return false;
            start += Math.Max(1, page.Limit);
        }
        return false;
    }

    private static async Task<IReadOnlyList<string>> CalculateBlockMd5Async(string path, FileFacts original, int partSize, CancellationToken cancellationToken)
    {
        var hashes = new List<string>();
        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, partSize, FileOptions.Asynchronous | FileOptions.SequentialScan);
        var buffer = new byte[partSize];
        while (true)
        {
            var count = await ReadAtMostAsync(stream, buffer, cancellationToken).ConfigureAwait(false);
            if (count == 0) break;
            hashes.Add(Convert.ToHexString(MD5.HashData(buffer.AsSpan(0, count))).ToLowerInvariant());
        }
        if (hashes.Count == 0) hashes.Add(Convert.ToHexString(MD5.HashData(ReadOnlySpan<byte>.Empty)).ToLowerInvariant());
        EnsureUnchanged(path, original);
        return hashes;
    }

    private static async Task<byte[]> ReadPartAsync(string path, int partIndex, long totalLength, int partSize, CancellationToken cancellationToken)
    {
        var offset = checked((long)partIndex * partSize);
        var length = (int)Math.Min(partSize, Math.Max(0, totalLength - offset));
        var result = new byte[length];
        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, partSize, FileOptions.Asynchronous | FileOptions.RandomAccess);
        stream.Position = offset;
        var read = 0;
        while (read < length)
        {
            var count = await stream.ReadAsync(result.AsMemory(read, length - read), cancellationToken).ConfigureAwait(false);
            if (count == 0) throw ChangedFile();
            read += count;
        }
        return result;
    }

    private static async Task<int> ReadAtMostAsync(Stream stream, byte[] buffer, CancellationToken cancellationToken)
    {
        var read = 0;
        while (read < buffer.Length)
        {
            var count = await stream.ReadAsync(buffer.AsMemory(read), cancellationToken).ConfigureAwait(false);
            if (count == 0) break;
            read += count;
        }
        return read;
    }

    private static FileFacts CaptureFile(string path)
    {
        var info = new FileInfo(path);
        if (!info.Exists) throw new FileNotFoundException("待上传文件不存在。", path);
        return new FileFacts(info.Length, info.LastWriteTimeUtc);
    }

    private static void EnsureUnchanged(string path, FileFacts expected)
    {
        var current = CaptureFile(path);
        if (current != expected) throw ChangedFile();
    }

    private static BaiduApiException ChangedFile() =>
        new(BaiduErrorCategory.LocalIo, "本地文件在上传期间发生变化，请重新提交。");

    private sealed record FileFacts(long Length, DateTime LastWriteTimeUtc);
}
