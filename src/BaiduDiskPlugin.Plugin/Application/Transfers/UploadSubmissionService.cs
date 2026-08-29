using BaiduDiskPlugin.Application.Authentication;
using BaiduDiskPlugin.Application.Common;
using BaiduDiskPlugin.Domain.RemoteFiles;
using BaiduDiskPlugin.Domain.Transfers;

namespace BaiduDiskPlugin.Application.Transfers;

/// <summary>校验账号与本地文件事实，并把上传意图交给通用 Coordinator。</summary>
internal sealed class UploadSubmissionService(IBaiduAccountSession session, IBaiduTransferCoordinator coordinator, IClock clock)
    : IUploadSubmissionService
{
    public async Task<Guid> SubmitAsync(string localPath, RemotePath remoteDirectory, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(localPath);
        ArgumentNullException.ThrowIfNull(remoteDirectory);
        var account = session.Snapshot.Account ?? throw new InvalidOperationException("请先登录百度网盘。");
        var file = new FileInfo(localPath);
        if (!file.Exists) throw new FileNotFoundException("选择的本地文件不存在。", localPath);
        var remotePath = remoteDirectory.Combine(file.Name);
        var now = clock.UtcNow;
        var task = new TransferTaskRecord(
            Guid.NewGuid(), TransferDirection.Upload, account.AccountId, account.Generation, file.Name,
            file.FullName, remotePath.Value, null, file.Length, null, TransferTaskStatus.Queued,
            0, 0, 0, now, now, null, null);
        await coordinator.SubmitAsync(task, cancellationToken).ConfigureAwait(false);
        return task.Id;
    }
}
