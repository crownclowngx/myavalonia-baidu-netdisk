using BaiduDiskPlugin.Domain.Accounts;

namespace BaiduDiskPlugin.Application.Authentication;

public enum CredentialPersistenceMode
{
    ProtectedLocal,
    SessionOnly
}

public sealed record BaiduCredentialEnvelope(
    string AppKey,
    string SecretKey,
    TokenSet? Tokens,
    CredentialPersistenceMode PersistenceMode);

public interface IBaiduCredentialStore
{
    bool IsProtectedPersistenceAvailable { get; }
    Task<BaiduCredentialEnvelope?> LoadAsync(CancellationToken cancellationToken);
    Task SaveAsync(BaiduCredentialEnvelope credentials, CancellationToken cancellationToken);
    Task ClearAsync(CancellationToken cancellationToken);
}

public interface IBaiduApplicationSettingsStore
{
    Task<BaiduApplicationSettings?> LoadAsync(CancellationToken cancellationToken);
    Task SaveAsync(BaiduApplicationSettings settings, CancellationToken cancellationToken);
    Task ClearAsync(CancellationToken cancellationToken);
}

public interface IBaiduDiskDataPaths
{
    string DataDirectory { get; }
    string SettingsFile { get; }
    string CredentialFile { get; }
    string TransferTasksFile { get; }
}

public enum AccountSessionState
{
    Unconfigured,
    SignedOut,
    Authenticating,
    Authenticated,
    Faulted
}

public sealed record AccountSessionSnapshot(
    AccountSessionState State,
    BaiduApplicationSettings? Settings,
    AccountSnapshot? Account,
    string? SafeMessage);

public interface IBaiduAccountSession
{
    AccountSessionSnapshot Snapshot { get; }
    event EventHandler<AccountSessionSnapshot>? Changed;

    Task InitializeAsync(CancellationToken cancellationToken);
    Task TryRestoreAccountAsync(CancellationToken cancellationToken);
    Task ConfigureAsync(BaiduApplicationSettings settings, string secretKey, CredentialPersistenceMode mode, CancellationToken cancellationToken);
    Task AcceptTokensAsync(TokenSet tokens, CancellationToken cancellationToken);
    Task<T> ExecuteAsync<T>(Func<string, CancellationToken, Task<T>> operation, bool replayAllowed, CancellationToken cancellationToken);
    Task SignOutAsync(CancellationToken cancellationToken);
}

public enum DeviceAuthorizationState
{
    WaitingForUser,
    Authorized,
    Expired,
    Denied,
    Cancelled,
    Faulted
}

public sealed record DeviceAuthorizationProgress(DeviceAuthorizationState State, TimeSpan Remaining, string Message);

public interface IDeviceAuthorizationService
{
    Task<DeviceCodeInfo> BeginAsync(string appKey, CancellationToken cancellationToken);
    Task<TokenSet> PollAsync(
        BaiduApplicationSettings settings,
        string secretKey,
        CredentialPersistenceMode mode,
        DeviceCodeInfo deviceCode,
        IProgress<DeviceAuthorizationProgress>? progress,
        CancellationToken cancellationToken);
}

public enum OAuthPollingState
{
    Pending,
    SlowDown,
    Denied,
    Expired
}

public sealed class OAuthPollingException(OAuthPollingState state) : Exception("OAuth 设备码尚未完成。")
{
    public OAuthPollingState State { get; } = state;
}
