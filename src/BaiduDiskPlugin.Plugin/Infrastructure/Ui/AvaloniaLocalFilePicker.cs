using Avalonia.Platform.Storage;
using BaiduDiskPlugin.Application.Transfers;
using MyAvaloniaManagement.PluginSdk.UI;

namespace BaiduDiskPlugin.Infrastructure.Ui;

/// <summary>把 SDK 的窗口交互适配为不含 Avalonia 类型的应用端口。</summary>
internal sealed class AvaloniaLocalFilePicker(IPluginWindowInteraction interaction) : ILocalFilePicker
{
    public async Task<string?> PickSingleFileAsync(CancellationToken cancellationToken)
    {
        var paths = await interaction.PickOpenFilesAsync(
            new FilePickerOpenOptions { Title = "选择要上传的文件", AllowMultiple = false },
            cancellationToken).ConfigureAwait(false);
        return paths.Count == 0 ? null : paths[0];
    }
}
