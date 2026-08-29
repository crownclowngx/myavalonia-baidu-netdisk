using Avalonia.Platform.Storage;
using MyAvaloniaManagement.PluginSdk.UI;

namespace BaiduDiskPlugin.Standalone;

/// <summary>Standalone 默认不触碰个人文件；开发者必须显式替换后才会返回选择结果。</summary>
internal sealed class StandaloneWindowInteraction : IPluginWindowInteraction
{
    public Task<IReadOnlyList<string>> PickOpenFilesAsync(FilePickerOpenOptions options, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult<IReadOnlyList<string>>([]);
    }

    public Task<string?> PickSaveFileAsync(FilePickerSaveOptions options, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult<string?>(null);
    }

    public Task<bool> TrySetClipboardTextAsync(string text, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(false);
    }
}
