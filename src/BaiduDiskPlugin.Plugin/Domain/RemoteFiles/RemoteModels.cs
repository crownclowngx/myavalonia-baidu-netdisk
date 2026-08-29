namespace BaiduDiskPlugin.Domain.RemoteFiles;

/// <summary>经过标准化的百度网盘绝对路径值对象。</summary>
/// <remarks>
/// 路径标准化集中在这里，避免 HTTP、Document、上传器和下载器分别实现略有差异的规则。
/// 值对象保存未进行 URL 编码的业务路径；编码只能由 HTTP 适配器在 query 边界完成。
/// </remarks>
public sealed record RemotePath
{
    public static RemotePath Root { get; } = new("/");

    public string Value { get; }

    public RemotePath(string value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(value);
        if (!value.StartsWith('/'))
        {
            throw new ArgumentException("远端路径必须以 / 开头。", nameof(value));
        }

        if (value.Contains('\\'))
        {
            throw new ArgumentException("远端路径不能包含反斜杠。", nameof(value));
        }

        var segments = value.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (segments.Any(segment => segment is "." or ".."))
        {
            throw new ArgumentException("远端路径不能包含 . 或 .. 段。", nameof(value));
        }

        Value = segments.Length == 0 ? "/" : "/" + string.Join('/', segments);
    }

    public RemotePath? Parent => Value == "/"
        ? null
        : new RemotePath(Value[..Value.LastIndexOf('/')].NullIfEmpty("/"));

    public RemotePath Combine(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        if (name.Contains('/') || name.Contains('\\') || name is "." or "..")
        {
            throw new ArgumentException("远端文件名不能包含路径分隔符或相对路径段。", nameof(name));
        }

        return new RemotePath(Value == "/" ? $"/{name}" : $"{Value}/{name}");
    }

    public override string ToString() => Value;
}

internal static class StringPathExtensions
{
    public static string NullIfEmpty(this string value, string fallback) =>
        string.IsNullOrEmpty(value) ? fallback : value;
}

public sealed record RemoteItem(
    long FileSystemId,
    RemotePath Path,
    string Name,
    long Size,
    bool IsDirectory,
    DateTimeOffset ModifiedAt,
    string? Md5);

public sealed record RemotePage(
    IReadOnlyList<RemoteItem> Items,
    int Start,
    int Limit,
    bool HasMore);

public enum RemoteSortField
{
    Name,
    Time,
    Size
}
