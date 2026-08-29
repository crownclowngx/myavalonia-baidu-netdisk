using BaiduDiskPlugin.Application.Authentication;
using System.Diagnostics;
using BaiduDiskPlugin.Application.Common;
using BaiduDiskPlugin.Application.Ports;
using BaiduDiskPlugin.Domain.Accounts;
using BaiduDiskPlugin.Domain.Errors;
using BaiduDiskPlugin.Features.Login;
using BaiduDiskPlugin.Infrastructure.Http;
using BaiduDiskPlugin.Application.Transfers;
using BaiduDiskPlugin.Domain.Transfers;
using BaiduDiskPlugin.Features.TransferCenter;
using Flurl.Http.Configuration;
using Flurl.Http.Testing;
using Xunit;

namespace BaiduDiskPlugin.Tests;

public sealed class G8CoverageClosureTests
{
    [Theory]
    [InlineData("authorization_pending", OAuthPollingState.Pending)]
    [InlineData("slow_down", OAuthPollingState.SlowDown)]
    [InlineData("access_denied", OAuthPollingState.Denied)]
    [InlineData("expired_token", OAuthPollingState.Expired)]
    public async Task OAuth适配器完整映射轮询状态(string error, OAuthPollingState expected)
    {
        using var http = new HttpTest();
        http.RespondWithJson(new { error });
        var api = OAuthApi();

        var exception = await Assert.ThrowsAsync<OAuthPollingException>(() =>
            api.ExchangeDeviceCodeAsync("app", "secret", "device", CancellationToken.None));

        Assert.Equal(expected, exception.State);
    }

    [Fact]
    public async Task OAuth交换与刷新映射Token并固定Grant参数()
    {
        using var http = new HttpTest();
        http.RespondWithJson(new { access_token = "access", refresh_token = "refresh", expires_in = 0, scope = "basic" });
        http.RespondWithJson(new { access_token = "access2", refresh_token = "refresh2", expires_in = 3600 });
        var api = OAuthApi();

        var exchanged = await api.ExchangeDeviceCodeAsync("app", "secret", "device", CancellationToken.None);
        var refreshed = await api.RefreshTokenAsync("app", "secret", "refresh", CancellationToken.None);

        Assert.Equal("access", exchanged.AccessToken);
        Assert.Equal(FixedClock.Value.AddSeconds(1), exchanged.ExpiresAt);
        Assert.Equal("access2", refreshed.AccessToken);
        http.ShouldHaveCalled("https://openapi.baidu.com/oauth/2.0/token*").WithQueryParam("grant_type", "device_token").Times(1);
        http.ShouldHaveCalled("https://openapi.baidu.com/oauth/2.0/token*").WithQueryParam("grant_type", "refresh_token").Times(1);
    }

