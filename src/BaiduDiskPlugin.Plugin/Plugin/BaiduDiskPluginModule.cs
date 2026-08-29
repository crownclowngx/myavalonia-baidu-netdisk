using MyAvaloniaManagement.PluginSdk.UI;
using BaiduDiskPlugin.Constants;
using BaiduDiskPlugin.Features.DriveBrowser;
using BaiduDiskPlugin.Features.TransferCenter;

namespace BaiduDiskPlugin.Plugin;

public sealed class BaiduDiskPluginModule : IPluginModule
{
    public void Configure(IPluginRegistration registration)
    {
        ArgumentNullException.ThrowIfNull(registration);

        registration.Services.AddBaiduDiskPluginServices();
        registration.UseLifecycle<BaiduDiskPluginLifecycle>();
        registration.AddDocument<BaiduDriveDocument, BaiduDriveView>(
            new DocumentDescriptor(
                PluginIds.DriveBrowserDocument,
                "百度网盘",
                "浏览百度网盘应用目录并提交上传或下载任务。",
                "BaiduDiskPlugin"));
        registration.AddTool<TransferCenterToolViewModel, TransferCenterToolView>(
            new ToolDescriptor(
                PluginIds.TransferCenterTool,
                "传输中心",
                "查看上传与下载进度，并取消或重试任务。",
                ToolDockSide.Right,
                ToolCloseBehavior.Hide));
    }
}
