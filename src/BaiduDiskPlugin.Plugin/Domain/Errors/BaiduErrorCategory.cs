namespace BaiduDiskPlugin.Domain.Errors;

/// <summary>
/// 对用户恢复动作有意义的稳定错误分类。它不包含 HTTP 状态、百度 errno 或异常对象，
/// 因而可以安全地被领域任务持久化，也不会让领域模型反向依赖 Application/Infrastructure。
/// </summary>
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
