using BaiduDiskPlugin.Application.Authentication;
using BaiduDiskPlugin.Application.Common;
using BaiduDiskPlugin.Domain.Transfers;

namespace BaiduDiskPlugin.Application.Transfers;

internal sealed class DownloadSubmissionService(IBaiduAccountSession session, IBaiduTransferCoordinator coordinator, IClock clock)
    : IDownloadSubmissionService
{
    public async Task<Guid> SubmitAsync(Domain.RemoteFiles.RemoteItem remoteFile, string localPath, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(remoteFile);
        ArgumentException.ThrowIfNullOrWhiteSpace(localPath);
        if (remoteFile.IsDirectory) throw new ArgumentException("目录不能作为单文件下载任务提交。", nameof(remoteFile));
        var account = session.Snapshot.Account ?? throw new InvalidOperationException("请先登录百度网盘。");
        var fullPath = Path.GetFullPath(localPath);
        var now = clock.UtcNow;
        var task = new TransferTaskRecord(
            Guid.NewGuid(), TransferDirection.Download, account.AccountId, account.Generation, remoteFile.Name,
            remoteFile.Path.Value, fullPath, remoteFile.FileSystemId, remoteFile.Size, Md5Digest.Normalize(remoteFile.Md5),
            TransferTaskStatus.Queued, 0, 0, 0, now, now, null, null);
        await coordinator.SubmitAsync(task, cancellationToken).ConfigureAwait(false);
        return task.Id;
    }
}
