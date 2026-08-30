using System.Diagnostics;
using System.Security.Cryptography;
using BaiduDiskPlugin.Application.Authentication;
using BaiduDiskPlugin.Application.Common;
using BaiduDiskPlugin.Application.Ports;
using BaiduDiskPlugin.Application.Transfers;
using BaiduDiskPlugin.Domain.Errors;
using BaiduDiskPlugin.Domain.Transfers;

namespace BaiduDiskPlugin.Infrastructure.Transfers;

/// <summary>以固定缓冲区流式下载、校验并原子发布单个文件。</summary>
internal sealed class BaiduDownloadExecutor(IBaiduAccountSession session, IBaiduDownloadApi downloadApi) : ITransferTaskExecutor
{
    internal const int BufferSize = 128 * 1024;
    public TransferDirection Direction => TransferDirection.Download;

    public async Task<TransferExecutionResult> ExecuteAsync(TransferTaskRecord task, IProgress<TransferProgress> progress, CancellationToken cancellationToken)
    {
        EnsureAccount(task);
        if (task.RemoteFileSystemId is not { } fileSystemId)
            throw new BaiduApiException(BaiduErrorCategory.Validation, "下载任务缺少远端文件身份。");
        var metadata = await session.ExecuteAsync(
            (token, operationToken) => downloadApi.GetMetadataAsync(token, fileSystemId, operationToken),
            replayAllowed: true,
            cancellationToken).ConfigureAwait(false);
        ValidateMetadata(task, metadata);

        var requestedPath = Path.GetFullPath(task.Target);
        var directory = Path.GetDirectoryName(requestedPath)
            ?? throw new BaiduApiException(BaiduErrorCategory.Validation, "下载保存路径没有有效目录。");
        Directory.CreateDirectory(directory);
        var temporaryPath = Path.Combine(directory, $".{Path.GetFileName(requestedPath)}.{task.Id:N}.part");
        TryDelete(temporaryPath);
        try
        {
            // dlink 只存在于本方法栈和 HTTP Adapter 内，不进入任务、日志、异常或最终文件名。
            await using var source = await session.ExecuteAsync(
                (token, operationToken) => downloadApi.OpenReadAsync(token, metadata.DownloadUri, operationToken),
                replayAllowed: false,
                cancellationToken).ConfigureAwait(false);
            await using var destination = new FileStream(
                temporaryPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, BufferSize,
                FileOptions.Asynchronous | FileOptions.SequentialScan | FileOptions.WriteThrough);
            using var md5 = IncrementalHash.CreateHash(HashAlgorithmName.MD5);
            var buffer = new byte[BufferSize];
            long transferred = 0;
            var stopwatch = Stopwatch.StartNew();
            while (true)
            {
                var read = await source.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
                if (read == 0) break;
                await destination.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
                md5.AppendData(buffer, 0, read);
                transferred += read;
                progress.Report(new TransferProgress(
                    transferred, metadata.Size,
                    stopwatch.Elapsed.TotalSeconds <= 0 ? 0 : transferred / stopwatch.Elapsed.TotalSeconds));
            }
            await destination.FlushAsync(cancellationToken).ConfigureAwait(false);
            destination.Flush(flushToDisk: true);
            if (transferred != metadata.Size)
                throw new BaiduApiException(BaiduErrorCategory.Integrity, "下载文件长度校验失败。");
            var actualMd5 = Convert.ToHexString(md5.GetHashAndReset()).ToLowerInvariant();
            var expectedMd5 = Md5Digest.Normalize(metadata.Md5) ?? Md5Digest.Normalize(task.ExpectedMd5);
            if (expectedMd5 is not null && !string.Equals(actualMd5, expectedMd5, StringComparison.Ordinal))
                throw new BaiduApiException(BaiduErrorCategory.Integrity, "下载文件 MD5 校验失败。");

            await destination.DisposeAsync().ConfigureAwait(false);
            var publishedPath = PublishWithoutOverwrite(temporaryPath, requestedPath);
            return new TransferExecutionResult(publishedPath);
        }
        finally
        {
            // 失败、取消、校验错误和原子发布异常都不能遗留 .part。
            TryDelete(temporaryPath);
        }
    }

    private void EnsureAccount(TransferTaskRecord task)
    {
        var account = session.Snapshot.Account;
        if (account is null || account.AccountId != task.AccountId || account.Generation != task.AccountGeneration)
            throw new BaiduApiException(BaiduErrorCategory.Authentication, "任务所属账号已变化，请重新提交。");
    }

    private static void ValidateMetadata(TransferTaskRecord task, DownloadMetadata metadata)
    {
        if (metadata.FileSystemId != task.RemoteFileSystemId || metadata.Size != task.TotalBytes)
            throw new BaiduApiException(BaiduErrorCategory.Integrity, "远端文件事实已变化，请重新提交下载。");
        var submittedMd5 = Md5Digest.Normalize(task.ExpectedMd5);
        var currentMd5 = Md5Digest.Normalize(metadata.Md5);
        if (submittedMd5 is not null && currentMd5 is not null
            && !string.Equals(submittedMd5, currentMd5, StringComparison.Ordinal))
            throw new BaiduApiException(BaiduErrorCategory.Integrity, "远端文件 MD5 已变化，请重新提交下载。");
    }

    private static string PublishWithoutOverwrite(string temporaryPath, string requestedPath)
    {
        var directory = Path.GetDirectoryName(requestedPath)!;
        var name = Path.GetFileNameWithoutExtension(requestedPath);
        var extension = Path.GetExtension(requestedPath);
        for (var index = 0; index < 10_000; index++)
        {
            var candidate = index == 0 ? requestedPath : Path.Combine(directory, $"{name} ({index}){extension}");
            try
            {
                File.Move(temporaryPath, candidate, overwrite: false);
                return candidate;
            }
            catch (IOException) when (File.Exists(candidate))
            {
                // 在检查与 Move 之间仍可能出现竞争；继续尝试下一个编号，绝不使用 overwrite。
            }
        }
        throw new IOException("无法为下载文件找到可用名称。");
    }

    private static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
