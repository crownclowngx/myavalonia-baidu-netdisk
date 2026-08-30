using System.Security.Cryptography;
using BaiduDiskPlugin.Application.Authentication;
using BaiduDiskPlugin.Application.Common;
using BaiduDiskPlugin.Domain.Errors;
using BaiduDiskPlugin.Application.Ports;
using BaiduDiskPlugin.Domain.Accounts;
using BaiduDiskPlugin.Features.Login;
using BaiduDiskPlugin.Infrastructure.Persistence;
using Xunit;

namespace BaiduDiskPlugin.Tests;

public sealed class G2AuthenticationTests
{
    [Fact]
    public async Task 旧Apps设置在会话边界归一化为全部文件根目录()
    {
        var settings = new MemorySettingsStore();
        var session = new BaiduAccountSession(
            new MemoryCredentialStore(null), settings, new FakeOAuthApi(), new FakeAccountApi(), new FixedClock());

        await session.InitializeAsync(CancellationToken.None);
        Assert.Equal("/", session.Snapshot.Settings!.RemoteRoot);

        await session.ConfigureAsync(
            new BaiduApplicationSettings(" app ", "/apps/旧目录", true),
            "secret", CredentialPersistenceMode.SessionOnly, CancellationToken.None);

        Assert.Equal("/", settings.Value!.RemoteRoot);
        Assert.Equal("app", settings.Value.AppKey);
    }

    [Fact]
    public async Task SessionOnly凭据不写入磁盘且可以清除()
    {
        using var directory = new TemporaryDirectory();
        var paths = new BaiduDiskDataPaths(directory.Path);
        var store = new BaiduCredentialStore(paths, new FakeProtector());
        var credentials = Credentials(CredentialPersistenceMode.SessionOnly);

        await store.SaveAsync(credentials, CancellationToken.None);

        Assert.Equal(credentials, await store.LoadAsync(CancellationToken.None));
        Assert.False(File.Exists(paths.CredentialFile));
        await store.ClearAsync(CancellationToken.None);
        Assert.Null(await store.LoadAsync(CancellationToken.None));
    }

    [Fact]
    public async Task 受保护凭据文件不包含任何明文秘密()
    {
        using var directory = new TemporaryDirectory();
        var paths = new BaiduDiskDataPaths(directory.Path);
        var store = new BaiduCredentialStore(paths, new FakeProtector());

        await store.SaveAsync(Credentials(CredentialPersistenceMode.ProtectedLocal), CancellationToken.None);

        var bytes = await File.ReadAllBytesAsync(paths.CredentialFile);
        var text = System.Text.Encoding.UTF8.GetString(bytes);
        Assert.DoesNotContain("secret-key", text, StringComparison.Ordinal);
        Assert.DoesNotContain("access-token", text, StringComparison.Ordinal);
        Assert.Equal("access-token", (await store.LoadAsync(CancellationToken.None))!.Tokens!.AccessToken);
    }

    [Fact]
    public async Task 损坏凭据被隔离并失败关闭()
    {
        using var directory = new TemporaryDirectory();
        var paths = new BaiduDiskDataPaths(directory.Path);
        Directory.CreateDirectory(paths.DataDirectory);
        await File.WriteAllTextAsync(paths.CredentialFile, "broken");
        var store = new BaiduCredentialStore(paths, new ThrowingProtector());

        Assert.Null(await store.LoadAsync(CancellationToken.None));
        Assert.False(File.Exists(paths.CredentialFile));
        Assert.Single(Directory.GetFiles(paths.DataDirectory, "credentials.bin.corrupt-*"));
    }

    [Fact]
    public void WindowsDpapi能够按当前用户往返且不返回原数组()
    {
        if (!OperatingSystem.IsWindows()) return;
        var protector = new CurrentUserDpapiCredentialProtector();
        var plaintext = System.Text.Encoding.UTF8.GetBytes("dpapi-secret");

        var encrypted = protector.Protect(plaintext);
        var restored = protector.Unprotect(encrypted);

        Assert.NotEqual(plaintext, encrypted);
        Assert.Equal(plaintext, restored);
        CryptographicOperations.ZeroMemory(plaintext);
        CryptographicOperations.ZeroMemory(encrypted);
        CryptographicOperations.ZeroMemory(restored);
    }

