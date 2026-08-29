using System.Diagnostics;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Threading;

namespace BaiduDiskPlugin.Features.Login;

public interface IExternalBrowserService
{
    Task OpenAsync(Uri uri, CancellationToken cancellationToken);
}

public interface ILoginDialogService
{
    Task<bool> ShowAsync(CancellationToken cancellationToken);
}

internal sealed class SystemExternalBrowserService : IExternalBrowserService
{
    public Task OpenAsync(Uri uri, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(uri);
        cancellationToken.ThrowIfCancellationRequested();
        Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true });
        return Task.CompletedTask;
    }
}

internal sealed class LoginWindowViewModelFactory(
    Application.Authentication.IDeviceAuthorizationService authorizationService,
    Application.Authentication.IBaiduAccountSession accountSession,
    IExternalBrowserService browserService)
{
    public LoginWindowViewModel Create() => new(authorizationService, accountSession, browserService);
}

internal sealed class AvaloniaLoginDialogService(LoginWindowViewModelFactory factory) : ILoginDialogService
{
    public async Task<bool> ShowAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var owner = (Avalonia.Application.Current?.ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)?.MainWindow;
        if (owner is null) return false;
        using var viewModel = factory.Create();
        var window = new LoginWindow { DataContext = viewModel };

        // 授权轮询可能在后台线程结束，因此即使当前实现通常会恢复到 UI 上下文，窗口关闭仍显式切回
        // Avalonia Dispatcher。这样窗口生命周期不依赖某个 await 是否捕获了同步上下文。
        void CloseAfterAuthorization(object? sender, EventArgs args)
        {
            void CloseIfVisible()
            {
                if (window.IsVisible) window.Close();
            }

            if (Dispatcher.UIThread.CheckAccess()) CloseIfVisible();
            else Dispatcher.UIThread.Post(CloseIfVisible);
        }

        viewModel.AuthorizationSucceeded += CloseAfterAuthorization;
        try
        {
            await window.ShowDialog(owner);
            return viewModel.IsAuthorized;
        }
        finally
        {
            viewModel.AuthorizationSucceeded -= CloseAfterAuthorization;
        }
    }
}
