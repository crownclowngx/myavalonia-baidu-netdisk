using BaiduDiskPlugin.Application.Common;
using MyAvaloniaManagement.PluginSdk.UI;

namespace BaiduDiskPlugin.Infrastructure.Ui;

/// <summary>
/// 把插件自己的窄剪贴板端口适配到 Host 提供的受控窗口交互端口。
/// 该适配器不缓存 Window 或 Clipboard，避免插件生命周期长于窗口生命周期时持有失效对象。
/// </summary>
internal sealed class AvaloniaClipboardService(IPluginWindowInteraction interaction) : IClipboardService
{
    public Task<bool> TryCopyAsync(string text, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(text);
        return interaction.TrySetClipboardTextAsync(text, cancellationToken);
    }
}
