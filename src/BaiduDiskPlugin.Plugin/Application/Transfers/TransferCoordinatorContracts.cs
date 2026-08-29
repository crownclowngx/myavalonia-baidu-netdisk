using BaiduDiskPlugin.Domain.Transfers;

namespace BaiduDiskPlugin.Application.Transfers;

public sealed record TransferProgress(long TransferredBytes, long TotalBytes, double BytesPerSecond);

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
    Task ExecuteAsync(TransferTaskRecord task, IProgress<TransferProgress> progress, CancellationToken cancellationToken);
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
