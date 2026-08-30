using BaiduDiskPlugin.Application.Authentication;
using BaiduDiskPlugin.Application.Ports;
using BaiduDiskPlugin.Application.Transfers;
using BaiduDiskPlugin.Domain.RemoteFiles;

namespace BaiduDiskPlugin.Application.RemoteFiles;

public interface IRemoteFileCommandService
{
    Task<RemoteItem> CreateDirectoryAsync(RemotePath parent, string name, CancellationToken cancellationToken);
    Task<RemoteFileOperationResult> RenameAsync(RemotePath source, string newName, CancellationToken cancellationToken);
    Task<RemoteFileOperationResult> CopyAsync(RemotePath source, RemotePath destination, CancellationToken cancellationToken);
    Task<RemoteFileOperationResult> MoveAsync(RemotePath source, RemotePath destination, CancellationToken cancellationToken);
    Task DeleteAsync(RemotePath source, CancellationToken cancellationToken);
}

/// <summary>文件管理用例编排：只处理作用域、业务规则、认证重放语义和目录失效通知。</summary>
internal sealed class RemoteFileCommandService(
    IBaiduAccountSession session,
    IRemotePathScope scope,
    IBaiduFileManagementApi api,
    IRemoteDirectoryChangePublisher changes) : IRemoteFileCommandService
{
    public async Task<RemoteItem> CreateDirectoryAsync(RemotePath parent, string name, CancellationToken cancellationToken)
    {
        EnsureAuthenticated();
        scope.EnsureContains(parent);
        var path = parent.Combine(name);
        scope.EnsureContains(path);
        var result = await session.ExecuteAsync(
            (token, operationToken) => api.CreateDirectoryAsync(token, path, RemoteFileConflictPolicy.Fail, operationToken),
            replayAllowed: false, cancellationToken).ConfigureAwait(false);
        scope.EnsureContains(result.Path);
        changes.Publish(new RemoteDirectoryChanged(parent, Guid.Empty));
        return result;
    }

    public Task<RemoteFileOperationResult> RenameAsync(RemotePath source, string newName, CancellationToken cancellationToken) =>
        ExecuteSingleAsync(new(RemoteFileOperation.Rename, source, source.Parent, newName), cancellationToken);

    public Task<RemoteFileOperationResult> CopyAsync(RemotePath source, RemotePath destination, CancellationToken cancellationToken) =>
        ExecuteSingleAsync(new(RemoteFileOperation.Copy, source, destination, null, RemoteFileConflictPolicy.AutoRename), cancellationToken);

    public Task<RemoteFileOperationResult> MoveAsync(RemotePath source, RemotePath destination, CancellationToken cancellationToken)
    {
        if (destination == source || destination.Value.StartsWith(source.Value + "/", StringComparison.Ordinal))
            throw new ArgumentException("不能把目录移动到自身或其子目录。", nameof(destination));
        return ExecuteSingleAsync(new(RemoteFileOperation.Move, source, destination, null, RemoteFileConflictPolicy.Fail), cancellationToken);
    }

    public async Task DeleteAsync(RemotePath source, CancellationToken cancellationToken) =>
        _ = await ExecuteSingleAsync(new(RemoteFileOperation.Delete, source), cancellationToken).ConfigureAwait(false);

    private async Task<RemoteFileOperationResult> ExecuteSingleAsync(RemoteFileOperationRequest request, CancellationToken cancellationToken)
    {
        EnsureAuthenticated();
        scope.EnsureContains(request.Source);
        if (request.Source == scope.Root) throw new ArgumentException("不能修改或删除网盘根目录。", nameof(request));
        if (request.DestinationDirectory is { } destination) scope.EnsureContains(destination);
        if (request.NewName is { } name) _ = (request.Source.Parent ?? scope.Root).Combine(name);

        var results = await session.ExecuteAsync(
            (token, operationToken) => api.ExecuteAsync(token, [request], operationToken),
            replayAllowed: false, cancellationToken).ConfigureAwait(false);
        var result = results.Single();
        if (result.ActualPath is { } actual) scope.EnsureContains(actual);
        var oldParent = request.Source.Parent ?? scope.Root;
        changes.Publish(new RemoteDirectoryChanged(oldParent, Guid.Empty));
        if (request.DestinationDirectory is { } newParent && newParent != oldParent)
            changes.Publish(new RemoteDirectoryChanged(newParent, Guid.Empty));
        return result;
    }

    private void EnsureAuthenticated()
    {
        if (session.Snapshot.Account is null) throw new InvalidOperationException("请先登录百度网盘。");
    }
}
