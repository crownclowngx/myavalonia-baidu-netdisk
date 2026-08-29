using Avalonia.Threading;
using BaiduDiskPlugin.Application.Common;

namespace BaiduDiskPlugin.Infrastructure.Ui;

internal sealed class AvaloniaUiDispatcher : IUiDispatcher
{
    public bool CheckAccess() => Dispatcher.UIThread.CheckAccess();

    public void Post(Action action)
    {
        ArgumentNullException.ThrowIfNull(action);
        if (CheckAccess()) action();
        else Dispatcher.UIThread.Post(action);
    }
}
