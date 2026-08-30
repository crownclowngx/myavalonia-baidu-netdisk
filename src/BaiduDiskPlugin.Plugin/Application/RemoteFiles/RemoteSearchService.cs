using BaiduDiskPlugin.Application.Authentication;
using BaiduDiskPlugin.Application.Common;
using BaiduDiskPlugin.Application.Ports;
using BaiduDiskPlugin.Domain.Errors;
using BaiduDiskPlugin.Domain.RemoteFiles;

namespace BaiduDiskPlugin.Application.RemoteFiles;

public interface IRemoteSearchService
{
    Task<RemoteSearchPage> SearchAsync(RemotePath directory, string keyword, bool recursive, RemoteFileCategory? category, int page, int limit, CancellationToken cancellationToken);
    Task<RemoteSessionIndexSnapshot> BuildNextIndexPageAsync(int limit, DateTimeOffset? createdAfter, DateTimeOffset? modifiedAfter, CancellationToken cancellationToken);
    IReadOnlyList<RemoteItem> SearchIndex(string keyword);
    RemoteSessionIndexSnapshot? CurrentIndex { get; }
    void InvalidateIndex();
}

/// <summary>搜索用例和会话索引的唯一协调者。</summary>
/// <remarks>
/// 这里同时执行路径边界、账号身份、频控和缓存失效，HTTP Adapter 只负责协议映射。索引采用朴素的
/// 内存字典，不引入数据库或复杂缓存框架；退出、换号、修改 RemoteRoot 或收到目录变化时即可整体丢弃。
/// </remarks>
internal sealed class RemoteSearchService : IRemoteSearchService, IDisposable
{
    private const int MaxListAllCallsPerMinute = 8;
    private readonly IBaiduAccountSession _session;
    private readonly IRemotePathScope _scope;
    private readonly IBaiduFileSearchApi _api;
    private readonly IClock _clock;
    private readonly object _gate = new();
    private readonly Queue<DateTimeOffset> _listAllCalls = new();
    private readonly Dictionary<long, RemoteItem> _indexedItems = [];
    private IndexIdentity? _identity;
    private long _cursor;
    private bool _hasMore = true;
    private bool _disposed;

    public RemoteSearchService(IBaiduAccountSession session, IRemotePathScope scope, IBaiduFileSearchApi api, IClock clock)
    {
        _session = session;
        _scope = scope;
        _api = api;
        _clock = clock;
        _session.Changed += OnSessionChanged;
    }

    public RemoteSessionIndexSnapshot? CurrentIndex
    {
        get
        {
            lock (_gate)
            {
                var identity = TryGetIdentity();
                if (identity is null || identity != _identity) return null;
                return Snapshot(identity);
            }
        }
    }

    public async Task<RemoteSearchPage> SearchAsync(RemotePath directory, string keyword, bool recursive, RemoteFileCategory? category, int page, int limit, CancellationToken cancellationToken)
    {
        var normalized = NormalizeKeyword(keyword);
        var identity = GetIdentity();
        _scope.EnsureContains(directory);
        var result = await _session.ExecuteAsync(
            (token, operationToken) => _api.SearchAsync(token, directory, normalized, recursive, category, page, limit, operationToken),
            replayAllowed: true,
            cancellationToken).ConfigureAwait(false);
        if (identity != GetIdentity())
            throw new InvalidOperationException("账号或应用根目录已变化，搜索结果已丢弃。");
        foreach (var item in result.Items) _scope.EnsureContains(item.Path);
        return result;
    }

    public async Task<RemoteSessionIndexSnapshot> BuildNextIndexPageAsync(int limit, DateTimeOffset? createdAfter, DateTimeOffset? modifiedAfter, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(limit, 1);
        var identity = GetIdentity();
        long cursor;
        lock (_gate)
        {
            EnsureIdentity(identity);
            if (!_hasMore) return Snapshot(identity);
            ReserveListAllCall();
            cursor = _cursor;
        }

        var page = await _session.ExecuteAsync(
            (token, operationToken) => _api.ListAllAsync(token, identity.Root, cursor, limit, createdAfter, modifiedAfter, operationToken),
            replayAllowed: true,
            cancellationToken).ConfigureAwait(false);
        foreach (var item in page.Items) _scope.EnsureContains(item.Path);

        lock (_gate)
        {
            // 网络返回期间若账号身份变化，迟到结果必须被抛弃，不能成为新账号的索引。
            if (identity != GetIdentity()) throw new InvalidOperationException("账号或应用根目录已变化，递归索引结果已丢弃。");
            EnsureIdentity(identity);
            foreach (var item in page.Items) _indexedItems[item.FileSystemId] = item;
            _cursor = page.NextCursor;
            _hasMore = page.HasMore;
            return Snapshot(identity);
        }
    }

    public IReadOnlyList<RemoteItem> SearchIndex(string keyword)
    {
        var normalized = NormalizeKeyword(keyword);
        lock (_gate)
        {
            var identity = GetIdentity();
            EnsureIdentity(identity);
            return _indexedItems.Values
                .Where(item => item.Name.Contains(normalized, StringComparison.OrdinalIgnoreCase))
                .OrderBy(item => item.Name, StringComparer.OrdinalIgnoreCase)
                .ToArray();
        }
    }

    public void InvalidateIndex()
    {
        lock (_gate) ClearIndex();
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _session.Changed -= OnSessionChanged;
        InvalidateIndex();
    }

    private static string NormalizeKeyword(string keyword)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(keyword);
        var normalized = keyword.Trim();
        if (normalized.Length > 255) throw new ArgumentOutOfRangeException(nameof(keyword), "搜索关键字不能超过 255 个字符。");
        return normalized;
    }

    private IndexIdentity GetIdentity() => TryGetIdentity()
        ?? throw new InvalidOperationException("登录后才能建立网盘会话索引。");

    private IndexIdentity? TryGetIdentity()
    {
        var snapshot = _session.Snapshot;
        return snapshot.Account is null ? null : new IndexIdentity(snapshot.Account.AccountId, snapshot.Account.Generation, _scope.Root);
    }

    private void EnsureIdentity(IndexIdentity identity)
    {
        if (_identity == identity) return;
        ClearIndex();
        _identity = identity;
    }

    private void ReserveListAllCall()
    {
        var threshold = _clock.UtcNow.AddMinutes(-1);
        while (_listAllCalls.TryPeek(out var timestamp) && timestamp <= threshold) _listAllCalls.Dequeue();
        if (_listAllCalls.Count >= MaxListAllCallsPerMinute)
            throw new BaiduApiException(BaiduErrorCategory.RateLimited, "递归索引已达到每分钟 8 次的安全频率，请稍后继续。");
        _listAllCalls.Enqueue(_clock.UtcNow);
    }

    private RemoteSessionIndexSnapshot Snapshot(IndexIdentity identity) =>
        new(identity.AccountId, identity.Generation, identity.Root, _indexedItems.Values.ToArray(), _cursor, _hasMore);

    private void OnSessionChanged(object? sender, AccountSessionSnapshot snapshot) => InvalidateIndex();

    private void ClearIndex()
    {
        _identity = null;
        _cursor = 0;
        _hasMore = true;
        _indexedItems.Clear();
        _listAllCalls.Clear();
    }

    private sealed record IndexIdentity(string AccountId, long Generation, RemotePath Root);
}