    [Fact]
    public async Task OAuth未知错误和缺字段均失败关闭()
    {
        using var http = new HttpTest();
        http.RespondWithJson(new { error = "unknown-secret" });
        http.RespondWithJson(new { expires_in = 1 });
        var api = OAuthApi();

        var unknown = await Assert.ThrowsAsync<BaiduApiException>(() => api.RefreshTokenAsync("app", "secret", "refresh", CancellationToken.None));
        var missing = await Assert.ThrowsAsync<BaiduApiException>(() => api.RefreshTokenAsync("app", "secret", "refresh", CancellationToken.None));

        Assert.Equal(BaiduErrorCategory.Authentication, unknown.Category);
        Assert.Contains("access_token", missing.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task 设备码无效二维码降级且时间下限为一秒()
    {
        using var http = new HttpTest();
        http.RespondWithJson(new
        {
            device_code = "device", user_code = "code", verification_url = "https://example.test",
            qrcode_url = "not-a-uri", expires_in = 0, interval = 0
        });
        var device = await OAuthApi().RequestDeviceCodeAsync("app", CancellationToken.None);
        Assert.Null(device.QrCodeUri);
        Assert.Equal(TimeSpan.FromSeconds(1), device.PollInterval);
        Assert.Equal(FixedClock.Value.AddSeconds(1), device.ExpiresAt);
    }

    [Theory]
    [InlineData(-6, BaiduErrorCategory.Authentication)]
    [InlineData(-7, BaiduErrorCategory.Validation)]
    [InlineData(2, BaiduErrorCategory.Validation)]
    [InlineData(-8, BaiduErrorCategory.Conflict)]
    [InlineData(-9, BaiduErrorCategory.NotFound)]
    [InlineData(-10, BaiduErrorCategory.Quota)]
    [InlineData(31034, BaiduErrorCategory.RateLimited)]
    [InlineData(999, BaiduErrorCategory.Unknown)]
    public void 业务错误码集中映射且摘要脱敏(int code, BaiduErrorCategory expected)
    {
        var exception = Assert.Throws<BaiduApiException>(() =>
            BaiduApiErrorParser.ThrowIfError(code, null, "access_token=secret&dlink=https://secret"));
        Assert.Equal(expected, exception.Category);
        Assert.DoesNotContain("https://secret", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void 成功响应与空脱敏输入不抛异常()
    {
        BaiduApiErrorParser.ThrowIfError(0, null);
        Assert.Equal(string.Empty, BaiduApiErrorParser.Redact(null));
        Assert.Equal(string.Empty, BaiduApiErrorParser.Redact(string.Empty));
        var fallback = new ErrorPresentationService().Present(null, null);
        Assert.False(string.IsNullOrWhiteSpace(fallback.Summary));
        Assert.False(string.IsNullOrWhiteSpace(fallback.RecoveryAction));
    }

    [Theory]
    [InlineData(401, BaiduErrorCategory.Authentication)]
    [InlineData(403, BaiduErrorCategory.Permission)]
    [InlineData(404, BaiduErrorCategory.NotFound)]
    [InlineData(429, BaiduErrorCategory.RateLimited)]
    [InlineData(500, BaiduErrorCategory.TransientNetwork)]
    [InlineData(418, BaiduErrorCategory.Unknown)]
    public async Task 非JSON的Http错误按状态码稳定分类(int status, BaiduErrorCategory expected)
    {
        using var http = new HttpTest();
        http.RespondWith("not-json-secret", status);
        var api = new BaiduAccountApi(new BaiduFlurlClients(new FlurlClientCache(), BaiduHttpEndpoints.Production));
        var exception = await Assert.ThrowsAsync<BaiduApiException>(() => api.GetAccountAsync("token", CancellationToken.None));
        Assert.Equal(expected, exception.Category);
        Assert.DoesNotContain("not-json-secret", exception.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("authorization_pending", OAuthPollingState.Pending)]
    [InlineData("slow_down", OAuthPollingState.SlowDown)]
    [InlineData("access_denied", OAuthPollingState.Denied)]
    [InlineData("expired_token", OAuthPollingState.Expired)]
    public async Task Http错误正文中的OAuth状态在异常适配边界映射(string error, OAuthPollingState expected)
    {
        using var http = new HttpTest();
        http.RespondWithJson(new { error }, 400);
        var exception = await Assert.ThrowsAsync<OAuthPollingException>(() =>
            OAuthApi().ExchangeDeviceCodeAsync("app", "secret", "device", CancellationToken.None));
        Assert.Equal(expected, exception.State);
    }

    [Theory]
    [InlineData(OAuthPollingState.Denied, BaiduErrorCategory.Permission)]
    [InlineData(OAuthPollingState.Expired, BaiduErrorCategory.Authentication)]
    public async Task 设备授权拒绝和过期形成明确分类(OAuthPollingState state, BaiduErrorCategory expected)
    {
        var service = new DeviceAuthorizationService(new PollingOAuth(state), new StaticSession(false), new FixedClock(), new ImmediateDelay());
        var device = new DeviceCodeInfo("device", "code", new Uri("https://example.test"), null, FixedClock.Value.AddMinutes(1), TimeSpan.Zero);
        var exception = await Assert.ThrowsAsync<BaiduApiException>(() => service.PollAsync(
            new BaiduApplicationSettings("app", "/apps/test", true), "secret", CredentialPersistenceMode.SessionOnly,
            device, null, CancellationToken.None));
        Assert.Equal(expected, exception.Category);
    }

    [Fact]
    public async Task 登录ViewModel覆盖非法路径成功授权打开浏览器和清空Secret()
    {
        var browser = new RecordingBrowser();
        var authorization = new SuccessfulAuthorization();
        var session = new StaticSession(authenticated: true);
        using var viewModel = new LoginWindowViewModel(authorization, session, browser)
        {
            AppKey = " app ", SecretKey = "secret", RemoteRoot = "relative"
        };
        var successNotifications = 0;
        viewModel.AuthorizationSucceeded += (_, _) => successNotifications++;
        await viewModel.StartLoginCommand.ExecuteAsync(null);
        Assert.Contains("必须以", viewModel.StatusMessage, StringComparison.Ordinal);

        viewModel.RemoteRoot = "/apps/test";
        viewModel.SecretKey = "secret";
        await viewModel.StartLoginCommand.ExecuteAsync(null);
        Assert.True(viewModel.IsAuthorized);
        Assert.Equal(1, successNotifications);
        Assert.True(viewModel.HasDeviceCode);
        Assert.Equal(string.Empty, viewModel.SecretKey);
        await viewModel.OpenBrowserCommand.ExecuteAsync(null);
        Assert.Equal(new Uri("https://example.test/verify"), browser.Opened);
        await viewModel.OpenDeveloperPortalCommand.ExecuteAsync(null);
        Assert.Equal(viewModel.DeveloperPortalUri, browser.Opened);
        Assert.Equal("yun.baidu.com", browser.Opened!.Host);
    }

    [Fact]
    public async Task 登录取消与业务失败均形成明确状态()
    {
        using var cancelling = new LoginWindowViewModel(new BlockingAuthorization(), new StaticSession(false), new RecordingBrowser())
        { AppKey = "app", SecretKey = "secret", RemoteRoot = "/apps/test" };
        var running = cancelling.StartLoginCommand.ExecuteAsync(null);
        await Task.Delay(20);
        cancelling.CancelCommand.Execute(null);
        await running;
        Assert.Contains("取消", cancelling.StatusMessage, StringComparison.Ordinal);

        using var failing = new LoginWindowViewModel(new FailingAuthorization(), new StaticSession(false), new RecordingBrowser())
        { AppKey = "app", SecretKey = "secret", RemoteRoot = "/apps/test" };
        await failing.StartLoginCommand.ExecuteAsync(null);
        Assert.Equal("安全失败", failing.StatusMessage);
        Assert.False(failing.IsBusy);
    }

    [Fact]
    public async Task Tool完整投影全部状态筛选与可用操作()
    {
        var statuses = Enum.GetValues<TransferTaskStatus>();
        var now = FixedClock.Value;
        var tasks = statuses.Select((status, index) => new TransferTaskRecord(
            Guid.NewGuid(), status == TransferTaskStatus.Completed || index % 2 != 0 ? TransferDirection.Download : TransferDirection.Upload,
            "account", 1, $"task-{status}", "source", $"C:\\target-{index}.bin", 42,
            index == 0 ? 0 : 100, null, status, index * 10, index == 0 ? 0 : 1024,
            index, now, now, status is TransferTaskStatus.Failed or TransferTaskStatus.Interrupted ? BaiduErrorCategory.LocalIo : null,
            status is TransferTaskStatus.Failed or TransferTaskStatus.Interrupted ? "安全错误" : null)).ToArray();
        var coordinator = new ToolCoordinator(tasks);
        var launcher = new ToolLauncher();
        using var tool = new TransferCenterToolViewModel(coordinator, new ImmediateDispatcher(), launcher, new ErrorPresentationService(), new StaticSession(true));

        Assert.Equal(4, tool.Items.Count);
        tool.ShowCompletedCommand.Execute(null);
        var completed = Assert.Single(tool.Items);
        _ = completed.DirectionText; _ = completed.StatusText; _ = completed.DetailText; _ = completed.SpeedText;
        _ = completed.ProgressPercent; _ = completed.CanCancel; _ = completed.CanRetry; _ = completed.CanOpenDirectory;
        if (completed.CanOpenDirectory) await completed.OpenDirectoryCommand.ExecuteAsync(null);
        tool.ShowFailedCommand.Execute(null);
        Assert.Equal(2, tool.Items.Count);
        foreach (var row in tool.Items.ToArray())
        {
            _ = row.DirectionText; _ = row.StatusText; _ = row.DetailText; _ = row.RecoveryText;
            _ = row.ProgressPercent; _ = row.CanCancel; _ = row.CanRetry; _ = row.CanOpenDirectory;
            await row.RetryCommand.ExecuteAsync(null);
        }
        Assert.Equal(TransferTaskFilter.Active, tool.Filter);
        tool.ShowActiveCommand.Execute(null);
        foreach (var row in tool.Items)
        {
            _ = row.DirectionText; _ = row.StatusText; _ = row.DetailText; _ = row.SpeedText;
            _ = row.ProgressPercent; _ = row.CanCancel; _ = row.CanRetry;
            if (row.CanCancel) await row.CancelCommand.ExecuteAsync(null);
            if (row.CanRetry) await row.RetryCommand.ExecuteAsync(null);
        }
        Assert.True(coordinator.CancelCount > 0);
        Assert.True(coordinator.RetryCount > 0);
    }

    [Fact]
    public async Task Tool四类批量确认均执行对应Coordinator能力()
    {
        var now = FixedClock.Value;
        var tasks = new[]
        {
            Transfer(TransferTaskStatus.Running, "active", now),
            Transfer(TransferTaskStatus.Completed, "completed", now),
            Transfer(TransferTaskStatus.Failed, "failed", now, "安全错误"),
            Transfer(TransferTaskStatus.Interrupted, "interrupted", now, "任务已取消。")
        };
        var coordinator = new BulkToolCoordinator(tasks);
        using var tool = new TransferCenterToolViewModel(coordinator, new ImmediateDispatcher(), new ToolLauncher(),
            new ErrorPresentationService(), new StaticSession(true));

        tool.RequestCancelAllCommand.Execute(null);
        Assert.Equal(TransferBulkAction.CancelActive, tool.PendingBulkAction);
        Assert.Equal(1, tool.ConfirmationCount);
        Assert.Contains("取消", tool.ConfirmationTitle, StringComparison.Ordinal);
        Assert.Contains("协作取消", tool.ConfirmationDescription, StringComparison.Ordinal);
        await tool.ConfirmBulkActionCommand.ExecuteAsync(null);
        tool.ShowCompletedCommand.Execute(null);
        Assert.Contains("完成", tool.EmptyMessage, StringComparison.Ordinal);
        tool.RequestClearCompletedCommand.Execute(null);
        Assert.Equal(1, tool.ConfirmationCount);
        Assert.Contains("清空", tool.ConfirmationTitle, StringComparison.Ordinal);
        Assert.Contains("不会删除", tool.ConfirmationDescription, StringComparison.Ordinal);
        await tool.ConfirmBulkActionCommand.ExecuteAsync(null);
        tool.ShowFailedCommand.Execute(null);
        Assert.Contains("失败", tool.EmptyMessage, StringComparison.Ordinal);
        tool.RequestRetryProblemsCommand.Execute(null);
        Assert.Equal(2, tool.ConfirmationCount);
        Assert.Contains("重试", tool.ConfirmationTitle, StringComparison.Ordinal);
        Assert.Contains("当前登录账号", tool.ConfirmationDescription, StringComparison.Ordinal);
        await tool.ConfirmBulkActionCommand.ExecuteAsync(null);
        tool.ShowFailedCommand.Execute(null);
        tool.RequestClearProblemsCommand.Execute(null);
        Assert.Equal(2, tool.ConfirmationCount);
        Assert.Contains("异常", tool.ConfirmationTitle, StringComparison.Ordinal);
        Assert.Contains("不会删除", tool.ConfirmationDescription, StringComparison.Ordinal);
        await tool.ConfirmBulkActionCommand.ExecuteAsync(null);

        Assert.Equal(1, coordinator.CancelAllCount);
        Assert.Equal(1, coordinator.RetryAllCount);
        Assert.Equal([TransferHistoryScope.Completed, TransferHistoryScope.Problems], coordinator.ClearScopes);
        Assert.True(tool.HasNotice);
        Assert.False(tool.IsBatchBusy);
    }

    [Fact]
    public async Task Tool等待登录与复制操作形成明确反馈()
    {
        var task = Transfer(TransferTaskStatus.WaitingForAuthentication, "waiting", FixedClock.Value, "请登录。");
        var coordinator = new BulkToolCoordinator([task]);
        var clipboard = new RecordingClipboard();
        using var tool = new TransferCenterToolViewModel(coordinator, new ImmediateDispatcher(), new ToolLauncher(),
            new ErrorPresentationService(), new StaticSession(false), new SuccessfulLoginDialog(), clipboard);
        var row = Assert.Single(tool.Items);

        Assert.True(row.CanLogin);
        Assert.False(row.CanRetry);
        Assert.False(row.CanRemove);
        Assert.False(row.IsProgressIndeterminate);
        _ = row.ProgressText;
        _ = row.AttemptText;
        await row.LoginCommand.ExecuteAsync(null);
        await row.CopySourceCommand.ExecuteAsync(null);
        await row.CopyTargetCommand.ExecuteAsync(null);
        await row.CopyErrorCommand.ExecuteAsync(null);

        Assert.Equal("安全错误", clipboard.Values[^1]);
        Assert.Equal("内容已复制。", tool.Notice);
    }

    private static TransferTaskRecord Transfer(TransferTaskStatus status, string name, DateTimeOffset now, string? error = null) => new(
        Guid.NewGuid(), TransferDirection.Download, "account", 1, name, $"/source/{name}", $"C:\\target\\{name}", 42,
        status == TransferTaskStatus.Queued ? 0 : 100, null, status, status == TransferTaskStatus.Completed ? 100 : 25,
        status == TransferTaskStatus.Running ? 2048 : 0, status is TransferTaskStatus.Failed or TransferTaskStatus.Interrupted ? 1 : 0,
        now, now, error is null ? null : BaiduErrorCategory.LocalIo, error == "请登录。" ? "安全错误" : error);

    private static BaiduOAuthApi OAuthApi() => new(new BaiduFlurlClients(new FlurlClientCache(), BaiduHttpEndpoints.Production), new FixedClock());

    private sealed class FixedClock : IClock
    {
        public static DateTimeOffset Value { get; } = new(2026, 8, 29, 0, 0, 0, TimeSpan.Zero);
        public DateTimeOffset UtcNow => Value;
    }

    private sealed class RecordingBrowser : IExternalBrowserService
    {
        public Uri? Opened;
        public Task OpenAsync(Uri uri, CancellationToken cancellationToken) { Opened = uri; return Task.CompletedTask; }
    }

    private sealed class SuccessfulAuthorization : IDeviceAuthorizationService
    {
        public Task<DeviceCodeInfo> BeginAsync(string appKey, CancellationToken cancellationToken) => Task.FromResult(
            new DeviceCodeInfo("device", "USER-CODE", new Uri("https://example.test/verify"), new Uri("https://example.test/qr"), FixedClock.Value.AddMinutes(5), TimeSpan.Zero));
        public Task<TokenSet> PollAsync(BaiduApplicationSettings settings, string secretKey, CredentialPersistenceMode mode, DeviceCodeInfo deviceCode, IProgress<DeviceAuthorizationProgress>? progress, CancellationToken cancellationToken)
        {
            progress?.Report(new DeviceAuthorizationProgress(DeviceAuthorizationState.Authorized, TimeSpan.FromMinutes(1), "已授权"));
            return Task.FromResult(new TokenSet("access", "refresh", FixedClock.Value.AddHours(1), "basic"));
        }
    }

    private sealed class BlockingAuthorization : IDeviceAuthorizationService
    {
        public Task<DeviceCodeInfo> BeginAsync(string appKey, CancellationToken cancellationToken) => Task.FromResult(
            new DeviceCodeInfo("device", "code", new Uri("https://example.test"), null, FixedClock.Value.AddMinutes(1), TimeSpan.Zero));
        public async Task<TokenSet> PollAsync(BaiduApplicationSettings settings, string secretKey, CredentialPersistenceMode mode, DeviceCodeInfo deviceCode, IProgress<DeviceAuthorizationProgress>? progress, CancellationToken cancellationToken)
        { await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken); throw new UnreachableException(); }
    }

    private sealed class FailingAuthorization : IDeviceAuthorizationService
    {
        public Task<DeviceCodeInfo> BeginAsync(string appKey, CancellationToken cancellationToken) => Task.FromResult(
            new DeviceCodeInfo("device", "code", new Uri("https://example.test"), null, FixedClock.Value.AddMinutes(1), TimeSpan.Zero));
        public Task<TokenSet> PollAsync(BaiduApplicationSettings settings, string secretKey, CredentialPersistenceMode mode, DeviceCodeInfo deviceCode, IProgress<DeviceAuthorizationProgress>? progress, CancellationToken cancellationToken) =>
            Task.FromException<TokenSet>(new BaiduApiException(BaiduErrorCategory.Permission, "安全失败"));
    }

    private sealed class StaticSession(bool authenticated) : IBaiduAccountSession
    {
        public AccountSessionSnapshot Snapshot { get; } = new(authenticated ? AccountSessionState.Authenticated : AccountSessionState.SignedOut,
            new BaiduApplicationSettings("app", "/apps/test", true), authenticated ? new AccountSnapshot("account", "测试", 0, 100, 0, 1) : null, null);
        public event EventHandler<AccountSessionSnapshot>? Changed { add { } remove { } }
        public Task InitializeAsync(CancellationToken cancellationToken) => Task.CompletedTask;
        public Task TryRestoreAccountAsync(CancellationToken cancellationToken) => Task.CompletedTask;
        public Task ConfigureAsync(BaiduApplicationSettings settings, string secretKey, CredentialPersistenceMode mode, CancellationToken cancellationToken) => Task.CompletedTask;
        public Task AcceptTokensAsync(TokenSet tokens, CancellationToken cancellationToken) => Task.CompletedTask;
        public Task<T> ExecuteAsync<T>(Func<string, CancellationToken, Task<T>> operation, bool replayAllowed, CancellationToken cancellationToken) => operation("token", cancellationToken);
        public Task SignOutAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    }

    private sealed class PollingOAuth(OAuthPollingState state) : IBaiduOAuthApi
    {
        public Task<DeviceCodeInfo> RequestDeviceCodeAsync(string appKey, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<TokenSet> ExchangeDeviceCodeAsync(string appKey, string secretKey, string deviceCode, CancellationToken cancellationToken) =>
            Task.FromException<TokenSet>(new OAuthPollingException(state));
        public Task<TokenSet> RefreshTokenAsync(string appKey, string secretKey, string refreshToken, CancellationToken cancellationToken) => throw new NotSupportedException();
    }

    private sealed class ImmediateDelay : IDelay
    {
        public Task WaitAsync(TimeSpan delay, CancellationToken cancellationToken) => Task.CompletedTask;
    }

    private sealed class ImmediateDispatcher : IUiDispatcher
    {
        public bool CheckAccess() => true;
        public void Post(Action action) => action();
    }

    private sealed class ToolLauncher : ILocalDirectoryLauncher
    {
        public Task OpenContainingDirectoryAsync(string filePath, CancellationToken cancellationToken) => Task.CompletedTask;
    }

    private sealed class ToolCoordinator(IReadOnlyList<TransferTaskRecord> tasks) : IBaiduTransferCoordinator
    {
        public IReadOnlyList<TransferTaskRecord> Snapshot { get; } = tasks;
        public int CancelCount;
        public int RetryCount;
        public event EventHandler<IReadOnlyList<TransferTaskRecord>>? Changed { add { } remove { } }
        public Task StartAsync(CancellationToken cancellationToken) => Task.CompletedTask;
        public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
        public Task SubmitAsync(TransferTaskRecord task, CancellationToken cancellationToken) => Task.CompletedTask;
        public Task CancelAsync(Guid taskId, CancellationToken cancellationToken) { CancelCount++; return Task.CompletedTask; }
        public Task RetryAsync(Guid taskId, CancellationToken cancellationToken) { RetryCount++; return Task.CompletedTask; }
        public Task RemoveTerminalAsync(Guid taskId, CancellationToken cancellationToken) => Task.CompletedTask;
        public Task<TransferBatchResult> ClearTerminalAsync(TransferHistoryScope scope, CancellationToken cancellationToken) => Task.FromResult(new TransferBatchResult(0, 0, 0, 0));
        public Task<TransferBatchResult> CancelAllAsync(CancellationToken cancellationToken) => Task.FromResult(new TransferBatchResult(0, 0, 0, 0));
        public Task<TransferBatchResult> RetryAllAsync(CancellationToken cancellationToken) => Task.FromResult(new TransferBatchResult(0, 0, 0, 0));
    }

    private sealed class BulkToolCoordinator(IReadOnlyList<TransferTaskRecord> tasks) : IBaiduTransferCoordinator
    {
        public IReadOnlyList<TransferTaskRecord> Snapshot { get; } = tasks;
        public int CancelAllCount;
        public int RetryAllCount;
        public List<TransferHistoryScope> ClearScopes { get; } = [];
        public event EventHandler<IReadOnlyList<TransferTaskRecord>>? Changed { add { } remove { } }
        public Task StartAsync(CancellationToken cancellationToken) => Task.CompletedTask;
        public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
        public Task SubmitAsync(TransferTaskRecord task, CancellationToken cancellationToken) => Task.CompletedTask;
        public Task CancelAsync(Guid taskId, CancellationToken cancellationToken) => Task.CompletedTask;
        public Task RetryAsync(Guid taskId, CancellationToken cancellationToken) => Task.CompletedTask;
        public Task RemoveTerminalAsync(Guid taskId, CancellationToken cancellationToken) => Task.CompletedTask;
        public Task<TransferBatchResult> ClearTerminalAsync(TransferHistoryScope scope, CancellationToken cancellationToken)
        {
            ClearScopes.Add(scope);
            return Task.FromResult(new TransferBatchResult(1, 1, 0, 0));
        }
        public Task<TransferBatchResult> CancelAllAsync(CancellationToken cancellationToken)
        {
            CancelAllCount++;
            return Task.FromResult(new TransferBatchResult(1, 1, 0, 0));
        }
        public Task<TransferBatchResult> RetryAllAsync(CancellationToken cancellationToken)
        {
            RetryAllCount++;
            return Task.FromResult(new TransferBatchResult(2, 1, 1, 0, "已跳过 1 个任务。"));
        }
    }

    private sealed class SuccessfulLoginDialog : ILoginDialogService
    {
        public Task<bool> ShowAsync(CancellationToken cancellationToken) => Task.FromResult(true);
    }

    private sealed class RecordingClipboard : IClipboardService
    {
        public List<string> Values { get; } = [];
        public Task<bool> TryCopyAsync(string text, CancellationToken cancellationToken) { Values.Add(text); return Task.FromResult(true); }
    }
}
