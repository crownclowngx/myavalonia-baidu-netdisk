using BaiduDiskPlugin.Domain.Accounts;
using BaiduDiskPlugin.Domain.RemoteFiles;
using BaiduDiskPlugin.Domain.Transfers;

namespace BaiduDiskPlugin.Application.Ports;

public interface IBaiduOAuthApi
{
    Task<DeviceCodeInfo> RequestDeviceCodeAsync(string appKey, CancellationToken cancellationToken);
    Task<TokenSet> ExchangeDeviceCodeAsync(string appKey, string secretKey, string deviceCode, CancellationToken cancellationToken);
    Task<TokenSet> RefreshTokenAsync(string appKey, string secretKey, string refreshToken, CancellationToken cancellationToken);
}

public interface IBaiduAccountApi
{
    Task<AccountInfo> GetAccountAsync(string accessToken, CancellationToken cancellationToken);
    Task<QuotaInfo> GetQuotaAsync(string accessToken, CancellationToken cancellationToken);
}

public interface IBaiduRemoteFileApi
{
    Task<RemotePage> ListAsync(
        string accessToken,
        RemotePath path,
        int start,
        int limit,
        RemoteSortField sort,
        bool descending,
        CancellationToken cancellationToken);
}

public interface IBaiduFileManagementApi
{
    Task<RemoteItem> CreateDirectoryAsync(string accessToken, RemotePath path, RemoteFileConflictPolicy conflictPolicy, CancellationToken cancellationToken);
    Task<IReadOnlyList<RemoteFileOperationResult>> ExecuteAsync(string accessToken, IReadOnlyList<RemoteFileOperationRequest> requests, CancellationToken cancellationToken);
}

public interface IBaiduFileMetadataApi
{
    Task<IReadOnlyList<RemoteFileDetails>> GetDetailsAsync(string accessToken, IReadOnlyList<long> fileSystemIds, CancellationToken cancellationToken);
    Task<RemotePage> ListCategoryAsync(string accessToken, RemotePath root, RemoteFileCategory category, string? extension, int start, int limit, CancellationToken cancellationToken);
    Task<RemoteCategoryCounts> GetCategoryCountsAsync(string accessToken, RemotePath root, CancellationToken cancellationToken);
}

public interface IBaiduFileSearchApi
{
    Task<RemoteSearchPage> SearchAsync(
        string accessToken,
        RemotePath directory,
        string keyword,
        bool recursive,
        RemoteFileCategory? category,
        int page,
        int limit,
        CancellationToken cancellationToken);

    Task<RemoteListAllPage> ListAllAsync(
        string accessToken,
        RemotePath root,
        long cursor,
        int limit,
        DateTimeOffset? createdAfter,
        DateTimeOffset? modifiedAfter,
        CancellationToken cancellationToken);
}

public interface IBaiduSemanticSearchApi
{
    Task<IReadOnlyList<SemanticSearchHit>> SearchAsync(
        string accessToken,
        long userId,
        RemotePath root,
        string query,
        RemoteFileCategory? category,
        int limit,
        CancellationToken cancellationToken);
}

public interface IBaiduUploadApi
{
    Task<UploadPrecreateResult> PrecreateAsync(string accessToken, RemotePath path, long size, IReadOnlyList<string> blockMd5, UploadConflictPolicy conflictPolicy, CancellationToken cancellationToken);
    Task<UploadRoute> LocateUploadAsync(string accessToken, RemotePath path, string uploadId, CancellationToken cancellationToken);
    Task<UploadSliceResult> UploadSliceAsync(string accessToken, UploadRoute route, RemotePath path, string uploadId, int partIndex, Stream content, long contentLength, CancellationToken cancellationToken);
    Task<UploadedFile> CreateAsync(string accessToken, RemotePath path, long size, string uploadId, IReadOnlyList<string> blockMd5, UploadConflictPolicy conflictPolicy, CancellationToken cancellationToken);
}

public interface IBaiduDownloadApi
{
    Task<DownloadMetadata> GetMetadataAsync(string accessToken, long fileSystemId, CancellationToken cancellationToken);
    Task<DownloadOpenResult> OpenReadAsync(string accessToken, Uri downloadUri, long startOffset, CancellationToken cancellationToken);
}