    [Fact]
    public async Task 并发认证失败只执行一次刷新并各自最多重放一次()
    {
        var credentials = new MemoryCredentialStore(Credentials(CredentialPersistenceMode.SessionOnly));
        var oauth = new FakeOAuthApi();
        var session = CreateSession(credentials, oauth);
        await session.InitializeAsync(CancellationToken.None);
        await session.AcceptTokensAsync(credentials.Value!.Tokens!, CancellationToken.None);
        var calls = 0;
        var rejectedCalls = 0;
        var allRejectedCallsEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var results = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => session.ExecuteAsync(
            async (token, _) =>
            {
                Interlocked.Increment(ref calls);
                if (token == "access-token")
                {
                    if (Interlocked.Increment(ref rejectedCalls) == 8) allRejectedCallsEntered.TrySetResult();
                    await allRejectedCallsEntered.Task;
                    throw new BaiduApiException(BaiduErrorCategory.Authentication, "过期");
                }

                return 42;
            },
            replayAllowed: true,
            CancellationToken.None)));

        Assert.All(results, value => Assert.Equal(42, value));
        Assert.Equal(1, oauth.RefreshCount);
        Assert.Equal(16, calls);
    }

    [Fact]
    public async Task 非幂等操作认证失败时不刷新不重放()
    {
        var credentials = new MemoryCredentialStore(Credentials(CredentialPersistenceMode.SessionOnly));
        var oauth = new FakeOAuthApi();
        var session = CreateSession(credentials, oauth);
        await session.InitializeAsync(CancellationToken.None);
        await session.AcceptTokensAsync(credentials.Value!.Tokens!, CancellationToken.None);

        await Assert.ThrowsAsync<BaiduApiException>(() => session.ExecuteAsync<int>(
            (_, _) => Task.FromException<int>(new BaiduApiException(BaiduErrorCategory.Authentication, "过期")),
            replayAllowed: false,
            CancellationToken.None));

        Assert.Equal(0, oauth.RefreshCount);
    }

    [Fact]
    public async Task 设备码pending后成功并保存账号快照()
    {
        var credentials = new MemoryCredentialStore(null);
        var oauth = new FakeOAuthApi { PendingBeforeSuccess = 1 };
        var session = CreateSession(credentials, oauth);
        await session.InitializeAsync(CancellationToken.None);
        var service = new DeviceAuthorizationService(oauth, session, new FixedClock(), new ImmediateDelay());
        var settings = new BaiduApplicationSettings("app", "/apps/test", true);
        var device = new DeviceCodeInfo("device", "user", new Uri("https://example.test"), null, new FixedClock().UtcNow.AddMinutes(5), TimeSpan.Zero);

        var token = await service.PollAsync(settings, "secret", CredentialPersistenceMode.SessionOnly, device, null, CancellationToken.None);

        Assert.Equal("refreshed-access", token.AccessToken);
        Assert.Equal(AccountSessionState.Authenticated, session.Snapshot.State);
        Assert.Equal("100", session.Snapshot.Account!.AccountId);
    }

    [Fact]
    public async Task 登录ViewModel拒绝空配置且不会启动网络()
    {
        var authorization = new CountingAuthorizationService();
        var session = CreateSession(new MemoryCredentialStore(null), new FakeOAuthApi());
        using var viewModel = new LoginWindowViewModel(authorization, session, new FakeBrowser());

        await viewModel.StartLoginCommand.ExecuteAsync(null);

        Assert.Equal(0, authorization.BeginCount);
        Assert.Contains("不能为空", viewModel.StatusMessage, StringComparison.Ordinal);
    }

    private static BaiduAccountSession CreateSession(MemoryCredentialStore store, FakeOAuthApi oauth) =>
        new(store, new MemorySettingsStore(), oauth, new FakeAccountApi(), new FixedClock());

    private static BaiduCredentialEnvelope Credentials(CredentialPersistenceMode mode) => new(
        "app-key",
        "secret-key",
        new TokenSet("access-token", "refresh-token", new FixedClock().UtcNow.AddHours(1), "basic netdisk"),
        mode);

    private sealed class FixedClock : IClock
    {
        public DateTimeOffset UtcNow { get; } = new(2026, 8, 29, 0, 0, 0, TimeSpan.Zero);
    }

    private sealed class ImmediateDelay : IDelay
    {
        public Task WaitAsync(TimeSpan delay, CancellationToken cancellationToken) => Task.CompletedTask;
    }

    private sealed class FakeProtector : ICredentialProtector
    {
        public bool IsAvailable => true;
        public byte[] Protect(ReadOnlySpan<byte> plaintext) => plaintext.ToArray().Select(value => (byte)(value ^ 0xA5)).ToArray();
        public byte[] Unprotect(ReadOnlySpan<byte> protectedBytes) => Protect(protectedBytes);
    }

    private sealed class ThrowingProtector : ICredentialProtector
    {
        public bool IsAvailable => true;
        public byte[] Protect(ReadOnlySpan<byte> plaintext) => throw new CryptographicException();
        public byte[] Unprotect(ReadOnlySpan<byte> protectedBytes) => throw new CryptographicException();
    }

    private sealed class MemoryCredentialStore(BaiduCredentialEnvelope? value) : IBaiduCredentialStore
    {
        public BaiduCredentialEnvelope? Value { get; private set; } = value;
        public bool IsProtectedPersistenceAvailable => true;
        public Task<BaiduCredentialEnvelope?> LoadAsync(CancellationToken cancellationToken) => Task.FromResult(Value);
        public Task SaveAsync(BaiduCredentialEnvelope credentials, CancellationToken cancellationToken) { Value = credentials; return Task.CompletedTask; }
        public Task ClearAsync(CancellationToken cancellationToken) { Value = null; return Task.CompletedTask; }
    }

    private sealed class MemorySettingsStore : IBaiduApplicationSettingsStore
    {
        private BaiduApplicationSettings? _value = new("app-key", "/apps/test", true);
        public BaiduApplicationSettings? Value => _value;
        public Task<BaiduApplicationSettings?> LoadAsync(CancellationToken cancellationToken) => Task.FromResult(_value);
        public Task SaveAsync(BaiduApplicationSettings settings, CancellationToken cancellationToken) { _value = settings; return Task.CompletedTask; }
        public Task ClearAsync(CancellationToken cancellationToken) { _value = null; return Task.CompletedTask; }
    }

    private sealed class FakeOAuthApi : IBaiduOAuthApi
    {
        private int _exchangeCount;
        public int RefreshCount;
        public int PendingBeforeSuccess { get; init; }
        public Task<DeviceCodeInfo> RequestDeviceCodeAsync(string appKey, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<TokenSet> ExchangeDeviceCodeAsync(string appKey, string secretKey, string deviceCode, CancellationToken cancellationToken)
        {
            if (Interlocked.Increment(ref _exchangeCount) <= PendingBeforeSuccess) throw new OAuthPollingException(OAuthPollingState.Pending);
            return Task.FromResult(new TokenSet("refreshed-access", "rotated-refresh", new FixedClock().UtcNow.AddHours(1), "basic netdisk"));
        }
        public Task<TokenSet> RefreshTokenAsync(string appKey, string secretKey, string refreshToken, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref RefreshCount);
            return Task.FromResult(new TokenSet("refreshed-access", "rotated-refresh", new FixedClock().UtcNow.AddHours(1), "basic netdisk"));
        }
    }

    private sealed class FakeAccountApi : IBaiduAccountApi
    {
        public Task<AccountInfo> GetAccountAsync(string accessToken, CancellationToken cancellationToken) => Task.FromResult(new AccountInfo("100", "测试账号", 1));
        public Task<QuotaInfo> GetQuotaAsync(string accessToken, CancellationToken cancellationToken) => Task.FromResult(new QuotaInfo(1000, 200));
    }

    private sealed class CountingAuthorizationService : IDeviceAuthorizationService
    {
        public int BeginCount;
        public Task<DeviceCodeInfo> BeginAsync(string appKey, CancellationToken cancellationToken) { BeginCount++; throw new NotSupportedException(); }
        public Task<TokenSet> PollAsync(BaiduApplicationSettings settings, string secretKey, CredentialPersistenceMode mode, DeviceCodeInfo deviceCode, IProgress<DeviceAuthorizationProgress>? progress, CancellationToken cancellationToken) => throw new NotSupportedException();
    }

    private sealed class FakeBrowser : IExternalBrowserService
    {
        public Task OpenAsync(Uri uri, CancellationToken cancellationToken) => Task.CompletedTask;
    }

    private sealed class TemporaryDirectory : IDisposable
    {
        public TemporaryDirectory()
        {
            Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "BaiduDiskPlugin.Tests", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Path);
        }

        public string Path { get; }
        public void Dispose() => Directory.Delete(Path, recursive: true);
    }
}
