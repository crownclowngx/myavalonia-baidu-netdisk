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

/// <summary>
/// 下载执行所需的最小远端事实。
/// </summary>
/// <remarks>
/// 文件名不属于 filemetas 下载链的必要事实：用户提交任务时已经从目录列表冻结了显示名称和最终保存路径，
/// 而百度的 filemetas 响应在不同文件类型或账号下不保证返回 server_filename。把可选展示字段放进必填模型，
/// 会让本来具备 fs_id、大小和 dlink 的合法响应被错误拒绝，因此这里刻意只保留校验与下载真正需要的字段。
/// </remarks>
public sealed record DownloadMetadata(long FileSystemId, long Size, string? Md5, Uri DownloadUri);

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
