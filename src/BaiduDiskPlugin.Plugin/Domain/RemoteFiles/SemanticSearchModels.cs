namespace BaiduDiskPlugin.Domain.RemoteFiles;

public enum SemanticSearchCapability
{
    Unknown,
    Available,
    Unavailable,
    PermissionRequired,
    QuotaLimited
}

/// <summary>语义搜索命中；派生文本只允许保存在当前会话内。</summary>
public sealed record SemanticSearchHit(
    RemoteItem Item,
    RemoteFileCategory? Category,
    string? Content,
    string? Abstract,
    Uri? ThumbnailUri);
