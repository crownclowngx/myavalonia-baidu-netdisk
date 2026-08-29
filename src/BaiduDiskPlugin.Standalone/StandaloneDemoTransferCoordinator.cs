using BaiduDiskPlugin.Application.Transfers;
using BaiduDiskPlugin.Domain.Errors;
using BaiduDiskPlugin.Domain.Transfers;

namespace BaiduDiskPlugin.Standalone;

/// <summary>
/// Standalone 专用的视觉演示数据源。它只实现端口所要求的最小快照变换，不复制正式 Coordinator 的
/// Channel、worker、账号代际或持久化算法；正式插件和测试项目都不会引用此类型。
/// </summary>
internal sealed class StandaloneDemoTransferCoordinator : IBaiduTransferCoordinator
{
    private readonly object _gate = new();
    private readonly Dictionary<Guid, TransferTaskRecord> _tasks = CreateTasks().ToDictionary(task => task.Id);

    public IReadOnlyList<TransferTaskRecord> Snapshot
    {
        get { lock (_gate) return _tasks.Values.OrderByDescending(task => task.CreatedAt).ToArray(); }
    }

    public event EventHandler<IReadOnlyList<TransferTaskRecord>>? Changed;
    public Task StartAsync(CancellationToken cancellationToken) { cancellationToken.ThrowIfCancellationRequested(); Publish(); return Task.CompletedTask; }
    public Task StopAsync(CancellationToken cancellationToken) { cancellationToken.ThrowIfCancellationRequested(); return Task.CompletedTask; }

    public Task SubmitAsync(TransferTaskRecord task, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_gate) _tasks[task.Id] = task;
        Publish();
        return Task.CompletedTask;
    }

    public Task CancelAsync(Guid taskId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_gate)
        {
            var task = Get(taskId);
            _tasks[taskId] = task with { Status = TransferTaskStatus.Interrupted, BytesPerSecond = 0, SafeError = "任务已取消。", UpdatedAt = DateTimeOffset.Now };
        }
        Publish();
        return Task.CompletedTask;
    }

    public Task RetryAsync(Guid taskId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_gate)
        {
            var task = Get(taskId);
            _tasks[taskId] = task with { Status = TransferTaskStatus.Queued, TransferredBytes = 0, BytesPerSecond = 0, Attempt = task.Attempt + 1, ErrorCategory = null, SafeError = null, UpdatedAt = DateTimeOffset.Now };
        }
        Publish();
        return Task.CompletedTask;
    }

    public Task RemoveTerminalAsync(Guid taskId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_gate)
        {
            var task = Get(taskId);
            if (task.Status is not (TransferTaskStatus.Completed or TransferTaskStatus.Failed or TransferTaskStatus.Interrupted))
                throw new InvalidOperationException("活动任务不能清空。");
            _tasks.Remove(taskId);
        }
        Publish();
        return Task.CompletedTask;
    }

    public Task<TransferBatchResult> ClearTerminalAsync(TransferHistoryScope scope, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        int[] counts;
        lock (_gate)
        {
            var ids = _tasks.Values.Where(task => scope == TransferHistoryScope.Completed
                    ? task.Status == TransferTaskStatus.Completed
                    : task.Status is TransferTaskStatus.Failed or TransferTaskStatus.Interrupted)
                .Select(task => task.Id).ToArray();
            foreach (var id in ids) _tasks.Remove(id);
            counts = [ids.Length];
        }
        Publish();
        return Task.FromResult(new TransferBatchResult(counts[0], counts[0], 0, 0));
    }

    public async Task<TransferBatchResult> CancelAllAsync(CancellationToken cancellationToken)
    {
        var ids = Snapshot.Where(task => task.Status is TransferTaskStatus.Queued or TransferTaskStatus.Running or TransferTaskStatus.WaitingForAuthentication).Select(task => task.Id).ToArray();
        foreach (var id in ids) await CancelAsync(id, cancellationToken);
        return new TransferBatchResult(ids.Length, ids.Length, 0, 0);
    }

    public async Task<TransferBatchResult> RetryAllAsync(CancellationToken cancellationToken)
    {
        var ids = Snapshot.Where(task => task.Status is TransferTaskStatus.Failed or TransferTaskStatus.Interrupted).Select(task => task.Id).ToArray();
        foreach (var id in ids) await RetryAsync(id, cancellationToken);
        return new TransferBatchResult(ids.Length, ids.Length, 0, 0);
    }

    private TransferTaskRecord Get(Guid id) => _tasks.TryGetValue(id, out var task) ? task : throw new KeyNotFoundException("未找到演示任务。");
    private void Publish() => Changed?.Invoke(this, Snapshot);

    private static IReadOnlyList<TransferTaskRecord> CreateTasks()
    {
        var now = DateTimeOffset.Now;
        return
        [
            CreateTask("设计文档.pdf", TransferDirection.Download, TransferTaskStatus.Running, 91, 120, 3_200_000, now),
            CreateTask("图片归档.zip", TransferDirection.Upload, TransferTaskStatus.Queued, 0, 240, 0, now.AddMinutes(-1)),
            CreateTask("等待账号.bin", TransferDirection.Download, TransferTaskStatus.WaitingForAuthentication, 12, 80, 0, now.AddMinutes(-2), "账号已退出，登录同一账号后可显式重试。", BaiduErrorCategory.Authentication),
            CreateTask("已完成资料.docx", TransferDirection.Download, TransferTaskStatus.Completed, 35, 35, 0, now.AddMinutes(-3)),
            CreateTask("上传失败.iso", TransferDirection.Upload, TransferTaskStatus.Failed, 64, 500, 0, now.AddMinutes(-4), "网络连接中断，传输未完成。", BaiduErrorCategory.TransientNetwork),
            CreateTask("用户取消.txt", TransferDirection.Download, TransferTaskStatus.Interrupted, 5, 20, 0, now.AddMinutes(-5), "任务已取消。")
        ];
    }

    private static TransferTaskRecord CreateTask(string name, TransferDirection direction, TransferTaskStatus status, long transferred, long total, double speed,
        DateTimeOffset created, string? error = null, BaiduErrorCategory? category = null) => new(
        Guid.NewGuid(), direction, "standalone-demo", 1, name,
        direction == TransferDirection.Upload ? $"C:\\StandaloneDemo\\{name}" : $"/apps/demo/{name}",
        direction == TransferDirection.Upload ? $"/apps/demo/{name}" : $"C:\\StandaloneDemo\\{name}",
        direction == TransferDirection.Download ? Random.Shared.NextInt64(1, long.MaxValue) : null,
        total * 1024 * 1024, null, status, transferred * 1024 * 1024, speed, status == TransferTaskStatus.Failed ? 1 : 0,
        created, created, category, error);
}
