using System.Diagnostics;
using Avalonia.Platform.Storage;
using BaiduDiskPlugin.Application.Transfers;
using MyAvaloniaManagement.PluginSdk.UI;

namespace BaiduDiskPlugin.Infrastructure.Ui;

internal sealed class AvaloniaSaveFilePicker(IPluginWindowInteraction interaction) : ILocalSaveFilePicker
{
    public Task<string?> PickSavePathAsync(string suggestedFileName, CancellationToken cancellationToken) =>
        interaction.PickSaveFileAsync(
            new FilePickerSaveOptions { Title = "保存百度网盘文件", SuggestedFileName = suggestedFileName, ShowOverwritePrompt = false },
            cancellationToken);
}

internal sealed class SystemLocalDirectoryLauncher : ILocalDirectoryLauncher
{
    public Task OpenContainingDirectoryAsync(string filePath, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        cancellationToken.ThrowIfCancellationRequested();
        var directory = Path.GetDirectoryName(Path.GetFullPath(filePath))
            ?? throw new ArgumentException("保存路径没有有效目录。", nameof(filePath));
        Process.Start(new ProcessStartInfo(directory) { UseShellExecute = true });
        return Task.CompletedTask;
    }
}
