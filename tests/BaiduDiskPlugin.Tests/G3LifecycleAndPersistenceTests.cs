using BaiduDiskPlugin.Application.Authentication;
using BaiduDiskPlugin.Application.Transfers;
using BaiduDiskPlugin.Domain.Accounts;
using BaiduDiskPlugin.Domain.Transfers;
using BaiduDiskPlugin.Infrastructure.Persistence;
using BaiduDiskPlugin.Plugin;
using Xunit;

namespace BaiduDiskPlugin.Tests;

public sealed class G3LifecycleAndPersistenceTests
{
    [Fact]
    public async Task 任务快照原子往返且不保存dlink字段()
    {
        using var directory = new TemporaryDirectory();
        var paths = new BaiduDiskDataPaths(directory.Path);
        var store = new JsonTransferTaskStore(paths);
        var task = TaskRecord(TransferTaskStatus.Queued);

        await store.SaveAsync([task], CancellationToken.None);
        var loaded = await store.LoadAsync(CancellationToken.None);

        Assert.Equal(task, Assert.Single(loaded));
        var json = await File.ReadAllTextAsync(paths.TransferTasksFile);
        Assert.DoesNotContain("dlink", json, StringComparison.OrdinalIgnoreCase);
        Assert.Empty(Directory.GetFiles(paths.DataDirectory, "*.tmp-*"));
    }

    [Fact]
    public async Task 损坏任务快照隔离后返回空集合()
    {
        using var directory = new TemporaryDirectory();
        var paths = new BaiduDiskDataPaths(directory.Path);
        Directory.CreateDirectory(paths.DataDirectory);
        await File.WriteAllTextAsync(paths.TransferTasksFile, "{broken");
        var store = new JsonTransferTaskStore(paths);

        Assert.Empty(await store.LoadAsync(CancellationToken.None));
        Assert.Single(Directory.GetFiles(paths.DataDirectory, "transfers.json.corrupt-*"));
    }

    [Fact]
    public async Task 初始化不等待后台账号验证即可Ready()
    {
        using var directory = new TemporaryDirectory();
        var readiness = new BaiduDiskPluginReadiness();
        var account = new BlockingAccountSession();
        var runtime = new RecordingRuntime();
        var lifecycle = new BaiduDiskPluginLifecycle(
            new BaiduDiskDataPaths(directory.Path),
            new MemoryTaskStore(),
            account,
            runtime,
            readiness);

        await lifecycle.InitializeAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(1));

        Assert.True(readiness.Snapshot.IsReady);
        Assert.True(runtime.Started);
        Assert.True(account.RestoreStarted);
        await lifecycle.ShutdownAsync(CancellationToken.None);
        Assert.Equal(BaiduDiskReadinessState.Stopped, readiness.Snapshot.State);
        Assert.True(runtime.Stopped);
    }

    [Fact]
    public async Task 生命周期按确定顺序推进状态并创建数据目录()
    {
        using var directory = new TemporaryDirectory(create: false);
        var readiness = new BaiduDiskPluginReadiness();
        var states = new List<BaiduDiskReadinessState>();
        readiness.Changed += (_, snapshot) => states.Add(snapshot.State);
        var lifecycle = new BaiduDiskPluginLifecycle(
            new BaiduDiskDataPaths(directory.Path),
            new MemoryTaskStore(),
            new CompletedAccountSession(),
            new RecordingRuntime(),
            readiness);

        await lifecycle.InitializeAsync(CancellationToken.None);
        await lifecycle.ShutdownAsync(CancellationToken.None);

        Assert.True(Directory.Exists(Path.Combine(directory.Path, "MyAvaloniaManagement", "Plugins", "myavalonia.plugin.baidu.netdisk")));
        Assert.Equal(
            [BaiduDiskReadinessState.Initializing, BaiduDiskReadinessState.Ready, BaiduDiskReadinessState.Stopping, BaiduDiskReadinessState.Stopped],
            states);
    }

    [Fact]
    public void 数据路径只由LocalApplicationData根和稳定插件身份决定()
    {
        var paths = new BaiduDiskDataPaths("X:\\isolated-root");

        Assert.Equal(
            Path.Combine("X:\\isolated-root", "MyAvaloniaManagement", "Plugins", "myavalonia.plugin.baidu.netdisk"),
            paths.DataDirectory);
        Assert.DoesNotContain(Environment.CurrentDirectory, paths.DataDirectory, StringComparison.OrdinalIgnoreCase);
    }

    private static TransferTaskRecord TaskRecord(TransferTaskStatus status) => new(
        Guid.Parse("11111111-1111-1111-1111-111111111111"),
        TransferDirection.Upload,
        "account",
        1,
        "file.bin",
        "C:\\safe-test\\file.bin",
        "/apps/test/file.bin",
        null,
        100,
        "abc",
        status,
        0,
        0,
        new DateTimeOffset(2026, 8, 29, 0, 0, 0, TimeSpan.Zero),
        new DateTimeOffset(2026, 8, 29, 0, 0, 0, TimeSpan.Zero),
        null,
        null);

    private sealed class MemoryTaskStore : ITransferTaskStore
    {
        public Task<IReadOnlyList<TransferTaskRecord>> LoadAsync(CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<TransferTaskRecord>>([]);
        public Task SaveAsync(IReadOnlyCollection<TransferTaskRecord> tasks, CancellationToken cancellationToken) => Task.CompletedTask;
    }

    private sealed class RecordingRuntime : ITransferRuntimeLifecycle
    {
        public bool Started;
        public bool Stopped;
        public Task StartAsync(CancellationToken cancellationToken) { Started = true; return Task.CompletedTask; }
        public Task StopAsync(CancellationToken cancellationToken) { Stopped = true; return Task.CompletedTask; }
    }

    private class CompletedAccountSession : IBaiduAccountSession
    {
        public AccountSessionSnapshot Snapshot { get; } = new(AccountSessionState.SignedOut, null, null, null);
        public event EventHandler<AccountSessionSnapshot>? Changed { add { } remove { } }
        public Task InitializeAsync(CancellationToken cancellationToken) => Task.CompletedTask;
        public virtual Task TryRestoreAccountAsync(CancellationToken cancellationToken) => Task.CompletedTask;
        public Task ConfigureAsync(BaiduApplicationSettings settings, string secretKey, CredentialPersistenceMode mode, CancellationToken cancellationToken) => Task.CompletedTask;
        public Task AcceptTokensAsync(TokenSet tokens, CancellationToken cancellationToken) => Task.CompletedTask;
        public Task<T> ExecuteAsync<T>(Func<string, CancellationToken, Task<T>> operation, bool replayAllowed, CancellationToken cancellationToken) => operation("token", cancellationToken);
        public Task SignOutAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    }

    private sealed class BlockingAccountSession : CompletedAccountSession
    {
        public bool RestoreStarted;
        public override async Task TryRestoreAccountAsync(CancellationToken cancellationToken)
        {
            RestoreStarted = true;
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
        }
    }

    private sealed class TemporaryDirectory : IDisposable
    {
        public TemporaryDirectory(bool create = true)
        {
            Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "BaiduDiskPlugin.G3", Guid.NewGuid().ToString("N"));
            if (create) Directory.CreateDirectory(Path);
        }
        public string Path { get; }
        public void Dispose() { if (Directory.Exists(Path)) Directory.Delete(Path, recursive: true); }
    }
}
