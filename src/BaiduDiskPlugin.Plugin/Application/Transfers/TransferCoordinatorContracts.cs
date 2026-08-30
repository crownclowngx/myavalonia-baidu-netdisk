using BaiduDiskPlugin.Domain.Transfers;

namespace BaiduDiskPlugin.Application.Transfers;

public sealed record TransferProgress(long TransferredBytes, long TotalBytes, double BytesPerSecond);

/// <summary>
/// 执行器完成后允许回写的最小事实。Coordinator 仍然独占任务状态和持久化，执行器只报告
/// 服务端实际确认的目标，避免把队列存储职责反向泄漏给 HTTP/传输实现。
/// </summary>
public sealed record TransferExecutionResult(string? ActualTarget = null);

/// <summary>用户可以主动清理的两类终态历史；活动任务不属于任何清理范围。</summary>
public enum TransferHistoryScope
{
    Completed,
    Problems
}

/// <summary>批量操作的安全摘要，不向界面暴露任务集合、异常或内部队列。</summary>
public sealed record TransferBatchResult(
    int Requested,
    int Succeeded,
    int Skipped,
    int Failed,
    string? SafeMessage = null);

public interface ITransferTaskExecutor
{
    TransferDirection Direction { get; }
    Task<TransferExecutionResult> ExecuteAsync(TransferTaskRecord task, IProgress<TransferProgress> progress, CancellationToken cancellationToken);
}

public interface IBaiduTransferCoordinator : ITransferRuntimeLifecycle
{
    IReadOnlyList<TransferTaskRecord> Snapshot { get; }
    event EventHandler<IReadOnlyList<TransferTaskRecord>>? Changed;
    Task SubmitAsync(TransferTaskRecord task, CancellationToken cancellationToken);
    Task CancelAsync(Guid taskId, CancellationToken cancellationToken);
    Task RetryAsync(Guid taskId, CancellationToken cancellationToken);
    Task RemoveTerminalAsync(Guid taskId, CancellationToken cancellationToken);
    Task<TransferBatchResult> ClearTerminalAsync(TransferHistoryScope scope, CancellationToken cancellationToken);
    Task<TransferBatchResult> CancelAllAsync(CancellationToken cancellationToken);
    Task<TransferBatchResult> RetryAllAsync(CancellationToken cancellationToken);
}

public interface ITransferSubmissionService
{
    Task SubmitAsync(TransferTaskRecord task, CancellationToken cancellationToken);
}

internal sealed class TransferSubmissionService(IBaiduTransferCoordinator coordinator) : ITransferSubmissionService
{
    public Task SubmitAsync(TransferTaskRecord task, CancellationToken cancellationToken) => coordinator.SubmitAsync(task, cancellationToken);
}
