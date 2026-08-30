using BaiduDiskPlugin.Application.Authentication;
using BaiduDiskPlugin.Domain.Accounts;

namespace BaiduDiskPlugin.Standalone;

/// <summary>Standalone 离线预览专用账号会话。</summary>
/// <remarks>
/// 此类型只提供固定、非敏感的演示快照。它不读取正式设置或凭据文件，也不生成 Token；正式插件组合根
/// 从不注册它。这样开发者可以观察 V2 的登录后界面，同时不会把“预览可用”误认为真实百度账号验收。
/// </remarks>
internal sealed class StandalonePreviewAccountSession : IBaiduAccountSession
{
    private static readonly BaiduApplicationSettings Settings = new("standalone-preview", "/apps/myavalonia-preview", false);
    private AccountSessionSnapshot _snapshot = AuthenticatedSnapshot();

    public AccountSessionSnapshot Snapshot => _snapshot;
    public event EventHandler<AccountSessionSnapshot>? Changed;

    public Task InitializeAsync(CancellationToken cancellationToken) { cancellationToken.ThrowIfCancellationRequested(); return Task.CompletedTask; }
    public Task TryRestoreAccountAsync(CancellationToken cancellationToken) { cancellationToken.ThrowIfCancellationRequested(); return Task.CompletedTask; }
    public Task ConfigureAsync(BaiduApplicationSettings settings, string secretKey, CredentialPersistenceMode mode, CancellationToken cancellationToken) => Task.FromException(new InvalidOperationException("离线预览不接受真实应用凭据。"));
    public Task AcceptTokensAsync(TokenSet tokens, CancellationToken cancellationToken) => Task.FromException(new InvalidOperationException("离线预览不接受真实 Token。"));

    public Task<T> ExecuteAsync<T>(Func<string, CancellationToken, Task<T>> operation, bool replayAllowed, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(operation);
        if (_snapshot.Account is null) throw new InvalidOperationException("离线预览账号已退出，重启 Standalone 可恢复演示状态。");
        return operation("standalone-preview-token", cancellationToken);
    }

    public Task SignOutAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        _snapshot = new AccountSessionSnapshot(AccountSessionState.SignedOut, Settings, null, "离线预览账号已退出。");
        Changed?.Invoke(this, _snapshot);
        return Task.CompletedTask;
    }

    private static AccountSessionSnapshot AuthenticatedSnapshot() => new(
        AccountSessionState.Authenticated,
        Settings,
        new AccountSnapshot("100", "离线演示账号", 2, 2L * 1024 * 1024 * 1024 * 1024,
            640L * 1024 * 1024 * 1024, 1, new Uri("https://preview.invalid/avatar.png"),
            1024L * 1024 * 1024 * 1024, true),
        "Standalone 使用固定离线数据，不会访问百度服务。");
}
