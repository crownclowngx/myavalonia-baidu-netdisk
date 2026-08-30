using BaiduDiskPlugin.Application.Common;
using BaiduDiskPlugin.Application.Authentication;
using BaiduDiskPlugin.Application.Ports;
using BaiduDiskPlugin.Application.Transfers;
using BaiduDiskPlugin.Application.RemoteFiles;
using BaiduDiskPlugin.Features.Login;
using BaiduDiskPlugin.Domain.Transfers;
using BaiduDiskPlugin.Infrastructure.Http;
using BaiduDiskPlugin.Infrastructure.Persistence;
using BaiduDiskPlugin.Infrastructure.Ui;
using BaiduDiskPlugin.Infrastructure.Transfers;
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
        services.AddSingleton<IErrorPresentationService, ErrorPresentationService>();
        services.AddSingleton<IDelay, SystemDelay>();
        services.AddSingleton<IRandomSource, SystemRandomSource>();
        services.AddSingleton(BaiduHttpEndpoints.Production);
        services.AddSingleton<IFlurlClientCache, FlurlClientCache>();
        services.AddSingleton<BaiduFlurlClients>();
        services.AddSingleton<IBaiduOAuthApi, BaiduOAuthApi>();
        services.AddSingleton<IBaiduAccountApi, BaiduAccountApi>();
        services.AddSingleton<IBaiduRemoteFileApi, BaiduRemoteFileApi>();
        services.AddSingleton<IBaiduFileManagementApi, BaiduFileManagementApi>();
        services.AddSingleton<IBaiduFileMetadataApi, BaiduFileMetadataApi>();
        services.AddSingleton<IBaiduFileSearchApi, BaiduFileSearchApi>();
        services.AddSingleton<IBaiduSemanticSearchApi, BaiduSemanticSearchApi>();
        services.AddSingleton<IBaiduUploadApi, BaiduUploadApi>();
        services.AddSingleton<IBaiduDownloadApi, BaiduDownloadApi>();
        services.AddSingleton<IBaiduDiskDataPaths, BaiduDiskDataPaths>();
        services.AddSingleton<IBaiduApplicationSettingsStore, JsonApplicationSettingsStore>();
        services.AddSingleton<ICredentialProtector, CurrentUserDpapiCredentialProtector>();
        services.AddSingleton<IBaiduCredentialStore, BaiduCredentialStore>();
        services.AddSingleton<IBaiduAccountSession, BaiduAccountSession>();
        services.AddSingleton<IRemotePathScope, AccountRemotePathScope>();
        services.AddSingleton<IRemoteFileCommandService, RemoteFileCommandService>();
        services.AddSingleton<IRemoteMetadataQueryService, RemoteMetadataQueryService>();
        services.AddSingleton<IRemoteSearchService, RemoteSearchService>();
        services.AddSingleton<ISemanticSearchService, SemanticSearchService>();
        services.AddSingleton<IDeviceAuthorizationService, DeviceAuthorizationService>();
        services.AddSingleton<IExternalBrowserService, SystemExternalBrowserService>();
        services.AddSingleton<LoginWindowViewModelFactory>();
        services.AddSingleton<ILoginDialogService, AvaloniaLoginDialogService>();
        services.AddSingleton<ITransferTaskStore, JsonTransferTaskStore>();
        services.AddSingleton<IRemoteDirectoryChangePublisher, RemoteDirectoryChangePublisher>();
        services.AddSingleton<ITransferTaskExecutor, BaiduUploadExecutor>();
        services.AddSingleton<ITransferTaskExecutor, BaiduDownloadExecutor>();
        services.AddSingleton<BaiduTransferCoordinator>();
        services.AddSingleton<IBaiduTransferCoordinator>(provider => provider.GetRequiredService<BaiduTransferCoordinator>());
        services.AddSingleton<ITransferRuntimeLifecycle>(provider => provider.GetRequiredService<BaiduTransferCoordinator>());
        services.AddSingleton<ITransferSubmissionService, TransferSubmissionService>();
        services.AddSingleton<IUploadPlanFactory, UploadPlanFactory>();
        services.AddSingleton<IUploadSubmissionService, UploadSubmissionService>();
        services.AddSingleton<IDownloadSubmissionService, DownloadSubmissionService>();
        services.AddTransient<ILocalFilePicker, AvaloniaLocalFilePicker>();
        services.AddTransient<ILocalSaveFilePicker, AvaloniaSaveFilePicker>();
        services.AddSingleton<IClipboardService, AvaloniaClipboardService>();
        services.AddSingleton<ILocalDirectoryLauncher, SystemLocalDirectoryLauncher>();
        services.AddSingleton<IUiDispatcher, AvaloniaUiDispatcher>();
        services.AddSingleton<BaiduDiskPluginReadiness>();
        services.AddSingleton<IBaiduDiskPluginReadiness>(provider => provider.GetRequiredService<BaiduDiskPluginReadiness>());
        return services;
    }
}
