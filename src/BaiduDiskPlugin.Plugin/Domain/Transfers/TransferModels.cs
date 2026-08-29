using BaiduDiskPlugin.Domain.RemoteFiles;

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
