using BaiduDiskPlugin.Application.Authentication;
using BaiduDiskPlugin.Application.Ports;
using BaiduDiskPlugin.Domain.RemoteFiles;

namespace BaiduDiskPlugin.Application.RemoteFiles;

public interface IRemoteMetadataQueryService
{
    Task<RemoteFileDetails> GetDetailsAsync(RemoteItem item, CancellationToken cancellationToken);
    Task<RemotePage> ListCategoryAsync(RemoteFileCategory category, string? extension, int start, int limit, CancellationToken cancellationToken);
    Task<RemoteCategoryCounts> GetCategoryCountsAsync(CancellationToken cancellationToken);
}

internal sealed class RemoteMetadataQueryService(
    IBaiduAccountSession session,
    IRemotePathScope scope,
    IBaiduFileMetadataApi api) : IRemoteMetadataQueryService
{
    public async Task<RemoteFileDetails> GetDetailsAsync(RemoteItem item, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(item);
        scope.EnsureContains(item.Path);
        var result = await session.ExecuteAsync(
            (token, operationToken) => api.GetDetailsAsync(token, [item.FileSystemId], operationToken),
            replayAllowed: true, cancellationToken).ConfigureAwait(false);
        var detail = result.Single();
        scope.EnsureContains(detail.Path);
        if (detail.FileSystemId != item.FileSystemId)
            throw new InvalidOperationException("百度返回的文件详情身份不一致。");
        return detail;
    }

    public async Task<RemotePage> ListCategoryAsync(RemoteFileCategory category, string? extension, int start, int limit, CancellationToken cancellationToken)
    {
        var normalizedExtension = string.IsNullOrWhiteSpace(extension) ? null : extension.Trim().TrimStart('.');
        if (normalizedExtension?.Any(character => !char.IsLetterOrDigit(character)) == true)
            throw new ArgumentException("扩展名筛选只能包含字母或数字。", nameof(extension));
        var page = await session.ExecuteAsync(
            (token, operationToken) => api.ListCategoryAsync(token, scope.Root, category, normalizedExtension, start, limit, operationToken),
            replayAllowed: true, cancellationToken).ConfigureAwait(false);
        foreach (var item in page.Items) scope.EnsureContains(item.Path);
        return page;
    }

    public Task<RemoteCategoryCounts> GetCategoryCountsAsync(CancellationToken cancellationToken) =>
        session.ExecuteAsync(
            (token, operationToken) => api.GetCategoryCountsAsync(token, scope.Root, operationToken),
            replayAllowed: true, cancellationToken);
}
