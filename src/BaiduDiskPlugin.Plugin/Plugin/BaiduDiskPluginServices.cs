using BaiduDiskPlugin.Application.Common;
using BaiduDiskPlugin.Application.Ports;
using BaiduDiskPlugin.Infrastructure.Http;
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
        return services;
    }
}
