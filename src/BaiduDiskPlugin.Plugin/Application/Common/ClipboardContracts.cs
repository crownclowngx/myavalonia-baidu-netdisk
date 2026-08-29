namespace BaiduDiskPlugin.Application.Common;

/// <summary>
/// 插件业务界面使用的最小剪贴板端口。Document 与 Tool 只表达“复制这段文本”的意图，
/// 不接触 Host 主窗口、Avalonia Clipboard 或 UI SDK 的平台对象。
/// </summary>
public interface IClipboardService
{
    /// <summary>尝试复制非空文本；当前环境没有剪贴板时返回 <see langword="false"/>。</summary>
    Task<bool> TryCopyAsync(string text, CancellationToken cancellationToken);
}
