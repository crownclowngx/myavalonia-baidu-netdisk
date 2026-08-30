using BaiduDiskPlugin.Application.Authentication;
using BaiduDiskPlugin.Application.Common;
using BaiduDiskPlugin.Application.RemoteFiles;
using BaiduDiskPlugin.Domain.RemoteFiles;
using BaiduDiskPlugin.Domain.Transfers;

namespace BaiduDiskPlugin.Application.Transfers;

/// <summary>校验账号与本地文件事实，并把上传意图交给通用 Coordinator。</summary>
internal sealed class UploadSubmissionService(
    IBaiduAccountSession session,
    IBaiduTransferCoordinator coordinator,
    IClock clock,
    IRemotePathScope? pathScope = null,
    IUploadPlanFactory? planFactory = null)
    : IUploadSubmissionService
{
    private readonly IRemotePathScope _pathScope = pathScope ?? new AccountRemotePathScope(session);
    private readonly IUploadPlanFactory _planFactory = planFactory ?? new UploadPlanFactory();

    public async Task<Guid> SubmitAsync(string localPath, RemotePath remoteDirectory, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(localPath);
        ArgumentNullException.ThrowIfNull(remoteDirectory);
        var account = session.Snapshot.Account ?? throw new InvalidOperationException("请先登录百度网盘。");
        // 提交时先校验目录，组合文件名后再校验最终路径。双重校验看似重复，但能让未来替换
        // Combine 规则时仍保持写操作 fail-closed，不会仅凭 UI 当前路径就信任持久化任务。
        _pathScope.EnsureContains(remoteDirectory);
        var file = new FileInfo(localPath);
        if (!file.Exists) throw new FileNotFoundException("选择的本地文件不存在。", localPath);
        _planFactory.Create(account, file.Length);
        var remotePath = remoteDirectory.Combine(file.Name);
        _pathScope.EnsureContains(remotePath);
        var now = clock.UtcNow;
        var task = new TransferTaskRecord(
            Guid.NewGuid(), TransferDirection.Upload, account.AccountId, account.Generation, file.Name,
            file.FullName, remotePath.Value, null, file.Length, null, TransferTaskStatus.Queued,
            0, 0, 0, now, now, null, null);
        await coordinator.SubmitAsync(task, cancellationToken).ConfigureAwait(false);
        return task.Id;
    }
}
