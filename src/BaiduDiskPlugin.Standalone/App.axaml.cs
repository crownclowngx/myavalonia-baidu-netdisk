using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using BaiduDiskPlugin.Plugin;
using Microsoft.Extensions.DependencyInjection;
using MyAvaloniaManagement.PluginSdk;
using MyAvaloniaManagement.PluginSdk.UI;

namespace BaiduDiskPlugin.Standalone;

public sealed partial class App : Avalonia.Application
{
    private ServiceProvider? _provider;
    private IPluginLifecycle? _lifecycle;

    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var registration = new PreviewPluginRegistration();
            new BaiduDiskPluginModule().Configure(registration);
            registration.Services.AddSingleton<IPluginWindowInteraction, StandaloneWindowInteraction>();
            registration.Services.AddScoped<IDocumentLifetime, PreviewDocumentLifetime>();
            _provider = registration.Services.BuildServiceProvider(new ServiceProviderOptions
            {
                ValidateOnBuild = true,
                ValidateScopes = true
            });
            _lifecycle = registration.LifecycleType is null
                ? null
                : (IPluginLifecycle)_provider.GetRequiredService(registration.LifecycleType);
            _lifecycle?.InitializeAsync(CancellationToken.None).GetAwaiter().GetResult();
            desktop.MainWindow = new MainWindow(_provider);
            desktop.Exit += OnExit;
        }

        base.OnFrameworkInitializationCompleted();
    }

    private void OnExit(object? sender, ControlledApplicationLifetimeExitEventArgs e)
    {
        _lifecycle?.ShutdownAsync(CancellationToken.None).GetAwaiter().GetResult();
        _provider?.Dispose();
        _lifecycle = null;
        _provider = null;
    }
}
