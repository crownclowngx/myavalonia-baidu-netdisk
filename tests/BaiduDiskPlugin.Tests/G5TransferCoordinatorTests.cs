using Avalonia;
using Avalonia.Headless;
using BaiduDiskPlugin.Application.Common;
using BaiduDiskPlugin.Application.Authentication;
using BaiduDiskPlugin.Application.Transfers;
using BaiduDiskPlugin.Domain.Accounts;
using BaiduDiskPlugin.Domain.Transfers;
using BaiduDiskPlugin.Features.TransferCenter;
using BaiduDiskPlugin.Features.Login;
using Xunit;

namespace BaiduDiskPlugin.Tests;

[Collection("Avalonia serial")]
public sealed class G5TransferCoordinatorTests
{
    [Theory]
    [InlineData(TransferTaskStatus.Completed, TransferTaskStatus.Running)]
    [InlineData(TransferTaskStatus.Queued, TransferTaskStatus.Completed)]
    [InlineData(TransferTaskStatus.WaitingForAuthentication, TransferTaskStatus.Completed)]
    public void 状态机拒绝绕过业务步骤的转换(TransferTaskStatus current, TransferTaskStatus next)
    {
        Assert.False(TransferTaskStateMachine.CanTransition(current, next));
        Assert.Throws<InvalidOperationException>(() => TransferTaskStateMachine.Ensure(current, next));
    }

    [Fact]
    public void 等待认证任务仍允许用户进入取消流程()
    {
        Assert.True(TransferTaskStateMachine.CanTransition(TransferTaskStatus.WaitingForAuthentication, TransferTaskStatus.Cancelling));
    }

    [Fact]
    public async Task 启动时把运行中和取消中的任务恢复为中断()
    {
        var store = new MemoryStore([TaskRecord(TransferDirection.Upload, TransferTaskStatus.Running), TaskRecord(TransferDirection.Download, TransferTaskStatus.Cancelling)]);
        var coordinator = CreateCoordinator(store, new ImmediateExecutor(TransferDirection.Upload), new ImmediateExecutor(TransferDirection.Download));

        await coordinator.StartAsync(CancellationToken.None);

        Assert.All(coordinator.Snapshot, task => Assert.Equal(TransferTaskStatus.Interrupted, task.Status));
        Assert.All(coordinator.Snapshot, task => Assert.Equal("上次运行被中断，请显式重试。", task.SafeError));
        await coordinator.StopAsync(CancellationToken.None);
    }

    [Fact]
    public async Task 上传和下载各有一个独立Worker可以并行开始()
    {
        var upload = new GateExecutor(TransferDirection.Upload);
        var download = new GateExecutor(TransferDirection.Download);
        var coordinator = CreateCoordinator(new MemoryStore(), upload, download);
        await coordinator.StartAsync(CancellationToken.None);

        await coordinator.SubmitAsync(TaskRecord(TransferDirection.Upload), CancellationToken.None);
        await coordinator.SubmitAsync(TaskRecord(TransferDirection.Download), CancellationToken.None);
        await Task.WhenAll(upload.FirstStarted, download.FirstStarted).WaitAsync(TimeSpan.FromSeconds(2));

        upload.ReleaseAll();
        download.ReleaseAll();
        await WaitForAsync(() => coordinator.Snapshot.All(task => task.Status == TransferTaskStatus.Completed));
        await coordinator.StopAsync(CancellationToken.None);
    }

    [Fact]
    public async Task 同一方向保持串行且重试复用任务身份并增加Attempt()
    {
        var upload = new GateExecutor(TransferDirection.Upload);
        var coordinator = CreateCoordinator(new MemoryStore(), upload, new ImmediateExecutor(TransferDirection.Download));
        await coordinator.StartAsync(CancellationToken.None);
        var task = TaskRecord(TransferDirection.Upload);

        await coordinator.SubmitAsync(task, CancellationToken.None);
        await upload.FirstStarted.WaitAsync(TimeSpan.FromSeconds(2));
        await coordinator.CancelAsync(task.Id, CancellationToken.None);
        await WaitForAsync(() => coordinator.Snapshot.Single().Status == TransferTaskStatus.Interrupted);
        await coordinator.RetryAsync(task.Id, CancellationToken.None);
        await upload.SecondStarted.WaitAsync(TimeSpan.FromSeconds(2));

        var retried = coordinator.Snapshot.Single();
        Assert.Equal(task.Id, retried.Id);
        Assert.Equal(1, retried.Attempt);
        Assert.Equal(2, upload.CallCount);
        upload.ReleaseAll();
        await WaitForAsync(() => coordinator.Snapshot.Single().Status == TransferTaskStatus.Completed);
        await coordinator.StopAsync(CancellationToken.None);
    }

