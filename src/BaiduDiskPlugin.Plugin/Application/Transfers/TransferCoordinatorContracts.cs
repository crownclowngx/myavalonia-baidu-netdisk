using BaiduDiskPlugin.Domain.Transfers;

namespace BaiduDiskPlugin.Application.Transfers;

public sealed record TransferProgress(long TransferredBytes, long TotalBytes, double BytesPerSecond);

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
}

public interface ITransferSubmissionService
{
    Task SubmitAsync(TransferTaskRecord task, CancellationToken cancellationToken);
}

internal sealed class TransferSubmissionService(IBaiduTransferCoordinator coordinator) : ITransferSubmissionService
{
    public Task SubmitAsync(TransferTaskRecord task, CancellationToken cancellationToken) => coordinator.SubmitAsync(task, cancellationToken);
}

internal sealed class UnavailableTransferExecutor(TransferDirection direction) : ITransferTaskExecutor
{
    public TransferDirection Direction { get; } = direction;
    public Task ExecuteAsync(TransferTaskRecord task, IProgress<TransferProgress> progress, CancellationToken cancellationToken) =>
        throw new InvalidOperationException($"{Direction} 执行器尚未启用。");
}
