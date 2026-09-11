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

        // 图形只在模块组合阶段声明；引用由当前注册上下文绑定所有者，业务入口不手写 plugin: 身份。
        var cloudIcon = registration.AddIcon("cloud", PluginIcons.Cloud);
        var transferIcon = registration.AddIcon("transfer", PluginIcons.Transfer);

        registration.Services.AddBaiduDiskPluginServices();
        registration.UseLifecycle<BaiduDiskPluginLifecycle>();
        registration.AddDocument<BaiduDriveDocument, BaiduDriveView>(
            new DocumentDescriptor(
                PluginIds.DriveBrowserDocument,
                "百度网盘",
                "浏览百度网盘应用目录并提交上传或下载任务。",
                "BaiduDiskPlugin", iconPath: cloudIcon));
        registration.AddTool<TransferCenterToolViewModel, TransferCenterToolView>(
            new ToolDescriptor(
                PluginIds.TransferCenterTool,
                "传输中心",
                "查看上传与下载进度，并取消或重试任务。",
                ToolDockSide.Right,
                ToolCloseBehavior.Hide, iconPath: transferIcon));
    }
}
