namespace BaiduDiskPlugin.Plugin;

public enum BaiduDiskReadinessState
{
    NotStarted,
    Initializing,
    Ready,
    Stopping,
    Stopped,
    Faulted
}

public sealed record BaiduDiskReadinessSnapshot(BaiduDiskReadinessState State, string Message)
{
    public bool IsReady => State == BaiduDiskReadinessState.Ready;
}

public interface IBaiduDiskPluginReadiness
{
    BaiduDiskReadinessSnapshot Snapshot { get; }
    event EventHandler<BaiduDiskReadinessSnapshot>? Changed;
}

internal sealed class BaiduDiskPluginReadiness : IBaiduDiskPluginReadiness
{
    private readonly object _gate = new();
    private BaiduDiskReadinessSnapshot _snapshot = new(BaiduDiskReadinessState.NotStarted, "插件尚未初始化。");

    public BaiduDiskReadinessSnapshot Snapshot { get { lock (_gate) return _snapshot; } }
    public event EventHandler<BaiduDiskReadinessSnapshot>? Changed;

    public void Set(BaiduDiskReadinessState state, string message)
    {
        var snapshot = new BaiduDiskReadinessSnapshot(state, message);
        lock (_gate) _snapshot = snapshot;
        Changed?.Invoke(this, snapshot);
    }
}
