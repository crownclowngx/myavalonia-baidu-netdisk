using BaiduDiskPlugin.Application.Common;
using BaiduDiskPlugin.Domain.Errors;
using BaiduDiskPlugin.Application.Ports;
using BaiduDiskPlugin.Domain.Accounts;
using BaiduDiskPlugin.Domain.RemoteFiles;

namespace BaiduDiskPlugin.Application.Authentication;

/// <summary>单账号会话的唯一事实源，同时承担 Token 刷新合并和有限重放。</summary>
internal sealed class BaiduAccountSession(
    IBaiduCredentialStore credentialStore,
    IBaiduApplicationSettingsStore settingsStore,
    IBaiduOAuthApi oauthApi,
    IBaiduAccountApi accountApi,
    IClock clock) : IBaiduAccountSession
{
    private readonly SemaphoreSlim _refreshGate = new(1, 1);
    private readonly object _stateGate = new();
    private BaiduCredentialEnvelope? _credentials;
    private long _generation;
    private AccountSessionSnapshot _snapshot = new(AccountSessionState.Unconfigured, null, null, null);

    public AccountSessionSnapshot Snapshot
    {
        get { lock (_stateGate) return _snapshot; }
    }

    public event EventHandler<AccountSessionSnapshot>? Changed;

    public async Task InitializeAsync(CancellationToken cancellationToken)
    {
        var settings = await settingsStore.LoadAsync(cancellationToken).ConfigureAwait(false);
        // V1 设置文件仍包含 RemoteRoot。G19 起产品固定从“全部文件”进入，因此旧的 /apps 值只做
        // JSON 兼容，不再参与运行时作用域。这里在进入会话快照前归一化，确保所有消费者看到同一事实。
        if (settings is not null) settings = UseNetdiskRoot(settings);
        var credentials = await credentialStore.LoadAsync(cancellationToken).ConfigureAwait(false);
        lock (_stateGate) _credentials = credentials;
        Publish(new AccountSessionSnapshot(
            settings is null ? AccountSessionState.Unconfigured : AccountSessionState.SignedOut,
            settings,
            null,
            null));
    }

    public async Task ConfigureAsync(BaiduApplicationSettings settings, string secretKey, CredentialPersistenceMode mode, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentException.ThrowIfNullOrWhiteSpace(secretKey);
        settings = UseNetdiskRoot(settings);
        if (!settings.IsConfigured) throw new ArgumentException("AppKey 必须配置完整。", nameof(settings));
        if (mode == CredentialPersistenceMode.ProtectedLocal && !credentialStore.IsProtectedPersistenceAvailable)
        {
            throw new InvalidOperationException("当前环境无法使用受保护凭据存储，请明确选择仅本次会话使用。");
        }

        var envelope = new BaiduCredentialEnvelope(settings.AppKey.Trim(), secretKey, null, mode);
        await settingsStore.SaveAsync(settings with { AppKey = settings.AppKey.Trim() }, cancellationToken).ConfigureAwait(false);
        await credentialStore.SaveAsync(envelope, cancellationToken).ConfigureAwait(false);
        lock (_stateGate) _credentials = envelope;
        Publish(new AccountSessionSnapshot(AccountSessionState.SignedOut, settings, null, null));
    }

    public async Task TryRestoreAccountAsync(CancellationToken cancellationToken)
    {
        BaiduCredentialEnvelope? credentials;
        BaiduApplicationSettings? settings;
        lock (_stateGate)
        {
            credentials = _credentials;
            settings = _snapshot.Settings;
        }

        if (credentials?.Tokens is null || settings is null) return;
        try
        {
            var account = await ExecuteAsync(
                (token, tokenCancellation) => accountApi.GetAccountAsync(token, tokenCancellation),
                replayAllowed: true,
                cancellationToken).ConfigureAwait(false);
            var quota = await ExecuteAsync(
                (token, tokenCancellation) => accountApi.GetQuotaAsync(token, tokenCancellation),
                replayAllowed: true,
                cancellationToken).ConfigureAwait(false);
            var generation = Interlocked.Increment(ref _generation);
            Publish(new AccountSessionSnapshot(
                AccountSessionState.Authenticated,
                settings,
                new AccountSnapshot(account.AccountId, account.DisplayName, account.VipType, quota.TotalBytes, quota.UsedBytes,
                    generation, account.AvatarUri, quota.FreeBytes, quota.HasExpiringQuota),
                null));
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception) when (exception is BaiduApiException or InvalidOperationException)
        {
            Publish(new AccountSessionSnapshot(AccountSessionState.SignedOut, settings, null, exception.Message));
        }
    }

    public async Task AcceptTokensAsync(TokenSet tokens, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(tokens);
        BaiduCredentialEnvelope credentials;
        BaiduApplicationSettings settings;
        lock (_stateGate)
        {
            credentials = _credentials ?? throw new InvalidOperationException("应用凭据尚未配置。");
            settings = _snapshot.Settings ?? throw new InvalidOperationException("应用设置尚未配置。");
        }

        var rotated = credentials with { Tokens = tokens };
        await credentialStore.SaveAsync(rotated, cancellationToken).ConfigureAwait(false);
        var account = await accountApi.GetAccountAsync(tokens.AccessToken, cancellationToken).ConfigureAwait(false);
        var quota = await accountApi.GetQuotaAsync(tokens.AccessToken, cancellationToken).ConfigureAwait(false);
        lock (_stateGate) _credentials = rotated;
        var generation = Interlocked.Increment(ref _generation);
        Publish(new AccountSessionSnapshot(
            AccountSessionState.Authenticated,
            settings,
            new AccountSnapshot(account.AccountId, account.DisplayName, account.VipType, quota.TotalBytes, quota.UsedBytes,
                generation, account.AvatarUri, quota.FreeBytes, quota.HasExpiringQuota),
            null));
    }

    public async Task<T> ExecuteAsync<T>(Func<string, CancellationToken, Task<T>> operation, bool replayAllowed, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(operation);
        var token = await GetAccessTokenAsync(forceRefresh: false, knownRejectedToken: null, cancellationToken).ConfigureAwait(false);
        try
        {
            return await operation(token, cancellationToken).ConfigureAwait(false);
        }
        catch (BaiduApiException exception) when (replayAllowed && exception.Category == BaiduErrorCategory.Authentication)
        {
            // 高层调用只在这里获得一次刷新后重放机会。第二次认证失败直接向上返回，避免无限循环，
            // create 等非幂等步骤传入 replayAllowed=false，从源头禁止不安全重放。
            token = await GetAccessTokenAsync(forceRefresh: true, knownRejectedToken: token, cancellationToken).ConfigureAwait(false);
            return await operation(token, cancellationToken).ConfigureAwait(false);
        }
    }

    public async Task SignOutAsync(CancellationToken cancellationToken)
    {
        await credentialStore.ClearAsync(cancellationToken).ConfigureAwait(false);
        lock (_stateGate) _credentials = null;
        Interlocked.Increment(ref _generation);
        Publish(new AccountSessionSnapshot(
            Snapshot.Settings is null ? AccountSessionState.Unconfigured : AccountSessionState.SignedOut,
            Snapshot.Settings,
            null,
            null));
    }

    private async Task<string> GetAccessTokenAsync(bool forceRefresh, string? knownRejectedToken, CancellationToken cancellationToken)
    {
        var credentials = GetCredentialsWithToken();
        if (!forceRefresh && credentials.Tokens!.ExpiresAt > clock.UtcNow.AddMinutes(2))
        {
            return credentials.Tokens.AccessToken;
        }

        await _refreshGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            credentials = GetCredentialsWithToken();
            if ((!forceRefresh && credentials.Tokens!.ExpiresAt > clock.UtcNow.AddMinutes(2)) ||
                (forceRefresh && knownRejectedToken is not null && credentials.Tokens!.AccessToken != knownRejectedToken))
            {
                return credentials.Tokens.AccessToken;
            }

            var refreshed = await oauthApi.RefreshTokenAsync(
                credentials.AppKey,
                credentials.SecretKey,
                credentials.Tokens!.RefreshToken,
                cancellationToken).ConfigureAwait(false);
            var rotated = credentials with { Tokens = refreshed };
            await credentialStore.SaveAsync(rotated, cancellationToken).ConfigureAwait(false);
            lock (_stateGate) _credentials = rotated;
            return refreshed.AccessToken;
        }
        finally
        {
            _refreshGate.Release();
        }
    }

    private BaiduCredentialEnvelope GetCredentialsWithToken()
    {
        lock (_stateGate)
        {
            return _credentials?.Tokens is null
                ? throw new BaiduApiException(BaiduErrorCategory.Authentication, "请先登录百度网盘。")
                : _credentials;
        }
    }

    private void Publish(AccountSessionSnapshot snapshot)
    {
        lock (_stateGate) _snapshot = snapshot;
        Changed?.Invoke(this, snapshot);
    }

    private static BaiduApplicationSettings UseNetdiskRoot(BaiduApplicationSettings settings) =>
        settings with { RemoteRoot = RemotePath.Root.Value };
}
