using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;

namespace BaiduDiskPlugin.Features.DriveBrowser;

public sealed partial class BaiduDriveView : UserControl
{
    public BaiduDriveView() => InitializeComponent();

    private void OnFileListDoubleTapped(object? sender, TappedEventArgs eventArgs)
    {
        if (DataContext is not BaiduDriveDocument document || !document.ActivateSelectedCommand.CanExecute(null)) return;
        document.ActivateSelectedCommand.Execute(null);
        eventArgs.Handled = true;
    }

    private void OnRootKeyDown(object? sender, KeyEventArgs eventArgs)
    {
        if (DataContext is not BaiduDriveDocument document) return;
        var command = eventArgs switch
        {
            { Key: Key.Enter } => document.ActivateSelectedCommand,
            { Key: Key.Escape } => document.ClearSelectionCommand,
            { Key: Key.F5 } => document.RefreshCommand,
            { Key: Key.Up, KeyModifiers: KeyModifiers.Alt } => document.GoUpCommand,
            { Key: Key.Left, KeyModifiers: KeyModifiers.Alt } => document.GoBackCommand,
            _ => null
        };
        if (command is null || !command.CanExecute(null)) return;
        command.Execute(null);
        eventArgs.Handled = true;
    }
}
