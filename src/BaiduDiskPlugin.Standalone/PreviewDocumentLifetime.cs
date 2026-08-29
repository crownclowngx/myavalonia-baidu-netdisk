using MyAvaloniaManagement.PluginSdk;

namespace BaiduDiskPlugin.Standalone;

internal sealed class PreviewDocumentLifetime : IDocumentLifetime, IDisposable
{
    private readonly CancellationTokenSource _closing = new();
    public CancellationToken ClosingToken => _closing.Token;
    public bool IsClosing => _closing.IsCancellationRequested;
    public void Dispose()
    {
        _closing.Cancel();
        _closing.Dispose();
    }
}
