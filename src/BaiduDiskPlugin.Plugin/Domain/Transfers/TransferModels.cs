using BaiduDiskPlugin.Domain.RemoteFiles;
using BaiduDiskPlugin.Domain.Errors;

namespace BaiduDiskPlugin.Domain.Transfers;

public enum TransferDirection { Upload, Download }

/// <summary>上传目标已存在时采用的策略；默认值刻意选择不覆盖用户已有文件。</summary>
public enum UploadConflictPolicy
{
    AutoRename,
    Overwrite
}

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

/// <summary>根据账号等级冻结的单次上传边界。</summary>
public sealed record UploadPlan(int PartSize, long MaximumFileSize, int MaximumParts);

/// <summary>locateupload 返回并通过安全校验的短期上传服务地址。</summary>
public sealed record UploadRoute(Uri Server);

/// <summary>
/// 下载执行所需的最小远端事实。
/// </summary>
/// <remarks>
/// 文件名不属于 filemetas 下载链的必要事实：用户提交任务时已经从目录列表冻结了显示名称和最终保存路径，
/// 而百度的 filemetas 响应在不同文件类型或账号下不保证返回 server_filename。把可选展示字段放进必填模型，
/// 会让本来具备 fs_id、大小和 dlink 的合法响应被错误拒绝，因此这里刻意只保留校验与下载真正需要的字段。
/// </remarks>
public sealed record DownloadMetadata(long FileSystemId, long Size, string? Md5, Uri DownloadUri);

/// <summary>下载响应及服务端实际接受的起点；内容流由调用方负责释放。</summary>
public sealed record DownloadOpenResult(Stream Content, long StartOffset, bool IsPartial);

/// <summary>集中判断百度返回的字符串能否作为标准 MD5 摘要参与完整性校验。</summary>
internal static class Md5Digest
{
    /// <summary>
    /// 仅接受 32 位十六进制摘要并规范为小写；缺失或包含非十六进制字符时返回 <see langword="null"/>。
    /// </summary>
    /// <remarks>
    /// 真实服务可能在 md5 字段返回不可作为文件摘要使用的值。此时长度仍是硬校验，但不能拿无效字符串
    /// 与本地真实 MD5 比较，否则文件已经完整下载也会被永久误判为损坏。
    /// </remarks>
    public static string? Normalize(string? value)
    {
        if (value is null || value.Length != 32) return null;
        foreach (var character in value)
        {
            if (character is not (>= '0' and <= '9')
                and not (>= 'a' and <= 'f')
                and not (>= 'A' and <= 'F'))
                return null;
        }
        return value.ToLowerInvariant();
    }
}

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
