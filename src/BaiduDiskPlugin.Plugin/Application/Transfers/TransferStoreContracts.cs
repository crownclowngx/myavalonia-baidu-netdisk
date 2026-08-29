using BaiduDiskPlugin.Domain.Transfers;

namespace BaiduDiskPlugin.Application.Transfers;

public interface ITransferTaskStore
{
    Task<IReadOnlyList<TransferTaskRecord>> LoadAsync(CancellationToken cancellationToken);
    Task SaveAsync(IReadOnlyCollection<TransferTaskRecord> tasks, CancellationToken cancellationToken);
}

/// <summary>Lifecycle 只依赖后台运行时的启停能力，不知道 Coordinator 的队列实现。</summary>
public interface ITransferRuntimeLifecycle
{
    Task StartAsync(CancellationToken cancellationToken);
    Task StopAsync(CancellationToken cancellationToken);
}

internal sealed class NoopTransferRuntimeLifecycle : ITransferRuntimeLifecycle
{
    public Task StartAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
