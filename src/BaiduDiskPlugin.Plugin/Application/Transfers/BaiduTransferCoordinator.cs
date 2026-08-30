using System.Threading.Channels;
using BaiduDiskPlugin.Application.Common;
using BaiduDiskPlugin.Domain.Transfers;
using BaiduDiskPlugin.Domain.Errors;
using BaiduDiskPlugin.Application.Authentication;

namespace BaiduDiskPlugin.Application.Transfers;

/// <summary>插件级传输队列、状态转换和持久化的唯一协调者。</summary>
internal sealed class BaiduTransferCoordinator(
    ITransferTaskStore store,
    IEnumerable<ITransferTaskExecutor> executors,
    IClock clock,
    IBaiduAccountSession accountSession) : IBaiduTransferCoordinator
{
    private readonly object _gate = new();
    private readonly SemaphoreSlim _persistGate = new(1, 1);
    private readonly SemaphoreSlim _userOperationGate = new(1, 1);
    private readonly Dictionary<Guid, TransferTaskRecord> _tasks = [];
    private readonly Dictionary<Guid, CancellationTokenSource> _active = [];
    private readonly IReadOnlyDictionary<TransferDirection, ITransferTaskExecutor> _executors =
        executors.GroupBy(value => value.Direction).ToDictionary(group => group.Key, group => group.Last());
    private readonly Channel<Guid> _uploads = Channel.CreateUnbounded<Guid>(new UnboundedChannelOptions { SingleReader = true });
    private readonly Channel<Guid> _downloads = Channel.CreateUnbounded<Guid>(new UnboundedChannelOptions { SingleReader = true });
    private CancellationTokenSource? _runtimeCancellation;
    private Task[] _workers = [];

    public IReadOnlyList<TransferTaskRecord> Snapshot
    {
        get { lock (_gate) return OrderedSnapshot(); }
    }

    public event EventHandler<IReadOnlyList<TransferTaskRecord>>? Changed;

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        if (_runtimeCancellation is not null) return;
        var restored = await store.LoadAsync(cancellationToken).ConfigureAwait(false);
        lock (_gate)
        {
            _tasks.Clear();
            foreach (var task in restored)
            {
                var normalized = task.Status is TransferTaskStatus.Running or TransferTaskStatus.Cancelling
                    ? task with
                    {
                        Status = TransferTaskStatus.Interrupted,
                        UpdatedAt = clock.UtcNow,
                        SafeError = "上次运行被中断，请显式重试。",
                        BytesPerSecond = 0
                    }
                    : task;
                _tasks[normalized.Id] = normalized;
            }
        }

        await PersistAsync(cancellationToken).ConfigureAwait(false);
        _runtimeCancellation = new CancellationTokenSource();
        accountSession.Changed += OnAccountChanged;
        _workers =
        [
            WorkerAsync(TransferDirection.Upload, _uploads.Reader, _runtimeCancellation.Token),
            WorkerAsync(TransferDirection.Download, _downloads.Reader, _runtimeCancellation.Token)
        ];
        Publish();
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        var runtime = _runtimeCancellation;
        if (runtime is null) return;
        accountSession.Changed -= OnAccountChanged;
        runtime.Cancel();
        CancellationTokenSource[] active;
        lock (_gate) active = _active.Values.ToArray();
        foreach (var cancellation in active) cancellation.Cancel();
        try { await Task.WhenAll(_workers).WaitAsync(cancellationToken).ConfigureAwait(false); }
        catch (OperationCanceledException) when (runtime.IsCancellationRequested) { }
        await PersistAsync(cancellationToken).ConfigureAwait(false);
        runtime.Dispose();
        _runtimeCancellation = null;
        _workers = [];
    }

    public async Task SubmitAsync(TransferTaskRecord task, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(task);
        if (task.Status != TransferTaskStatus.Queued) throw new ArgumentException("新任务必须处于 Queued。", nameof(task));
        lock (_gate)
        {
            if (_runtimeCancellation is null) throw new InvalidOperationException("传输协调器尚未启动。");
            if (!_tasks.TryAdd(task.Id, task)) throw new InvalidOperationException("传输任务身份已经存在。");
            TrimHistoryLocked();
        }
        await PersistAsync(cancellationToken).ConfigureAwait(false);
        Publish();
        Queue(task);
    }

    public async Task CancelAsync(Guid taskId, CancellationToken cancellationToken)
    {
        CancellationTokenSource? active;
        lock (_gate)
        {
            var task = GetTaskLocked(taskId);
            TransferTaskStateMachine.Ensure(task.Status, TransferTaskStatus.Cancelling);
            _tasks[taskId] = task with { Status = TransferTaskStatus.Cancelling, UpdatedAt = clock.UtcNow, BytesPerSecond = 0 };
            _active.TryGetValue(taskId, out active);
        }
        active?.Cancel();
        if (active is null)
        {
            lock (_gate)
            {
                var task = GetTaskLocked(taskId);
                TransferTaskStateMachine.Ensure(task.Status, TransferTaskStatus.Interrupted);
                _tasks[taskId] = task with { Status = TransferTaskStatus.Interrupted, SafeError = "任务已取消。", UpdatedAt = clock.UtcNow };
            }
        }
        await PersistAsync(cancellationToken).ConfigureAwait(false);
        Publish();
    }

    public async Task RetryAsync(Guid taskId, CancellationToken cancellationToken)
    {
        TransferTaskRecord queued;
        lock (_gate)
        {
            var task = GetTaskLocked(taskId);
            var account = accountSession.Snapshot.Account ?? throw new InvalidOperationException("请先登录后再重试任务。");
            if (!string.Equals(account.AccountId, task.AccountId, StringComparison.Ordinal))
                throw new InvalidOperationException("当前账号与任务所属账号不同，请重新提交任务。");
            TransferTaskStateMachine.Ensure(task.Status, TransferTaskStatus.Queued);
            queued = task with
            {
                AccountGeneration = account.Generation,
                Status = TransferTaskStatus.Queued,
                TransferredBytes = 0,
                BytesPerSecond = 0,
                Attempt = task.Attempt + 1,
                ErrorCategory = null,
                SafeError = null,
                UpdatedAt = clock.UtcNow
            };
            _tasks[taskId] = queued;
        }
        await PersistAsync(cancellationToken).ConfigureAwait(false);
        Publish();
        Queue(queued);
    }

    public async Task RemoveTerminalAsync(Guid taskId, CancellationToken cancellationToken)
    {
        await _userOperationGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        TransferTaskRecord removed;
        try
        {
            lock (_gate)
            {
                removed = GetTaskLocked(taskId);
                if (!IsTerminal(removed.Status))
                    throw new InvalidOperationException("活动任务不能清空，请先取消任务并等待状态稳定。");
                _tasks.Remove(taskId);
            }

            try
            {
                await PersistAsync(cancellationToken).ConfigureAwait(false);
            }
            catch
            {
                // 终态任务不会再被 worker 修改，因此落盘失败时可以安全放回原记录。
                // 先恢复内存事实再向上抛错，避免界面显示“删除失败”但刷新后记录已经消失。
                lock (_gate) _tasks.TryAdd(removed.Id, removed);
                throw;
            }
            Publish();
        }
        finally
        {
            _userOperationGate.Release();
        }
    }

    public async Task<TransferBatchResult> ClearTerminalAsync(TransferHistoryScope scope, CancellationToken cancellationToken)
    {
        await _userOperationGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        TransferTaskRecord[] removed;
        try
        {
            lock (_gate)
            {
                removed = _tasks.Values.Where(task => MatchesHistoryScope(task.Status, scope)).ToArray();
                foreach (var task in removed) _tasks.Remove(task.Id);
            }

            if (removed.Length == 0) return new TransferBatchResult(0, 0, 0, 0, "没有可清理的记录。");
            try
            {
                // 批量清理只做一次持久化和一次发布，既减少磁盘写入，也避免列表逐行跳动。
                await PersistAsync(cancellationToken).ConfigureAwait(false);
            }
            catch
            {
                lock (_gate)
                {
                    foreach (var task in removed) _tasks.TryAdd(task.Id, task);
                }
                throw;
            }
            Publish();
            return new TransferBatchResult(removed.Length, removed.Length, 0, 0);
        }
        finally
        {
            _userOperationGate.Release();
        }
    }

    public async Task<TransferBatchResult> CancelAllAsync(CancellationToken cancellationToken)
    {
        await _userOperationGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var cancellations = new List<CancellationTokenSource>();
            var requested = 0;
            var succeeded = 0;
            lock (_gate)
            {
                foreach (var (id, task) in _tasks.ToArray())
                {
                    if (!CanCancel(task.Status)) continue;
                    requested++;
                    TransferTaskStateMachine.Ensure(task.Status, TransferTaskStatus.Cancelling);
                    var cancelling = task with
                    {
                        Status = TransferTaskStatus.Cancelling,
                        UpdatedAt = clock.UtcNow,
                        BytesPerSecond = 0
                    };
                    if (_active.TryGetValue(id, out var active))
                    {
                        _tasks[id] = cancelling;
                        cancellations.Add(active);
                    }
                    else
                    {
                        // 排队和等待登录的任务没有执行器 CTS，可以在同一原子操作内直接稳定为 Interrupted。
                        TransferTaskStateMachine.Ensure(TransferTaskStatus.Cancelling, TransferTaskStatus.Interrupted);
                        _tasks[id] = cancelling with
                        {
                            Status = TransferTaskStatus.Interrupted,
                            SafeError = "任务已取消。",
                            UpdatedAt = clock.UtcNow
                        };
                    }
                    succeeded++;
                }
            }

            foreach (var active in cancellations.Distinct()) active.Cancel();
            if (requested == 0) return new TransferBatchResult(0, 0, 0, 0, "当前没有可取消的任务。");
            await PersistAsync(cancellationToken).ConfigureAwait(false);
            Publish();
            return new TransferBatchResult(requested, succeeded, requested - succeeded, 0);
        }
        finally
        {
            _userOperationGate.Release();
        }
    }

    public async Task<TransferBatchResult> RetryAllAsync(CancellationToken cancellationToken)
    {
        await _userOperationGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            TransferTaskRecord[] queued;
            var retryableCount = 0;
            var skipped = 0;
            var account = accountSession.Snapshot.Account;
            lock (_gate)
            {
                var result = new List<TransferTaskRecord>();
                foreach (var (id, task) in _tasks.ToArray())
                {
                    if (!CanRetry(task.Status)) continue;
                    retryableCount++;
                    if (account is null || !string.Equals(account.AccountId, task.AccountId, StringComparison.Ordinal))
                    {
                        skipped++;
                        continue;
                    }

                    TransferTaskStateMachine.Ensure(task.Status, TransferTaskStatus.Queued);
                    var retried = task with
                    {
                        AccountGeneration = account.Generation,
                        Status = TransferTaskStatus.Queued,
                        TransferredBytes = 0,
                        BytesPerSecond = 0,
                        Attempt = task.Attempt + 1,
                        ErrorCategory = null,
                        SafeError = null,
                        UpdatedAt = clock.UtcNow
                    };
                    _tasks[id] = retried;
                    result.Add(retried);
                }
                queued = result.ToArray();
            }

            if (retryableCount == 0) return new TransferBatchResult(0, 0, 0, 0, "当前没有可重试的任务。");
            if (queued.Length == 0)
                return new TransferBatchResult(retryableCount, 0, skipped, 0, account is null
                    ? "请先登录后再重试任务。"
                    : "可重试任务不属于当前账号，请切换账号或重新提交。");

            await PersistAsync(cancellationToken).ConfigureAwait(false);
            Publish();
            foreach (var task in queued) Queue(task);
            return new TransferBatchResult(retryableCount, queued.Length, skipped, 0,
                skipped == 0 ? null : $"已跳过 {skipped} 个不属于当前账号的任务。");
        }
        finally
        {
            _userOperationGate.Release();
        }
    }

    private async Task WorkerAsync(TransferDirection direction, ChannelReader<Guid> reader, CancellationToken runtimeToken)
    {
        try
        {
            await foreach (var taskId in reader.ReadAllAsync(runtimeToken).ConfigureAwait(false))
            {
                TransferTaskRecord task;
                lock (_gate)
                {
                    task = GetTaskLocked(taskId);
                    if (task.Status != TransferTaskStatus.Queued) continue;
                    TransferTaskStateMachine.Ensure(task.Status, TransferTaskStatus.Running);
                    task = task with { Status = TransferTaskStatus.Running, UpdatedAt = clock.UtcNow };
                    _tasks[taskId] = task;
                }
                await PersistAsync(runtimeToken).ConfigureAwait(false);
                Publish();

                using var executionCancellation = CancellationTokenSource.CreateLinkedTokenSource(runtimeToken);
                lock (_gate) _active[taskId] = executionCancellation;
                var lastProjection = DateTimeOffset.MinValue;
                var lastPersistence = DateTimeOffset.MinValue;
                var progress = new Progress<TransferProgress>(value =>
                {
                    var now = clock.UtcNow;
                    lock (_gate)
                    {
                        var current = GetTaskLocked(taskId);
                        if (current.Status != TransferTaskStatus.Running) return;
                        _tasks[taskId] = current with
                        {
                            TransferredBytes = Math.Clamp(value.TransferredBytes, 0, Math.Max(current.TotalBytes, value.TotalBytes)),
                            BytesPerSecond = Math.Max(0, value.BytesPerSecond),
                            UpdatedAt = now
                        };
                    }
                    // 高频字节回调只更新内存事实；UI 最多 10Hz、磁盘最多 1Hz。
                    // 状态转换仍在主执行路径中 await 落盘，因此周期性快照失败不会掩盖关键状态。
                    if (now - lastProjection >= TimeSpan.FromMilliseconds(100)) { lastProjection = now; Publish(); }
                    if (now - lastPersistence >= TimeSpan.FromSeconds(1))
                    {
                        lastPersistence = now;
                        _ = TryPersistProgressAsync();
                    }
                });

                try
                {
                    var executor = _executors.TryGetValue(direction, out var found)
                        ? found
                        : throw new InvalidOperationException($"缺少 {direction} 执行器。");
                    var result = await executor.ExecuteAsync(task, progress, executionCancellation.Token).ConfigureAwait(false);
                    SetTerminal(taskId, TransferTaskStatus.Completed, null, null, result.ActualTarget);
                }
                catch (OperationCanceledException) when (executionCancellation.IsCancellationRequested)
                {
                    bool accountTransitionAlreadyApplied;
                    lock (_gate)
                    {
                        var current = GetTaskLocked(taskId);
                        accountTransitionAlreadyApplied = current.Status is TransferTaskStatus.WaitingForAuthentication or TransferTaskStatus.Interrupted;
                    }
                    if (!accountTransitionAlreadyApplied)
                        SetTerminal(taskId, TransferTaskStatus.Interrupted, null, "任务已取消或插件正在关闭。");
                }
                catch (Exception exception)
                {
                    var error = ExceptionErrorClassifier.Classify(exception);
                    SetTerminal(taskId, TransferTaskStatus.Failed, error.Category, error.SafeMessage);
                }
                finally
                {
                    lock (_gate) _active.Remove(taskId);
                }
                await PersistAsync(CancellationToken.None).ConfigureAwait(false);
                Publish();
            }
        }
        catch (OperationCanceledException) when (runtimeToken.IsCancellationRequested) { }
    }

    private void SetTerminal(Guid taskId, TransferTaskStatus status, BaiduErrorCategory? category, string? message, string? actualTarget = null)
    {
        lock (_gate)
        {
            var task = GetTaskLocked(taskId);
            var current = task.Status == TransferTaskStatus.Cancelling ? TransferTaskStatus.Cancelling : TransferTaskStatus.Running;
            TransferTaskStateMachine.Ensure(current, status);
            _tasks[taskId] = task with
            {
                Status = status,
                Target = status == TransferTaskStatus.Completed && !string.IsNullOrWhiteSpace(actualTarget)
                    ? actualTarget
                    : task.Target,
                TransferredBytes = status == TransferTaskStatus.Completed ? task.TotalBytes : task.TransferredBytes,
                BytesPerSecond = 0,
                ErrorCategory = category,
                SafeError = message,
                UpdatedAt = clock.UtcNow
            };
            TrimHistoryLocked();
        }
    }

    private void Queue(TransferTaskRecord task)
    {
        var writer = task.Direction == TransferDirection.Upload ? _uploads.Writer : _downloads.Writer;
        if (!writer.TryWrite(task.Id)) throw new InvalidOperationException("传输队列已经关闭。");
    }

    private TransferTaskRecord GetTaskLocked(Guid id) => _tasks.TryGetValue(id, out var task)
        ? task
        : throw new KeyNotFoundException("未找到传输任务。");

    private TransferTaskRecord[] OrderedSnapshot() => _tasks.Values.OrderByDescending(task => task.CreatedAt).ToArray();

    private static bool IsTerminal(TransferTaskStatus status) =>
        status is TransferTaskStatus.Completed or TransferTaskStatus.Failed or TransferTaskStatus.Interrupted;

    private static bool CanCancel(TransferTaskStatus status) =>
        status is TransferTaskStatus.Queued or TransferTaskStatus.Running or TransferTaskStatus.WaitingForAuthentication;

    private static bool CanRetry(TransferTaskStatus status) =>
        status is TransferTaskStatus.Failed or TransferTaskStatus.Interrupted;

    private static bool MatchesHistoryScope(TransferTaskStatus status, TransferHistoryScope scope) => scope switch
    {
        TransferHistoryScope.Completed => status == TransferTaskStatus.Completed,
        TransferHistoryScope.Problems => status is TransferTaskStatus.Failed or TransferTaskStatus.Interrupted,
        _ => throw new ArgumentOutOfRangeException(nameof(scope), scope, null)
    };

    private void TrimHistoryLocked()
    {
        var terminal = _tasks.Values
            .Where(task => task.Status is TransferTaskStatus.Completed or TransferTaskStatus.Failed or TransferTaskStatus.Interrupted)
            .OrderByDescending(task => task.UpdatedAt)
            .Skip(200)
            .Select(task => task.Id)
            .ToArray();
        foreach (var id in terminal) _tasks.Remove(id);
    }

    private async Task PersistAsync(CancellationToken cancellationToken)
    {
        await _persistGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try { await store.SaveAsync(Snapshot, cancellationToken).ConfigureAwait(false); }
        finally { _persistGate.Release(); }
    }

    private async Task TryPersistProgressAsync()
    {
        try { await PersistAsync(CancellationToken.None).ConfigureAwait(false); }
        catch (Exception)
        {
            // 周期快照是可丢失的进度采样；下一次状态转换会同步落盘并把错误反馈给 Lifecycle/worker。
        }
    }

    private void OnAccountChanged(object? sender, AccountSessionSnapshot snapshot)
    {
        CancellationTokenSource[] cancellations;
        var changed = false;
        lock (_gate)
        {
            var activeToCancel = new List<CancellationTokenSource>();
            foreach (var (id, task) in _tasks.ToArray())
            {
                if (task.Status is not (TransferTaskStatus.Queued or TransferTaskStatus.Running or TransferTaskStatus.WaitingForAuthentication))
                    continue;

                if (snapshot.Account is null)
                {
                    if (task.Status != TransferTaskStatus.WaitingForAuthentication)
                    {
                        TransferTaskStateMachine.Ensure(task.Status, TransferTaskStatus.WaitingForAuthentication);
                        _tasks[id] = task with
                        {
                            Status = TransferTaskStatus.WaitingForAuthentication,
                            BytesPerSecond = 0,
                            SafeError = "账号已退出，登录同一账号后可显式重试。",
                            UpdatedAt = clock.UtcNow
                        };
                        changed = true;
                    }
                    if (_active.TryGetValue(id, out var active)) activeToCancel.Add(active);
                    continue;
                }

                var sameAccount = string.Equals(snapshot.Account.AccountId, task.AccountId, StringComparison.Ordinal);
                if (sameAccount && task.Status == TransferTaskStatus.WaitingForAuthentication) continue;
                if (sameAccount && task.AccountGeneration == snapshot.Account.Generation) continue;

                if (sameAccount)
                {
                    TransferTaskStateMachine.Ensure(task.Status, TransferTaskStatus.WaitingForAuthentication);
                    _tasks[id] = task with
                    {
                        Status = TransferTaskStatus.WaitingForAuthentication,
                        BytesPerSecond = 0,
                        SafeError = "账号会话已更新，请显式重试任务。",
                        UpdatedAt = clock.UtcNow
                    };
                }
                else
                {
                    var current = task.Status;
                    if (current == TransferTaskStatus.Queued)
                    {
                        TransferTaskStateMachine.Ensure(current, TransferTaskStatus.WaitingForAuthentication);
                        current = TransferTaskStatus.WaitingForAuthentication;
                    }
                    TransferTaskStateMachine.Ensure(current, TransferTaskStatus.Interrupted);
                    _tasks[id] = task with
                    {
                        Status = TransferTaskStatus.Interrupted,
                        BytesPerSecond = 0,
                        SafeError = "已登录其他账号，旧任务必须重新提交。",
                        UpdatedAt = clock.UtcNow
                    };
                }
                changed = true;
                if (_active.TryGetValue(id, out var running)) activeToCancel.Add(running);
            }
            cancellations = activeToCancel.Distinct().ToArray();
        }
        foreach (var cancellation in cancellations) cancellation.Cancel();
        if (!changed) return;
        Publish();
        _ = TryPersistAccountTransitionAsync();
    }

    private async Task TryPersistAccountTransitionAsync()
    {
        try { await PersistAsync(CancellationToken.None).ConfigureAwait(false); }
        catch (Exception)
        {
            // 账号事件本身不能 await；内存状态先失败关闭，下一次状态转换或 Shutdown 会再次同步落盘。
        }
    }

    private void Publish() => Changed?.Invoke(this, Snapshot);
}
