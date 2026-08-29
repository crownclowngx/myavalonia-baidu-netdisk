using Microsoft.Extensions.DependencyInjection;

namespace BaiduDiskPlugin.Plugin;

public static class BaiduDiskPluginServices
{
    /// <summary>登记插件自己的业务服务；Standalone 可以复用同一个组合入口。</summary>
    public static IServiceCollection AddBaiduDiskPluginServices(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        return services;
    }
}
