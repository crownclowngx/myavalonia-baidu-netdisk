using Avalonia.Controls;
using BaiduDiskPlugin.Features.Main;
using MyAvaloniaManagement.PluginSdk;

namespace BaiduDiskPlugin.Standalone;

public sealed partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();

        var document = new MainDocument();
        document.InitializeAsync(
            new NewDocumentActivation("BaiduDiskPlugin Standalone"),
            CancellationToken.None).GetAwaiter().GetResult();
        DataContext = document;
    }
}
