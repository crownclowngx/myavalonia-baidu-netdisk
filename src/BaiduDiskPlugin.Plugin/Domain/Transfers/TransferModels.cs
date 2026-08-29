using BaiduDiskPlugin.Domain.RemoteFiles;
using BaiduDiskPlugin.Domain.Errors;

namespace BaiduDiskPlugin.Domain.Transfers;

public enum TransferDirection { Upload, Download }

public enum TransferTaskStatus
{
    Queued,
    Running,
    WaitingForAuthentication,
    Cancelling,
    Completed,
    Failed,
    Interrupted
}

public sealed record UploadRequest(string LocalPath, RemotePath RemotePath, string AccountId, long AccountGeneration);

public sealed record DownloadRequest(
    long FileSystemId,
    string FileName,
    long Size,
    string? Md5,
    string LocalPath,
    string AccountId,
    long AccountGeneration);

public sealed record UploadPrecreateResult(string UploadId, IReadOnlyList<int> MissingParts, bool RapidUploadSucceeded);

public sealed record UploadSliceResult(string Md5);

public sealed record UploadedFile(long FileSystemId, RemotePath Path, long Size, string? Md5);

public sealed record DownloadMetadata(long FileSystemId, string FileName, long Size, string? Md5, Uri DownloadUri);

/// <summary>允许跨进程持久化的传输事实；刻意不包含 access token 或 dlink。</summary>
public sealed record TransferTaskRecord(
    Guid Id,
    TransferDirection Direction,
    string AccountId,
    long AccountGeneration,
    string DisplayName,
    string Source,
    string Target,
    long? RemoteFileSystemId,
    long TotalBytes,
    string? ExpectedMd5,
    TransferTaskStatus Status,
    long TransferredBytes,
    double BytesPerSecond,
    int Attempt,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    BaiduErrorCategory? ErrorCategory,
    string? SafeError);
