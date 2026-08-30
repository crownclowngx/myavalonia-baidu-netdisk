namespace BaiduDiskPlugin.Domain.RemoteFiles;

/// <summary>关键词搜索的服务端分页结果。</summary>
public sealed record RemoteSearchPage(
    IReadOnlyList<RemoteItem> Items,
    int Page,
    int Limit,
    bool HasMore);

/// <summary>递归列表的一页结果，下一页位置只采用服务端返回的游标。</summary>
public sealed record RemoteListAllPage(
    IReadOnlyList<RemoteItem> Items,
    long NextCursor,
    bool HasMore);

/// <summary>只存在于当前进程内的受控索引快照。</summary>
/// <remarks>
/// 快照不包含 Token，也不持久化文件名或路径。AccountId、Generation 与 RemoteRoot 共同组成
/// 索引身份，防止账号切换后复用上一账号的用户内容。
/// </remarks>
public sealed record RemoteSessionIndexSnapshot(
    string AccountId,
    long AccountGeneration,
    RemotePath Root,
    IReadOnlyList<RemoteItem> Items,
    long NextCursor,
    bool HasMore);
