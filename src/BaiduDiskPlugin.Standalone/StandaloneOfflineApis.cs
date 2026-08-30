using BaiduDiskPlugin.Application.Ports;
using BaiduDiskPlugin.Domain.Accounts;
using BaiduDiskPlugin.Domain.RemoteFiles;
using BaiduDiskPlugin.Domain.Transfers;

namespace BaiduDiskPlugin.Standalone;

/// <summary>
/// Standalone 默认离线 API：返回固定演示文件和查询结果，任何授权或真实传输都会失败关闭。
/// 只有开发者显式设置 BAIDU_NETDISK_STANDALONE_REAL_NETWORK=1 才保留真实 HTTP Adapter。
/// </summary>
internal sealed class StandaloneOfflineApis : IBaiduOAuthApi, IBaiduAccountApi, IBaiduRemoteFileApi, IBaiduFileManagementApi, IBaiduFileMetadataApi, IBaiduFileSearchApi, IBaiduSemanticSearchApi, IBaiduUploadApi, IBaiduDownloadApi
{
    private static InvalidOperationException Disabled() => new("Standalone 真实网络默认关闭，请显式启用开发开关。");
    public Task<DeviceCodeInfo> RequestDeviceCodeAsync(string appKey, CancellationToken cancellationToken) => Task.FromException<DeviceCodeInfo>(Disabled());
    public Task<TokenSet> ExchangeDeviceCodeAsync(string appKey, string secretKey, string deviceCode, CancellationToken cancellationToken) => Task.FromException<TokenSet>(Disabled());
    public Task<TokenSet> RefreshTokenAsync(string appKey, string secretKey, string refreshToken, CancellationToken cancellationToken) => Task.FromException<TokenSet>(Disabled());
    public Task<AccountInfo> GetAccountAsync(string accessToken, CancellationToken cancellationToken) => Task.FromException<AccountInfo>(Disabled());
    public Task<QuotaInfo> GetQuotaAsync(string accessToken, CancellationToken cancellationToken) => Task.FromException<QuotaInfo>(Disabled());
    public Task<RemotePage> ListAsync(string accessToken, RemotePath path, int start, int limit, RemoteSortField sort, bool descending, CancellationToken cancellationToken) =>
        Task.FromResult(new RemotePage(PreviewItems.Where(item => item.Path.Parent == path).Skip(start).Take(limit).ToArray(), start, limit, false));
    public Task<RemoteItem> CreateDirectoryAsync(string accessToken, RemotePath path, RemoteFileConflictPolicy conflictPolicy, CancellationToken cancellationToken) =>
        Task.FromResult(new RemoteItem(900, path, path.Value[(path.Value.LastIndexOf('/') + 1)..], 0, true, PreviewTime, null));
    public Task<IReadOnlyList<RemoteFileOperationResult>> ExecuteAsync(string accessToken, IReadOnlyList<RemoteFileOperationRequest> requests, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<RemoteFileOperationResult>>(requests.Select(request => new RemoteFileOperationResult(request.Source, PreviewActualPath(request))).ToArray());
    public Task<IReadOnlyList<RemoteFileDetails>> GetDetailsAsync(string accessToken, IReadOnlyList<long> fileSystemIds, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<RemoteFileDetails>>(PreviewItems.Where(item => fileSystemIds.Contains(item.FileSystemId)).Select(ToDetails).ToArray());
    public Task<RemotePage> ListCategoryAsync(string accessToken, RemotePath root, RemoteFileCategory category, string? extension, int start, int limit, CancellationToken cancellationToken)
    {
        var filtered = PreviewItems.Where(item => !item.IsDirectory && CategoryOf(item) == category
            && (string.IsNullOrWhiteSpace(extension) || item.Name.EndsWith($".{extension}", StringComparison.OrdinalIgnoreCase))).ToArray();
        return Task.FromResult(new RemotePage(filtered.Skip(start).Take(limit).ToArray(), start, limit, filtered.Length > start + limit));
    }
    public Task<RemoteCategoryCounts> GetCategoryCountsAsync(string accessToken, RemotePath root, CancellationToken cancellationToken) =>
        Task.FromResult(new RemoteCategoryCounts(Enum.GetValues<RemoteFileCategory>().ToDictionary(category => category,
            category => (long)PreviewItems.Count(item => !item.IsDirectory && CategoryOf(item) == category))));
    public Task<RemoteSearchPage> SearchAsync(string accessToken, RemotePath directory, string keyword, bool recursive, RemoteFileCategory? category, int page, int limit, CancellationToken cancellationToken)
    {
        var matches = PreviewItems.Where(item => item.Name.Contains(keyword, StringComparison.OrdinalIgnoreCase)
            && (category is null || CategoryOf(item) == category)).ToArray();
        return Task.FromResult(new RemoteSearchPage(matches, page, limit, false));
    }
    public Task<RemoteListAllPage> ListAllAsync(string accessToken, RemotePath root, long cursor, int limit, DateTimeOffset? createdAfter, DateTimeOffset? modifiedAfter, CancellationToken cancellationToken) =>
        Task.FromResult(new RemoteListAllPage(PreviewItems.Skip((int)Math.Min(cursor, int.MaxValue)).Take(limit).ToArray(), PreviewItems.Count, false));
    public Task<IReadOnlyList<SemanticSearchHit>> SearchAsync(string accessToken, long userId, RemotePath root, string query, RemoteFileCategory? category, int limit, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<SemanticSearchHit>>([new(ToDetails(PreviewItems[1]).ToItem(), RemoteFileCategory.Document,
            "这是 Standalone 固定的离线语义命中内容。", "离线摘要：季度项目复盘与预算。", null)]);
    public Task<UploadPrecreateResult> PrecreateAsync(string accessToken, RemotePath path, long size, IReadOnlyList<string> blockMd5, UploadConflictPolicy conflictPolicy, CancellationToken cancellationToken) => Task.FromException<UploadPrecreateResult>(Disabled());
    public Task<UploadRoute> LocateUploadAsync(string accessToken, RemotePath path, string uploadId, CancellationToken cancellationToken) => Task.FromException<UploadRoute>(Disabled());
    public Task<UploadSliceResult> UploadSliceAsync(string accessToken, UploadRoute route, RemotePath path, string uploadId, int partIndex, Stream content, long contentLength, CancellationToken cancellationToken) => Task.FromException<UploadSliceResult>(Disabled());
    public Task<UploadedFile> CreateAsync(string accessToken, RemotePath path, long size, string uploadId, IReadOnlyList<string> blockMd5, UploadConflictPolicy conflictPolicy, CancellationToken cancellationToken) => Task.FromException<UploadedFile>(Disabled());
    public Task<DownloadMetadata> GetMetadataAsync(string accessToken, long fileSystemId, CancellationToken cancellationToken) => Task.FromException<DownloadMetadata>(Disabled());
    public Task<DownloadOpenResult> OpenReadAsync(string accessToken, Uri downloadUri, long startOffset, CancellationToken cancellationToken) => Task.FromException<DownloadOpenResult>(Disabled());

    private static readonly DateTimeOffset PreviewTime = new(2026, 8, 30, 8, 0, 0, TimeSpan.Zero);
    private static readonly IReadOnlyList<RemoteItem> PreviewItems =
    [
        new(101, new RemotePath("/apps/myavalonia-preview/文档"), "文档", 0, true, PreviewTime, null),
        new(102, new RemotePath("/apps/myavalonia-preview/季度复盘.pdf"), "季度复盘.pdf", 2_400_000, false, PreviewTime, "preview-md5-document"),
        new(103, new RemotePath("/apps/myavalonia-preview/产品草图.png"), "产品草图.png", 860_000, false, PreviewTime.AddHours(-2), "preview-md5-image"),
        new(104, new RemotePath("/apps/myavalonia-preview/文档/预算说明.docx"), "预算说明.docx", 320_000, false, PreviewTime.AddDays(-1), "preview-md5-budget")
    ];

    private static RemotePath? PreviewActualPath(RemoteFileOperationRequest request) => request.Operation switch
    {
        RemoteFileOperation.Delete => null,
        RemoteFileOperation.Rename when request.NewName is not null => request.Source.Parent?.Combine(request.NewName),
        RemoteFileOperation.Copy or RemoteFileOperation.Move when request.DestinationDirectory is not null =>
            request.DestinationDirectory.Combine(request.NewName ?? request.Source.Value[(request.Source.Value.LastIndexOf('/') + 1)..]),
        _ => request.Source
    };

    private static RemoteFileCategory CategoryOf(RemoteItem item) => Path.GetExtension(item.Name).ToLowerInvariant() switch
    {
        ".png" or ".jpg" or ".jpeg" => RemoteFileCategory.Image,
        ".pdf" or ".doc" or ".docx" or ".txt" => RemoteFileCategory.Document,
        _ => RemoteFileCategory.Other
    };

    private static RemoteFileDetails ToDetails(RemoteItem item) => new(item.FileSystemId, item.Path, item.Name, item.Size,
        item.IsDirectory, PreviewTime.AddDays(-7), item.ModifiedAt, item.Md5, item.IsDirectory ? null : CategoryOf(item),
        item.Name.EndsWith(".png", StringComparison.OrdinalIgnoreCase) ? 1440 : null,
        item.Name.EndsWith(".png", StringComparison.OrdinalIgnoreCase) ? 900 : null,
        null, null);
}

internal static class StandalonePreviewDetailsExtensions
{
    public static RemoteItem ToItem(this RemoteFileDetails detail) => new(detail.FileSystemId, detail.Path, detail.Name,
        detail.Size, detail.IsDirectory, detail.ModifiedAt, detail.Md5);
}
