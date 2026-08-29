using MyAvaloniaManagement.PluginSdk.UI;
using BaiduDiskPlugin.Constants;
using BaiduDiskPlugin.Features.DriveBrowser;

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
    }
}
