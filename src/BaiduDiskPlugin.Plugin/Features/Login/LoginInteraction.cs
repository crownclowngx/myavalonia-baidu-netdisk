using System.Diagnostics;
using Avalonia.Controls.ApplicationLifetimes;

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
        await window.ShowDialog(owner);
        return viewModel.IsAuthorized;
    }
}
