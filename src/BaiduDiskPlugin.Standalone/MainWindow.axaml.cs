using Avalonia.Controls;
using BaiduDiskPlugin.Features.DriveBrowser;
using BaiduDiskPlugin.Features.TransferCenter;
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
        var tool = services.GetRequiredService<TransferCenterToolViewModel>();
        var toolView = services.GetRequiredService<TransferCenterToolView>();
        document.InitializeAsync(new NewDocumentActivation("百度网盘 Standalone"), CancellationToken.None).AsTask().GetAwaiter().GetResult();
        view.DataContext = document;
        toolView.DataContext = tool;
        DocumentPreview.Content = view;
        ToolPreview.Content = toolView;
        Closed += (_, _) =>
        {
            document.Dispose();
            _scope?.Dispose();
            _scope = null;
        };
    }
}