    [Fact]
    public async Task 状态转换立即持久化而密集进度不会逐条写盘()
    {
        var store = new MemoryStore();
        var executor = new ProgressBurstExecutor();
        var coordinator = CreateCoordinator(store, executor, new ImmediateExecutor(TransferDirection.Download));
        await coordinator.StartAsync(CancellationToken.None);

        await coordinator.SubmitAsync(TaskRecord(TransferDirection.Upload), CancellationToken.None);
        await WaitForAsync(() => coordinator.Snapshot.Single().Status == TransferTaskStatus.Completed);

        Assert.True(store.SaveCount >= 4); // 启动、提交、Running、Completed。
        Assert.True(store.SaveCount < 50, $"1000 次进度不应导致逐条写盘，实际 {store.SaveCount} 次。");
        Assert.Equal(100, coordinator.Snapshot.Single().TransferredBytes);
        await coordinator.StopAsync(CancellationToken.None);
    }

    [Fact]
    public void Tool销毁只退订观察者且真实View可在Headless环境创建()
    {
        EnsureAvalonia();
        var coordinator = new RecordingCoordinator([TaskRecord(TransferDirection.Upload)]);
        var tool = new TransferCenterToolViewModel(coordinator, new ImmediateDispatcher(), new RecordingDirectoryLauncher(), new ErrorPresentationService());
        Assert.Single(tool.Items);

        tool.Dispose();
        coordinator.Raise([]);

        Assert.Single(tool.Items);
        Assert.Equal(0, coordinator.StopCount);
        Assert.NotNull(new TransferCenterToolView());
        Assert.NotNull(new LoginWindow());
    }

    private static BaiduTransferCoordinator CreateCoordinator(MemoryStore store, params ITransferTaskExecutor[] executors) =>
        new(store, executors, new FixedClock(), new CoordinatorAccountSession());

    private static TransferTaskRecord TaskRecord(TransferDirection direction, TransferTaskStatus status = TransferTaskStatus.Queued)
    {
        var id = Guid.NewGuid();
        return new TransferTaskRecord(
            id, direction, "account", 7, direction == TransferDirection.Upload ? "upload.bin" : "download.bin",
            direction == TransferDirection.Upload ? "C:\\tests\\upload.bin" : "/apps/test/download.bin",
            direction == TransferDirection.Upload ? "/apps/test/upload.bin" : "C:\\tests\\download.bin",
            direction == TransferDirection.Download ? 42 : null, 100, "abc", status, 0, 0, 0,
            FixedClock.Value, FixedClock.Value, null, null);
    }

