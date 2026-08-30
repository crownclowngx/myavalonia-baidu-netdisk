using BaiduDiskPlugin.Application.Authentication;
using BaiduDiskPlugin.Application.Common;
using BaiduDiskPlugin.Application.Ports;
using BaiduDiskPlugin.Domain.Errors;
using BaiduDiskPlugin.Domain.RemoteFiles;

namespace BaiduDiskPlugin.Application.RemoteFiles;

public interface ISemanticSearchService
{
    SemanticSearchCapability Capability { get; }
    Task<SemanticSearchCapability> ProbeAsync(CancellationToken cancellationToken);
    Task<IReadOnlyList<SemanticSearchHit>> SearchAsync(string query, RemoteFileCategory? category, int limit, CancellationToken cancellationToken);
}

/// <summary>语义搜索的权限探测、会话缓存和安全降级策略。</summary>
internal sealed class SemanticSearchService : ISemanticSearchService, IDisposable
{
    private const string ProbeQuery = "__baidu_netdisk_plugin_capability_probe__";
    private readonly IBaiduAccountSession _session;
    private readonly IRemotePathScope _scope;
    private readonly IBaiduSemanticSearchApi _api;
    private readonly IClock _clock;
    private readonly object _gate = new();
    private CapabilityIdentity? _identity;
    private SemanticSearchCapability _capability;
    private DateTimeOffset _capabilityExpiresAt;
    private bool _disposed;

    public SemanticSearchService(IBaiduAccountSession session, IRemotePathScope scope, IBaiduSemanticSearchApi api, IClock clock)
    {
        _session = session;
        _scope = scope;
        _api = api;
        _clock = clock;
        _session.Changed += OnSessionChanged;
    }

    public SemanticSearchCapability Capability
    {
        get
        {
            lock (_gate)
            {
                var identity = TryGetIdentity();
                return identity is not null && identity == _identity && _clock.UtcNow < _capabilityExpiresAt
                    ? _capability
                    : SemanticSearchCapability.Unknown;
            }
        }
    }

    public async Task<SemanticSearchCapability> ProbeAsync(CancellationToken cancellationToken)
    {
        var identity = GetIdentity();
        var cached = Capability;
        if (cached != SemanticSearchCapability.Unknown) return cached;
        try
        {
            // 探测仍然调用真实语义接口，因此只允许由用户显式触发；专用哨兵词避免命中常见用户内容。
            _ = await ExecuteSearchAsync(identity, ProbeQuery, null, 1, cancellationToken).ConfigureAwait(false);
            return SetCapability(identity, SemanticSearchCapability.Available);
        }
        catch (BaiduApiException exception) when (exception.Category == BaiduErrorCategory.Permission)
        {
            return SetCapability(identity, SemanticSearchCapability.PermissionRequired);
        }
        catch (BaiduApiException exception) when (exception.Category is BaiduErrorCategory.Quota or BaiduErrorCategory.RateLimited)
        {
            return SetCapability(identity, SemanticSearchCapability.QuotaLimited);
        }
        catch (BaiduApiException exception) when (exception.Category == BaiduErrorCategory.NotFound)
        {
            return SetCapability(identity, SemanticSearchCapability.Unavailable);
        }
    }

    public async Task<IReadOnlyList<SemanticSearchHit>> SearchAsync(string query, RemoteFileCategory? category, int limit, CancellationToken cancellationToken)
    {
        var identity = GetIdentity();
        if (Capability != SemanticSearchCapability.Available)
            throw new InvalidOperationException("当前账号尚未通过语义搜索能力探测。");
        try
        {
            return await ExecuteSearchAsync(identity, NormalizeQuery(query), category, limit, cancellationToken).ConfigureAwait(false);
        }
        catch (BaiduApiException exception) when (exception.Category == BaiduErrorCategory.Permission)
        {
            SetCapability(identity, SemanticSearchCapability.PermissionRequired);
            throw;
        }
        catch (BaiduApiException exception) when (exception.Category is BaiduErrorCategory.Quota or BaiduErrorCategory.RateLimited)
        {
            SetCapability(identity, SemanticSearchCapability.QuotaLimited);
            throw;
        }
    }

    private async Task<IReadOnlyList<SemanticSearchHit>> ExecuteSearchAsync(
        CapabilityIdentity identity,
        string query,
        RemoteFileCategory? category,
        int limit,
        CancellationToken cancellationToken)
    {
        var results = await _session.ExecuteAsync(
            (token, operationToken) => _api.SearchAsync(token, identity.UserId, identity.Root, query, category, limit, operationToken),
            replayAllowed: true,
            cancellationToken).ConfigureAwait(false);
        if (identity != GetIdentity()) throw new InvalidOperationException("账号或网盘根目录已变化，语义搜索结果已丢弃。");
        foreach (var result in results) _scope.EnsureContains(result.Item.Path);
        return results;
    }

    private CapabilityIdentity GetIdentity() => TryGetIdentity()
        ?? throw new InvalidOperationException("登录后才能探测语义搜索能力，且账号 ID 必须是有效数字。");

    private CapabilityIdentity? TryGetIdentity()
    {
        var snapshot = _session.Snapshot;
        return snapshot.Account is not null
            && long.TryParse(snapshot.Account.AccountId, System.Globalization.NumberStyles.None,
                System.Globalization.CultureInfo.InvariantCulture, out var userId)
            && userId > 0
                ? new CapabilityIdentity(snapshot.Account.AccountId, snapshot.Account.Generation, userId, _scope.Root)
                : null;
    }

    private SemanticSearchCapability SetCapability(CapabilityIdentity identity, SemanticSearchCapability capability)
    {
        lock (_gate)
        {
            if (identity != TryGetIdentity()) return SemanticSearchCapability.Unknown;
            _identity = identity;
            _capability = capability;
            _capabilityExpiresAt = _clock.UtcNow.AddMinutes(10);
            return capability;
        }
    }

    private static string NormalizeQuery(string query)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(query);
        var normalized = query.Trim();
        if (normalized.Length > 500) throw new ArgumentOutOfRangeException(nameof(query), "语义搜索条件不能超过 500 个字符。");
        return normalized;
    }

    private void OnSessionChanged(object? sender, AccountSessionSnapshot snapshot)
    {
        lock (_gate) { _identity = null; _capability = SemanticSearchCapability.Unknown; _capabilityExpiresAt = default; }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _session.Changed -= OnSessionChanged;
        OnSessionChanged(this, _session.Snapshot);
    }

    private sealed record CapabilityIdentity(string AccountId, long Generation, long UserId, RemotePath Root);
}
