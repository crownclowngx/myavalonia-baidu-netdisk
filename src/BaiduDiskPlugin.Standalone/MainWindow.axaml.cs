using Avalonia.Controls;
using BaiduDiskPlugin.Plugin;

namespace BaiduDiskPlugin.Standalone;

public sealed partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
    }

    public MainWindow(IServiceProvider services) : this()
    {
        DataContext = services.GetService(typeof(IBaiduDiskPluginReadiness));
    }
}
