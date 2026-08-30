using BaiduDiskPlugin.Application.Authentication;
using BaiduDiskPlugin.Application.Common;
using BaiduDiskPlugin.Application.Transfers;
using BaiduDiskPlugin.Domain.Accounts;
using BaiduDiskPlugin.Domain.Errors;
using BaiduDiskPlugin.Domain.Transfers;
using Xunit;

namespace BaiduDiskPlugin.Tests;

public sealed class G8ReliabilityTests
{
    [Fact]
    public async Task 退出时运行任务等待认证且同账号显式重试更新代际()
    {
        var session = new MutableSession(Account("account-a", 7));
        var executor = new RestartableGateExecutor();
        var coordinator = new BaiduTransferCoordinator(new MemoryStore(), [executor], new FixedClock(), session);
        await coordinator.StartAsync(CancellationToken.None);
        var task = TaskRecord("account-a", 7);
        await coordinator.SubmitAsync(task, CancellationToken.None);
        await executor.FirstStarted.WaitAsync(TimeSpan.FromSeconds(2));

        session.Set(null);
        await WaitForAsync(() => coordinator.Snapshot.Single().Status == TransferTaskStatus.WaitingForAuthentication);
        session.Set(Account("account-a", 8));
        Assert.Equal(TransferTaskStatus.WaitingForAuthentication, coordinator.Snapshot.Single().Status);
        await coordinator.RetryAsync(task.Id, CancellationToken.None);
        await executor.SecondStarted.WaitAsync(TimeSpan.FromSeconds(2));

        Assert.Equal(8, coordinator.Snapshot.Single().AccountGeneration);
        executor.Release();
        await WaitForAsync(() => coordinator.Snapshot.Single().Status == TransferTaskStatus.Completed);
        await coordinator.StopAsync(CancellationToken.None);
    }

    [Fact]
    public async Task 登录不同账号会中断旧任务且禁止重试()
    {
        var session = new MutableSession(Account("account-a", 7));
        var executor = new RestartableGateExecutor();
        var coordinator = new BaiduTransferCoordinator(new MemoryStore(), [executor], new FixedClock(), session);
        await coordinator.StartAsync(CancellationToken.None);
        var task = TaskRecord("account-a", 7);
        await coordinator.SubmitAsync(task, CancellationToken.None);
        await executor.FirstStarted.WaitAsync(TimeSpan.FromSeconds(2));

        session.Set(Account("account-b", 1));
        await WaitForAsync(() => coordinator.Snapshot.Single().Status == TransferTaskStatus.Interrupted);
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => coordinator.RetryAsync(task.Id, CancellationToken.None));

