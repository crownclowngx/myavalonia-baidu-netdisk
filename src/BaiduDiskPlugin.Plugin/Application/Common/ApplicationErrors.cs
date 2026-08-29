namespace BaiduDiskPlugin.Application.Common;

public enum BaiduErrorCategory
{
    Authentication,
    Permission,
    NotFound,
    Conflict,
    Quota,
    RateLimited,
    TransientNetwork,
    Validation,
    Integrity,
    LocalIo,
    Unknown
}

/// <summary>离开基础设施边界后唯一允许传播的百度 API 异常。</summary>
public sealed class BaiduApiException : Exception
{
    public BaiduApiException(BaiduErrorCategory category, string safeMessage, int? remoteCode = null, Exception? inner = null)
        : base(safeMessage, inner)
    {
        Category = category;
        RemoteCode = remoteCode;
    }

    public BaiduErrorCategory Category { get; }

    public int? RemoteCode { get; }
}

public interface IClock
{
    DateTimeOffset UtcNow { get; }
}

public interface IDelay
{
    Task WaitAsync(TimeSpan delay, CancellationToken cancellationToken);
}

public interface IRandomSource
{
    double NextDouble();
}

internal sealed class SystemClock : IClock
{
    public DateTimeOffset UtcNow => DateTimeOffset.UtcNow;
}

internal sealed class SystemDelay : IDelay
{
    public Task WaitAsync(TimeSpan delay, CancellationToken cancellationToken) => Task.Delay(delay, cancellationToken);
}

internal sealed class SystemRandomSource : IRandomSource
{
    public double NextDouble() => Random.Shared.NextDouble();
}
