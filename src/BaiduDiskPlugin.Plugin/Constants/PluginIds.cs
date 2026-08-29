using MyAvaloniaManagement.PluginSdk;

namespace BaiduDiskPlugin.Constants;

public static class PluginIds
{
    public static readonly PluginId Plugin = new("myavalonia.plugin.baidu.netdisk");

    /// <summary>网盘浏览 Document 的稳定身份。</summary>
    public static readonly DocumentTypeId DriveBrowserDocument =
        new("myavalonia.plugin.baidu.netdisk.document.drive-browser");

    /// <summary>传输中心 Tool 的稳定身份。</summary>
    public static readonly ToolTypeId TransferCenterTool =
        new("myavalonia.plugin.baidu.netdisk.tool.transfer-center");
}
