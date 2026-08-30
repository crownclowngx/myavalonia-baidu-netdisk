using BaiduDiskPlugin.Application.Ports;
using BaiduDiskPlugin.Domain.Accounts;
using BaiduDiskPlugin.Domain.RemoteFiles;
using BaiduDiskPlugin.Domain.Transfers;

namespace BaiduDiskPlugin.Standalone;

/// <summary>
/// Standalone 默认离线 API：目录可预览空态，任何授权或传输都会失败关闭。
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
        Task.FromResult(new RemotePage([], start, limit, false));
    public Task<RemoteItem> CreateDirectoryAsync(string accessToken, RemotePath path, RemoteFileConflictPolicy conflictPolicy, CancellationToken cancellationToken) => Task.FromException<RemoteItem>(Disabled());
    public Task<IReadOnlyList<RemoteFileOperationResult>> ExecuteAsync(string accessToken, IReadOnlyList<RemoteFileOperationRequest> requests, CancellationToken cancellationToken) => Task.FromException<IReadOnlyList<RemoteFileOperationResult>>(Disabled());
    public Task<IReadOnlyList<RemoteFileDetails>> GetDetailsAsync(string accessToken, IReadOnlyList<long> fileSystemIds, CancellationToken cancellationToken) => Task.FromException<IReadOnlyList<RemoteFileDetails>>(Disabled());
    public Task<RemotePage> ListCategoryAsync(string accessToken, RemotePath root, RemoteFileCategory category, string? extension, int start, int limit, CancellationToken cancellationToken) => Task.FromException<RemotePage>(Disabled());
    public Task<RemoteCategoryCounts> GetCategoryCountsAsync(string accessToken, RemotePath root, CancellationToken cancellationToken) => Task.FromException<RemoteCategoryCounts>(Disabled());
    public Task<RemoteSearchPage> SearchAsync(string accessToken, RemotePath directory, string keyword, bool recursive, RemoteFileCategory? category, int page, int limit, CancellationToken cancellationToken) => Task.FromException<RemoteSearchPage>(Disabled());
    public Task<RemoteListAllPage> ListAllAsync(string accessToken, RemotePath root, long cursor, int limit, DateTimeOffset? createdAfter, DateTimeOffset? modifiedAfter, CancellationToken cancellationToken) => Task.FromException<RemoteListAllPage>(Disabled());
    public Task<IReadOnlyList<SemanticSearchHit>> SearchAsync(string accessToken, long userId, RemotePath root, string query, RemoteFileCategory? category, int limit, CancellationToken cancellationToken) => Task.FromException<IReadOnlyList<SemanticSearchHit>>(Disabled());
    public Task<UploadPrecreateResult> PrecreateAsync(string accessToken, RemotePath path, long size, IReadOnlyList<string> blockMd5, UploadConflictPolicy conflictPolicy, CancellationToken cancellationToken) => Task.FromException<UploadPrecreateResult>(Disabled());
    public Task<UploadRoute> LocateUploadAsync(string accessToken, RemotePath path, string uploadId, CancellationToken cancellationToken) => Task.FromException<UploadRoute>(Disabled());
    public Task<UploadSliceResult> UploadSliceAsync(string accessToken, UploadRoute route, RemotePath path, string uploadId, int partIndex, Stream content, long contentLength, CancellationToken cancellationToken) => Task.FromException<UploadSliceResult>(Disabled());
    public Task<UploadedFile> CreateAsync(string accessToken, RemotePath path, long size, string uploadId, IReadOnlyList<string> blockMd5, UploadConflictPolicy conflictPolicy, CancellationToken cancellationToken) => Task.FromException<UploadedFile>(Disabled());
    public Task<DownloadMetadata> GetMetadataAsync(string accessToken, long fileSystemId, CancellationToken cancellationToken) => Task.FromException<DownloadMetadata>(Disabled());
    public Task<DownloadOpenResult> OpenReadAsync(string accessToken, Uri downloadUri, long startOffset, CancellationToken cancellationToken) => Task.FromException<DownloadOpenResult>(Disabled());
}
