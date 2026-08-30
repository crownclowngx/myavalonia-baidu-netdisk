using BaiduDiskPlugin.Domain.Errors;

namespace BaiduDiskPlugin.Application.Common;

public sealed record ErrorPresentation(string Summary, string RecoveryAction);

public interface IErrorPresentationService
{
    ErrorPresentation Present(BaiduErrorCategory? category, string? safeDetail);
}

/// <summary>把稳定错误分类统一转换为短摘要和可执行恢复动作，不读取原始异常或敏感协议字段。</summary>
internal sealed class ErrorPresentationService : IErrorPresentationService
{
    public ErrorPresentation Present(BaiduErrorCategory? category, string? safeDetail)
    {
        var fallback = string.IsNullOrWhiteSpace(safeDetail) ? "操作未完成。" : safeDetail;
        return category switch
        {
            BaiduErrorCategory.Authentication => new(fallback, "请登录任务所属账号后重试。"),
            BaiduErrorCategory.Permission => new(fallback, "请检查开放平台应用是否获得了对应文件能力。"),
            BaiduErrorCategory.NotFound => new(fallback, "请刷新目录并重新选择文件。"),
            BaiduErrorCategory.Conflict => new(fallback, "请更换目标名称或保存路径。"),
            BaiduErrorCategory.Quota => new(fallback, "请清理网盘空间后重试。"),
            BaiduErrorCategory.RateLimited => new(fallback, "请稍后显式重试。"),
            BaiduErrorCategory.TransientNetwork => new(fallback, "请检查网络后显式重试。"),
            BaiduErrorCategory.Validation => new(fallback, "请重新选择有效文件或路径。"),
            BaiduErrorCategory.Integrity => new(fallback, "文件事实已变化，请重新提交。"),
            BaiduErrorCategory.LocalIo => new(fallback, "请检查磁盘空间、路径和文件权限。"),
            _ => new(fallback, "请查看状态后显式重试；若仍失败请重新提交。")
        };
    }
}

internal static class ExceptionErrorClassifier
{
    public static (BaiduErrorCategory Category, string SafeMessage) Classify(Exception exception) => exception switch
    {
        BaiduApiException api => (api.Category, api.Message),
        HttpRequestException => (BaiduErrorCategory.TransientNetwork, "网络连接中断，传输未完成。"),
        IOException => (BaiduErrorCategory.LocalIo, "本地文件或磁盘操作失败。"),
        UnauthorizedAccessException => (BaiduErrorCategory.LocalIo, "没有访问本地路径的权限。"),
        _ => (BaiduErrorCategory.Unknown, "传输执行失败。")
    };
}