    private static async Task WaitForAsync(Func<bool> condition)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(3));
        while (!condition()) await Task.Delay(10, timeout.Token);
    }

    private sealed class FixedClock : IClock
    {
        public static readonly DateTimeOffset Value = new(2026, 8, 29, 0, 0, 0, TimeSpan.Zero);
        public DateTimeOffset UtcNow => Value;
    }

    private sealed class CoordinatorAccountSession : IBaiduAccountSession
    {
        public AccountSessionSnapshot Snapshot { get; } = new(AccountSessionState.Authenticated,
            new BaiduApplicationSettings("app", "/apps/test", true), new AccountSnapshot("account", "测试", 0, 100, 0, 7), null);
        public event EventHandler<AccountSessionSnapshot>? Changed { add { } remove { } }
        public Task InitializeAsync(CancellationToken cancellationToken) => Task.CompletedTask;
        public Task TryRestoreAccountAsync(CancellationToken cancellationToken) => Task.CompletedTask;
        public Task ConfigureAsync(BaiduApplicationSettings settings, string secretKey, CredentialPersistenceMode mode, CancellationToken cancellationToken) => Task.CompletedTask;
        public Task AcceptTokensAsync(TokenSet tokens, CancellationToken cancellationToken) => Task.CompletedTask;
        public Task<T> ExecuteAsync<T>(Func<string, CancellationToken, Task<T>> operation, bool replayAllowed, CancellationToken cancellationToken) => operation("token", cancellationToken);
        public Task SignOutAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    }

    private sealed class MemoryStore(IReadOnlyList<TransferTaskRecord>? initial = null) : ITransferTaskStore
    {
        private IReadOnlyList<TransferTaskRecord> _tasks = initial ?? [];
        public int SaveCount;
        public Task<IReadOnlyList<TransferTaskRecord>> LoadAsync(CancellationToken cancellationToken) => Task.FromResult(_tasks);
        public Task SaveAsync(IReadOnlyCollection<TransferTaskRecord> tasks, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref SaveCount);
            _tasks = tasks.ToArray();
            return Task.CompletedTask;
        }
    }

    private sealed class ImmediateExecutor(TransferDirection direction) : ITransferTaskExecutor
    {
        public TransferDirection Direction { get; } = direction;
        public Task ExecuteAsync(TransferTaskRecord task, IProgress<TransferProgress> progress, CancellationToken cancellationToken) => Task.CompletedTask;
    }

    private sealed class GateExecutor(TransferDirection direction) : ITransferTaskExecutor
    {
        private readonly TaskCompletionSource _first = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource _second = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource _release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TransferDirection Direction { get; } = direction;
        public int CallCount;
        public Task FirstStarted => _first.Task;
        public Task SecondStarted => _second.Task;
        public async Task ExecuteAsync(TransferTaskRecord task, IProgress<TransferProgress> progress, CancellationToken cancellationToken)
        {
            var call = Interlocked.Increment(ref CallCount);
            (call == 1 ? _first : _second).TrySetResult();
            await _release.Task.WaitAsync(cancellationToken);
        }
        public void ReleaseAll() => _release.TrySetResult();
    }

    private sealed class ProgressBurstExecutor : ITransferTaskExecutor
    {
        public TransferDirection Direction => TransferDirection.Upload;
        public Task ExecuteAsync(TransferTaskRecord task, IProgress<TransferProgress> progress, CancellationToken cancellationToken)
        {
            for (var index = 1; index <= 1000; index++) progress.Report(new TransferProgress(index / 10, 100, 4096));
            return Task.CompletedTask;
        }
    }

    private sealed class ImmediateDispatcher : IUiDispatcher
    {
        public bool CheckAccess() => true;
        public void Post(Action action) => action();
    }

    private sealed class RecordingDirectoryLauncher : ILocalDirectoryLauncher
    {
        public Task OpenContainingDirectoryAsync(string filePath, CancellationToken cancellationToken) => Task.CompletedTask;
    }

    private sealed class RecordingCoordinator(IReadOnlyList<TransferTaskRecord> snapshot) : IBaiduTransferCoordinator
    {
        public IReadOnlyList<TransferTaskRecord> Snapshot { get; private set; } = snapshot;
        public int StopCount;
        public event EventHandler<IReadOnlyList<TransferTaskRecord>>? Changed;
        public Task StartAsync(CancellationToken cancellationToken) => Task.CompletedTask;
        public Task StopAsync(CancellationToken cancellationToken) { StopCount++; return Task.CompletedTask; }
        public Task SubmitAsync(TransferTaskRecord task, CancellationToken cancellationToken) => Task.CompletedTask;
        public Task CancelAsync(Guid taskId, CancellationToken cancellationToken) => Task.CompletedTask;
        public Task RetryAsync(Guid taskId, CancellationToken cancellationToken) => Task.CompletedTask;
        public void Raise(IReadOnlyList<TransferTaskRecord> value) { Snapshot = value; Changed?.Invoke(this, value); }
    }

    private static readonly object AvaloniaGate = new();
    private static bool _avaloniaInitialized;
    private static void EnsureAvalonia()
    {
        lock (AvaloniaGate)
        {
            if (_avaloniaInitialized) return;
            if (Avalonia.Application.Current is null)
                AppBuilder.Configure<TestApplication>().UseHeadless(new AvaloniaHeadlessPlatformOptions()).SetupWithoutStarting();
            _avaloniaInitialized = true;
        }
    }
    private sealed class TestApplication : Avalonia.Application;
}
