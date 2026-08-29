using MyAvaloniaManagement.PluginSdk.UI;

namespace BaiduDiskPlugin.Plugin;

public sealed class BaiduDiskPluginModule : IPluginModule
{
    public void Configure(IPluginRegistration registration)
    {
        ArgumentNullException.ThrowIfNull(registration);

        registration.Services.AddBaiduDiskPluginServices();
        registration.UseLifecycle<BaiduDiskPluginLifecycle>();
    }
}
