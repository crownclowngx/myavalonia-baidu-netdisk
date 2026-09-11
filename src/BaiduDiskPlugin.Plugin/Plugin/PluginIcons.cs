using MyAvaloniaManagement.PluginSdk.UI;

namespace BaiduDiskPlugin.Plugin;

/// <summary>本插件专属矢量。保持纯不可变数据，不保存 Host 服务、控件或主题画刷。</summary>
internal static class PluginIcons
{
    /// <summary>云端文件。公共八图标无法准确表达该语义，使用原创 20×20 填充路径。</summary>
    internal static VectorIconDefinition Cloud { get; } = new(
        "M5,16a4,4 0 0 1 -1,-8a6,6 0 0 1 11,-1a4.5,4.5 0 0 1 0,9Z M5,14h10a2.5,2.5 0 0 0 0,-5h-2a4,4 0 0 0 -8,1H4a2,2 0 0 0 1,4Z", 20, 20);

    /// <summary>上传与下载双向传输。公共八图标无法准确表达该语义，使用原创 20×20 填充路径。</summary>
    internal static VectorIconDefinition Transfer { get; } = new(
        "M5,2L1,6h3v8h2V6h3Z M15,18l4,-4h-3V6h-2v8h-3Z", 20, 20);

}