        Assert.Contains("重新提交", exception.Message, StringComparison.Ordinal);
        await coordinator.StopAsync(CancellationToken.None);
    }

    [Theory]
    [MemberData(nameof(LocalAndNetworkFailures))]
    public async Task 网络断开和本地IO失败映射为稳定脱敏分类(Exception failure, BaiduErrorCategory expected)
    {
        var session = new MutableSession(Account("account-a", 7));
        var coordinator = new BaiduTransferCoordinator(new MemoryStore(), [new ThrowingExecutor(failure)], new FixedClock(), session);
        await coordinator.StartAsync(CancellationToken.None);
        await coordinator.SubmitAsync(TaskRecord("account-a", 7), CancellationToken.None);
        await WaitForAsync(() => coordinator.Snapshot.Single().Status == TransferTaskStatus.Failed);

        var failed = coordinator.Snapshot.Single();
        Assert.Equal(expected, failed.ErrorCategory);
        Assert.DoesNotContain("secret", failed.SafeError ?? string.Empty, StringComparison.OrdinalIgnoreCase);
        await coordinator.StopAsync(CancellationToken.None);
    }

    public static TheoryData<Exception, BaiduErrorCategory> LocalAndNetworkFailures => new()
    {
        { new HttpRequestException("https://secret.test/?access_token=secret"), BaiduErrorCategory.TransientNetwork },
        { new IOException("disk secret"), BaiduErrorCategory.LocalIo },
        { new UnauthorizedAccessException("path secret"), BaiduErrorCategory.LocalIo }
    };

    [Theory]
    [InlineData(BaiduErrorCategory.Authentication)]
    [InlineData(BaiduErrorCategory.Permission)]
    [InlineData(BaiduErrorCategory.NotFound)]
    [InlineData(BaiduErrorCategory.Conflict)]
    [InlineData(BaiduErrorCategory.Quota)]
    [InlineData(BaiduErrorCategory.RateLimited)]
    [InlineData(BaiduErrorCategory.TransientNetwork)]
    [InlineData(BaiduErrorCategory.Validation)]
    [InlineData(BaiduErrorCategory.Integrity)]
    [InlineData(BaiduErrorCategory.LocalIo)]
    [InlineData(BaiduErrorCategory.Unknown)]
    public void 每个稳定错误分类都提供摘要与恢复动作(BaiduErrorCategory category)
    {
        var presentation = new ErrorPresentationService().Present(category, "安全摘要");
        Assert.Equal("安全摘要", presentation.Summary);
        Assert.False(string.IsNullOrWhiteSpace(presentation.RecoveryAction));
    }

    [Theory]
    [InlineData(TransferTaskStatus.Queued, TransferTaskStatus.Running)]
    [InlineData(TransferTaskStatus.Queued, TransferTaskStatus.Cancelling)]
    [InlineData(TransferTaskStatus.Queued, TransferTaskStatus.WaitingForAuthentication)]
    [InlineData(TransferTaskStatus.Running, TransferTaskStatus.Completed)]
    [InlineData(TransferTaskStatus.Running, TransferTaskStatus.Failed)]
    [InlineData(TransferTaskStatus.Running, TransferTaskStatus.Cancelling)]
    [InlineData(TransferTaskStatus.Running, TransferTaskStatus.WaitingForAuthentication)]
    [InlineData(TransferTaskStatus.Running, TransferTaskStatus.Interrupted)]
    [InlineData(TransferTaskStatus.Cancelling, TransferTaskStatus.Interrupted)]
    [InlineData(TransferTaskStatus.Cancelling, TransferTaskStatus.Failed)]
    [InlineData(TransferTaskStatus.WaitingForAuthentication, TransferTaskStatus.Queued)]
    [InlineData(TransferTaskStatus.WaitingForAuthentication, TransferTaskStatus.Interrupted)]
    [InlineData(TransferTaskStatus.Failed, TransferTaskStatus.Queued)]
    [InlineData(TransferTaskStatus.Interrupted, TransferTaskStatus.Queued)]
    public void 状态机全部合法边均显式声明(TransferTaskStatus current, TransferTaskStatus next) =>
        Assert.True(TransferTaskStateMachine.CanTransition(current, next));

    [Fact]
    public void 账号与配置派生事实覆盖有效和失败关闭边界()
    {
        Assert.True(new BaiduApplicationSettings("app", "/apps/test", true).IsConfigured);
        Assert.False(new BaiduApplicationSettings(" ", "/apps/test", true).IsConfigured);
        Assert.Equal(80, new AccountSnapshot("a", "a", 0, 100, 20, 1).FreeBytes);
        Assert.Equal(0, new AccountSnapshot("a", "a", 0, 100, 120, 1).FreeBytes);
    }

    private static AccountSnapshot Account(string id, long generation) => new(id, id, 0, 1000, 0, generation);

    private static TransferTaskRecord TaskRecord(string accountId, long generation)
    {
        var now = FixedClock.Value;
        return new TransferTaskRecord(Guid.NewGuid(), TransferDirection.Upload, accountId, generation, "file.bin",
            "C:\\tests\\file.bin", "/apps/test/file.bin", null, 10, null, TransferTaskStatus.Queued,
            0, 0, 0, now, now, null, null);
    }

    private static async Task WaitForAsync(Func<bool> condition)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(3));
        while (!condition()) await Task.Delay(10, timeout.Token);
    }

    private sealed class MutableSession(AccountSnapshot? account) : IBaiduAccountSession
    {
        public AccountSessionSnapshot Snapshot { get; private set; } = SnapshotFor(account);
        public event EventHandler<AccountSessionSnapshot>? Changed;
        public void Set(AccountSnapshot? value)
        {
            Snapshot = SnapshotFor(value);
            Changed?.Invoke(this, Snapshot);
        }
        private static AccountSessionSnapshot SnapshotFor(AccountSnapshot? value) => new(
            value is null ? AccountSessionState.SignedOut : AccountSessionState.Authenticated,
            new BaiduApplicationSettings("app", "/apps/test", true), value, null);
        public Task InitializeAsync(CancellationToken cancellationToken) => Task.CompletedTask;
        public Task TryRestoreAccountAsync(CancellationToken cancellationToken) => Task.CompletedTask;
        public Task ConfigureAsync(BaiduApplicationSettings settings, string secretKey, CredentialPersistenceMode mode, CancellationToken cancellationToken) => Task.CompletedTask;
        public Task AcceptTokensAsync(TokenSet tokens, CancellationToken cancellationToken) => Task.CompletedTask;
        public Task<T> ExecuteAsync<T>(Func<string, CancellationToken, Task<T>> operation, bool replayAllowed, CancellationToken cancellationToken) => operation("token", cancellationToken);
        public Task SignOutAsync(CancellationToken cancellationToken) { Set(null); return Task.CompletedTask; }
    }

    private sealed class RestartableGateExecutor : ITransferTaskExecutor
    {
        private readonly TaskCompletionSource _first = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource _second = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource _release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _calls;
        public TransferDirection Direction => TransferDirection.Upload;
        public Task FirstStarted => _first.Task;
        public Task SecondStarted => _second.Task;
        public async Task<TransferExecutionResult> ExecuteAsync(TransferTaskRecord task, IProgress<TransferProgress> progress, CancellationToken cancellationToken)
        {
            var call = Interlocked.Increment(ref _calls);
            (call == 1 ? _first : _second).TrySetResult();
            await _release.Task.WaitAsync(cancellationToken);
            return new TransferExecutionResult();
        }
        public void Release() => _release.TrySetResult();
    }

    private sealed class ThrowingExecutor(Exception failure) : ITransferTaskExecutor
    {
        public TransferDirection Direction => TransferDirection.Upload;
        public Task<TransferExecutionResult> ExecuteAsync(TransferTaskRecord task, IProgress<TransferProgress> progress, CancellationToken cancellationToken) =>
            Task.FromException<TransferExecutionResult>(failure);
    }

    private sealed class MemoryStore : ITransferTaskStore
    {
        public Task<IReadOnlyList<TransferTaskRecord>> LoadAsync(CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<TransferTaskRecord>>([]);
        public Task SaveAsync(IReadOnlyCollection<TransferTaskRecord> tasks, CancellationToken cancellationToken) => Task.CompletedTask;
    }

    private sealed class FixedClock : IClock
    {
        public static DateTimeOffset Value { get; } = new(2026, 8, 29, 0, 0, 0, TimeSpan.Zero);
        public DateTimeOffset UtcNow => Value;
    }
}
