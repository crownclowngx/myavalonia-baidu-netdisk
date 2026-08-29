using BaiduDiskPlugin.Domain.RemoteFiles;

namespace BaiduDiskPlugin.Application.Transfers;

/// <summary>从 UI 选择单个本地文件的窄端口；Application 不接触 Avalonia Storage 类型。</summary>
public interface ILocalFilePicker
{
    Task<string?> PickSingleFileAsync(CancellationToken cancellationToken);
}

/// <summary>把一个已选择的本地文件转换为可持久化上传任务。</summary>
public interface IUploadSubmissionService
{
    Task<Guid> SubmitAsync(string localPath, RemotePath remoteDirectory, CancellationToken cancellationToken);
}

public sealed record RemoteDirectoryChanged(RemotePath Directory, Guid TransferTaskId);

/// <summary>上传成功后的最小目录失效通知；它不携带文件内容，也不认识任何 ViewModel。</summary>
public interface IRemoteDirectoryChangePublisher
{
    event EventHandler<RemoteDirectoryChanged>? Changed;
    void Publish(RemoteDirectoryChanged change);
}

internal sealed class RemoteDirectoryChangePublisher : IRemoteDirectoryChangePublisher
{
    public event EventHandler<RemoteDirectoryChanged>? Changed;
    public void Publish(RemoteDirectoryChanged change) => Changed?.Invoke(this, change);
}
