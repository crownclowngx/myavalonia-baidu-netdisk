using BaiduDiskPlugin.Application.Common;
using BaiduDiskPlugin.Application.Authentication;
using BaiduDiskPlugin.Application.Ports;
using BaiduDiskPlugin.Features.Login;
using BaiduDiskPlugin.Infrastructure.Http;
using BaiduDiskPlugin.Infrastructure.Persistence;
using Flurl.Http.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace BaiduDiskPlugin.Plugin;

public static class BaiduDiskPluginServices
{
    /// <summary>登记插件自己的业务服务；Standalone 可以复用同一个组合入口。</summary>
    public static IServiceCollection AddBaiduDiskPluginServices(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.AddSingleton<IClock, SystemClock>();
        services.AddSingleton<IDelay, SystemDelay>();
        services.AddSingleton<IRandomSource, SystemRandomSource>();
        services.AddSingleton(BaiduHttpEndpoints.Production);
        services.AddSingleton<IFlurlClientCache, FlurlClientCache>();
        services.AddSingleton<BaiduFlurlClients>();
        services.AddSingleton<IBaiduOAuthApi, BaiduOAuthApi>();
        services.AddSingleton<IBaiduAccountApi, BaiduAccountApi>();
        services.AddSingleton<IBaiduRemoteFileApi, BaiduRemoteFileApi>();
        services.AddSingleton<IBaiduUploadApi, BaiduUploadApi>();
        services.AddSingleton<IBaiduDownloadApi, BaiduDownloadApi>();
        services.AddSingleton<IBaiduDiskDataPaths, BaiduDiskDataPaths>();
        services.AddSingleton<IBaiduApplicationSettingsStore, JsonApplicationSettingsStore>();
        services.AddSingleton<ICredentialProtector, CurrentUserDpapiCredentialProtector>();
        services.AddSingleton<IBaiduCredentialStore, BaiduCredentialStore>();
        services.AddSingleton<IBaiduAccountSession, BaiduAccountSession>();
        services.AddSingleton<IDeviceAuthorizationService, DeviceAuthorizationService>();
        services.AddSingleton<IExternalBrowserService, SystemExternalBrowserService>();
        services.AddSingleton<LoginWindowViewModelFactory>();
        services.AddSingleton<ILoginDialogService, AvaloniaLoginDialogService>();
        return services;
    }
}
