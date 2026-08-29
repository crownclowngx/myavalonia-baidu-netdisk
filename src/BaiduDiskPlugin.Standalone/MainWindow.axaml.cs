using Avalonia.Controls;
using BaiduDiskPlugin.Features.DriveBrowser;
using Microsoft.Extensions.DependencyInjection;
using MyAvaloniaManagement.PluginSdk;

namespace BaiduDiskPlugin.Standalone;

public sealed partial class MainWindow : Window
{
    private IServiceScope? _scope;

    public MainWindow()
    {
        InitializeComponent();
    }

    public MainWindow(IServiceProvider services) : this()
    {
        _scope = services.CreateScope();
        var document = _scope.ServiceProvider.GetRequiredService<BaiduDriveDocument>();
        var view = _scope.ServiceProvider.GetRequiredService<BaiduDriveView>();
        document.InitializeAsync(new NewDocumentActivation("百度网盘 Standalone"), CancellationToken.None).AsTask().GetAwaiter().GetResult();
        view.DataContext = document;
        PreviewContent.Content = view;
        Closed += (_, _) =>
        {
            document.Dispose();
            _scope?.Dispose();
            _scope = null;
        };
    }
}
