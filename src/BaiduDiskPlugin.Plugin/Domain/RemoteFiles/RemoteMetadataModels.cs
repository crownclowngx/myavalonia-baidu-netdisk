namespace BaiduDiskPlugin.Domain.RemoteFiles;

public enum RemoteFileCategory
{
    Video = 1,
    Audio = 2,
    Image = 3,
    Document = 4,
    Application = 5,
    Other = 6,
    Torrent = 7
}

public sealed record RemoteFileDetails(
    long FileSystemId,
    RemotePath Path,
    string Name,
    long Size,
    bool IsDirectory,
    DateTimeOffset CreatedAt,
    DateTimeOffset ModifiedAt,
    string? Md5,
    RemoteFileCategory? Category,
    int? Width,
    int? Height,
    long? DurationSeconds,
    Uri? ThumbnailUri);

public sealed record RemoteCategoryCounts(IReadOnlyDictionary<RemoteFileCategory, long> Values);
