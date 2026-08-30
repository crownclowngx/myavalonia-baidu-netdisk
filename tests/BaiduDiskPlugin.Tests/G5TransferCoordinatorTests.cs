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
    public async Task 完成任务持久化执行器确认的实际目标路径()
    {
        var coordinator = CreateCoordinator(
            new MemoryStore(),
            new ImmediateExecutor(TransferDirection.Upload, "/apps/test/upload (1).bin"),
            new ImmediateExecutor(TransferDirection.Download));
        await coordinator.StartAsync(CancellationToken.None);

        await coordinator.SubmitAsync(TaskRecord(TransferDirection.Upload), CancellationToken.None);
        await WaitForAsync(() => coordinator.Snapshot.Single().Status == TransferTaskStatus.Completed);

        Assert.Equal("/apps/test/upload (1).bin", coordinator.Snapshot.Single().Target);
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

    [Fact]
    public async Task 清空只删除指定终态且活动任务不能移除()
    {
        var completed = TaskRecord(TransferDirection.Download, TransferTaskStatus.Completed);
        var failed = TaskRecord(TransferDirection.Upload, TransferTaskStatus.Failed);
        var active = TaskRecord(TransferDirection.Upload, TransferTaskStatus.Queued);
        var store = new MemoryStore([completed, failed, active]);
        var coordinator = CreateCoordinator(store, new ImmediateExecutor(TransferDirection.Upload), new ImmediateExecutor(TransferDirection.Download));
        await coordinator.StartAsync(CancellationToken.None);
        var savesBeforeClear = store.SaveCount;

        var result = await coordinator.ClearTerminalAsync(TransferHistoryScope.Completed, CancellationToken.None);

        Assert.Equal(1, result.Succeeded);
        Assert.DoesNotContain(coordinator.Snapshot, task => task.Id == completed.Id);
        Assert.Contains(coordinator.Snapshot, task => task.Id == failed.Id);
        Assert.Contains(coordinator.Snapshot, task => task.Id == active.Id);
        Assert.Equal(savesBeforeClear + 1, store.SaveCount);
        await Assert.ThrowsAsync<InvalidOperationException>(() => coordinator.RemoveTerminalAsync(active.Id, CancellationToken.None));
        await coordinator.StopAsync(CancellationToken.None);
    }

    [Fact]
    public async Task 清空持久化失败会恢复内存记录()
    {
        var completed = TaskRecord(TransferDirection.Download, TransferTaskStatus.Completed);
        var store = new MemoryStore([completed]);
        var coordinator = CreateCoordinator(store, new ImmediateExecutor(TransferDirection.Upload), new ImmediateExecutor(TransferDirection.Download));
        await coordinator.StartAsync(CancellationToken.None);
        store.FailNextSave = true;

        await Assert.ThrowsAsync<IOException>(() => coordinator.ClearTerminalAsync(TransferHistoryScope.Completed, CancellationToken.None));

        Assert.Contains(coordinator.Snapshot, task => task.Id == completed.Id);
        await coordinator.StopAsync(CancellationToken.None);
    }

    [Fact]
    public async Task 批量取消只处理活动任务并形成稳定中断状态()
    {
        var queued = TaskRecord(TransferDirection.Upload, TransferTaskStatus.Queued);
        var waiting = TaskRecord(TransferDirection.Download, TransferTaskStatus.WaitingForAuthentication);
        var completed = TaskRecord(TransferDirection.Download, TransferTaskStatus.Completed);
        var coordinator = CreateCoordinator(new MemoryStore([queued, waiting, completed]), new ImmediateExecutor(TransferDirection.Upload), new ImmediateExecutor(TransferDirection.Download));
        await coordinator.StartAsync(CancellationToken.None);

        var result = await coordinator.CancelAllAsync(CancellationToken.None);

        Assert.Equal(2, result.Succeeded);
        Assert.Equal(TransferTaskStatus.Interrupted, coordinator.Snapshot.Single(task => task.Id == queued.Id).Status);
        Assert.Equal(TransferTaskStatus.Interrupted, coordinator.Snapshot.Single(task => task.Id == waiting.Id).Status);
        Assert.Equal(TransferTaskStatus.Completed, coordinator.Snapshot.Single(task => task.Id == completed.Id).Status);
        await coordinator.StopAsync(CancellationToken.None);
    }

    [Fact]
    public void 高频快照更新保持同一任务行实例并更新汇总()
    {
        var task = TaskRecord(TransferDirection.Download, TransferTaskStatus.Running);
        var coordinator = new RecordingCoordinator([task]);
        using var tool = new TransferCenterToolViewModel(coordinator, new ImmediateDispatcher(), new RecordingDirectoryLauncher(), new ErrorPresentationService());
        var firstRow = Assert.Single(tool.Items);

        coordinator.Raise([task with { TransferredBytes = 50, BytesPerSecond = 2048 }]);

        var updatedRow = Assert.Single(tool.Items);
        Assert.Same(firstRow, updatedRow);
        Assert.Equal(50, updatedRow.ProgressPercent);
        Assert.Equal(2048, tool.TotalBytesPerSecond);
        Assert.Equal("进行中 1", tool.ActiveFilterText);
    }

    [Fact]
    public void 批量清空先进入确认态且明确不会删除文件()
    {
        var task = TaskRecord(TransferDirection.Download, TransferTaskStatus.Completed);
        var coordinator = new RecordingCoordinator([task]);
        using var tool = new TransferCenterToolViewModel(coordinator, new ImmediateDispatcher(), new RecordingDirectoryLauncher(), new ErrorPresentationService());
        tool.ShowCompletedCommand.Execute(null);

        tool.RequestClearCompletedCommand.Execute(null);

        Assert.True(tool.IsConfirmationPending);
        Assert.Contains("1 条", tool.ConfirmationTitle, StringComparison.Ordinal);
        Assert.Contains("不会删除本地或网盘文件", tool.ConfirmationDescription, StringComparison.Ordinal);
        tool.CancelBulkActionCommand.Execute(null);
        Assert.False(tool.IsConfirmationPending);
    }

    [Fact]
    public async Task 批量重试只接受当前账号并复用任务身份()
    {
        var failed = TaskRecord(TransferDirection.Upload, TransferTaskStatus.Failed);
        var interrupted = TaskRecord(TransferDirection.Download, TransferTaskStatus.Interrupted);
        var otherAccount = TaskRecord(TransferDirection.Upload, TransferTaskStatus.Failed) with { AccountId = "other" };
        var upload = new GateExecutor(TransferDirection.Upload);
        var download = new GateExecutor(TransferDirection.Download);
        var coordinator = CreateCoordinator(new MemoryStore([failed, interrupted, otherAccount]), upload, download);
        await coordinator.StartAsync(CancellationToken.None);

        var result = await coordinator.RetryAllAsync(CancellationToken.None);

        Assert.Equal(3, result.Requested);
        Assert.Equal(2, result.Succeeded);
        Assert.Equal(1, result.Skipped);
        await Task.WhenAll(upload.FirstStarted, download.FirstStarted).WaitAsync(TimeSpan.FromSeconds(2));
        Assert.Equal(1, coordinator.Snapshot.Single(task => task.Id == failed.Id).Attempt);
        Assert.Equal(1, coordinator.Snapshot.Single(task => task.Id == interrupted.Id).Attempt);
        Assert.Equal(TransferTaskStatus.Failed, coordinator.Snapshot.Single(task => task.Id == otherAccount.Id).Status);
        upload.ReleaseAll();
        download.ReleaseAll();
        await WaitForAsync(() => coordinator.Snapshot.Where(task => task.AccountId == "account").All(task => task.Status == TransferTaskStatus.Completed));
        await coordinator.StopAsync(CancellationToken.None);
    }

    [Fact]
    public async Task Tool命令异常会显示安全通知且不会离开当前筛选()
    {
        var task = TaskRecord(TransferDirection.Upload, TransferTaskStatus.Failed);
        var coordinator = new FailingActionCoordinator([task]);
        using var tool = new TransferCenterToolViewModel(coordinator, new ImmediateDispatcher(), new RecordingDirectoryLauncher(),
            new ErrorPresentationService(), new CoordinatorAccountSession());
        tool.ShowFailedCommand.Execute(null);
        var row = Assert.Single(tool.Items);

        await row.RetryCommand.ExecuteAsync(null);

        Assert.True(tool.IsNoticeError);
        Assert.Equal(TransferTaskFilter.Failed, tool.Filter);
        Assert.Contains("测试拒绝重试", tool.Notice, StringComparison.Ordinal);
        Assert.False(row.IsBusy);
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
        public bool FailNextSave;
        public Task<IReadOnlyList<TransferTaskRecord>> LoadAsync(CancellationToken cancellationToken) => Task.FromResult(_tasks);
        public Task SaveAsync(IReadOnlyCollection<TransferTaskRecord> tasks, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref SaveCount);
            if (FailNextSave) { FailNextSave = false; throw new IOException("测试持久化失败。"); }
            _tasks = tasks.ToArray();
            return Task.CompletedTask;
        }
    }

    private sealed class ImmediateExecutor(TransferDirection direction, string? actualTarget = null) : ITransferTaskExecutor
    {
        public TransferDirection Direction { get; } = direction;
        public Task<TransferExecutionResult> ExecuteAsync(TransferTaskRecord task, IProgress<TransferProgress> progress, CancellationToken cancellationToken) =>
            Task.FromResult(new TransferExecutionResult(actualTarget));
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
        public async Task<TransferExecutionResult> ExecuteAsync(TransferTaskRecord task, IProgress<TransferProgress> progress, CancellationToken cancellationToken)
        {
            var call = Interlocked.Increment(ref CallCount);
            (call == 1 ? _first : _second).TrySetResult();
            await _release.Task.WaitAsync(cancellationToken);
            return new TransferExecutionResult();
        }
        public void ReleaseAll() => _release.TrySetResult();
    }

    private sealed class ProgressBurstExecutor : ITransferTaskExecutor
    {
        public TransferDirection Direction => TransferDirection.Upload;
        public Task<TransferExecutionResult> ExecuteAsync(TransferTaskRecord task, IProgress<TransferProgress> progress, CancellationToken cancellationToken)
        {
            for (var index = 1; index <= 1000; index++) progress.Report(new TransferProgress(index / 10, 100, 4096));
            return Task.FromResult(new TransferExecutionResult());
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
        public Task RemoveTerminalAsync(Guid taskId, CancellationToken cancellationToken) => Task.CompletedTask;
        public Task<TransferBatchResult> ClearTerminalAsync(TransferHistoryScope scope, CancellationToken cancellationToken) => Task.FromResult(new TransferBatchResult(0, 0, 0, 0));
        public Task<TransferBatchResult> CancelAllAsync(CancellationToken cancellationToken) => Task.FromResult(new TransferBatchResult(0, 0, 0, 0));
        public Task<TransferBatchResult> RetryAllAsync(CancellationToken cancellationToken) => Task.FromResult(new TransferBatchResult(0, 0, 0, 0));
        public void Raise(IReadOnlyList<TransferTaskRecord> value) { Snapshot = value; Changed?.Invoke(this, value); }
    }

    private sealed class FailingActionCoordinator(IReadOnlyList<TransferTaskRecord> snapshot) : IBaiduTransferCoordinator
    {
        public IReadOnlyList<TransferTaskRecord> Snapshot { get; } = snapshot;
        public event EventHandler<IReadOnlyList<TransferTaskRecord>>? Changed { add { } remove { } }
        public Task StartAsync(CancellationToken cancellationToken) => Task.CompletedTask;
        public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
        public Task SubmitAsync(TransferTaskRecord task, CancellationToken cancellationToken) => Task.CompletedTask;
        public Task CancelAsync(Guid taskId, CancellationToken cancellationToken) => Task.CompletedTask;
        public Task RetryAsync(Guid taskId, CancellationToken cancellationToken) => Task.FromException(new InvalidOperationException("测试拒绝重试。"));
        public Task RemoveTerminalAsync(Guid taskId, CancellationToken cancellationToken) => Task.CompletedTask;
        public Task<TransferBatchResult> ClearTerminalAsync(TransferHistoryScope scope, CancellationToken cancellationToken) => Task.FromResult(new TransferBatchResult(0, 0, 0, 0));
        public Task<TransferBatchResult> CancelAllAsync(CancellationToken cancellationToken) => Task.FromResult(new TransferBatchResult(0, 0, 0, 0));
        public Task<TransferBatchResult> RetryAllAsync(CancellationToken cancellationToken) => Task.FromResult(new TransferBatchResult(0, 0, 0, 0));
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
