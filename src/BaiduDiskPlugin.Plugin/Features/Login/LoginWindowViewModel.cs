using BaiduDiskPlugin.Application.Authentication;
using BaiduDiskPlugin.Application.Common;
using BaiduDiskPlugin.Domain.Accounts;
using BaiduDiskPlugin.Domain.RemoteFiles;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BaiduDiskPlugin.Features.Login;

public sealed partial class LoginWindowViewModel : ObservableObject, IDisposable
{
    private readonly IDeviceAuthorizationService _authorizationService;
    private readonly IBaiduAccountSession _accountSession;
    private readonly IExternalBrowserService _browserService;
    private CancellationTokenSource? _loginCancellation;

    /// <summary>
    /// 百度授权、账号信息与容量全部加载成功后触发。
    /// 窗口通过该事件结束模态会话，ViewModel 不直接依赖 Avalonia Window，避免把窗口生命周期泄漏到应用逻辑。
    /// </summary>
    public event EventHandler? AuthorizationSucceeded;

    public LoginWindowViewModel(
        IDeviceAuthorizationService authorizationService,
        IBaiduAccountSession accountSession,
        IExternalBrowserService browserService)
    {
        _authorizationService = authorizationService;
        _accountSession = accountSession;
        _browserService = browserService;
        StartLoginCommand = new AsyncRelayCommand(StartLoginAsync, () => !IsBusy);
        OpenBrowserCommand = new AsyncRelayCommand(OpenBrowserAsync, () => VerificationUri is not null);
        OpenDeveloperPortalCommand = new AsyncRelayCommand(OpenDeveloperPortalAsync);
        CancelCommand = new RelayCommand(Cancel);
    }

    [ObservableProperty] private string _appKey = string.Empty;
    [ObservableProperty] private string _secretKey = string.Empty;
    [ObservableProperty] private string _remoteRoot = "/apps/";
    [ObservableProperty] private bool _rememberApplication = true;
    [ObservableProperty] private bool _sessionOnly;
    [ObservableProperty] private bool _isBusy;
    [ObservableProperty] private bool _isAuthorized;
    [ObservableProperty] private string _userCode = string.Empty;
    [ObservableProperty] private Uri? _verificationUri;
    [ObservableProperty] private Uri? _qrCodeUri;
    [ObservableProperty] private string _statusMessage = "请先填写百度开放平台应用配置。";
    [ObservableProperty] private string _remainingText = string.Empty;

    public IAsyncRelayCommand StartLoginCommand { get; }
    public IAsyncRelayCommand OpenBrowserCommand { get; }
    public IAsyncRelayCommand OpenDeveloperPortalCommand { get; }
    public IRelayCommand CancelCommand { get; }
    public bool HasDeviceCode => !string.IsNullOrWhiteSpace(UserCode);
    public Uri DeveloperPortalUri { get; } = new("https://yun.baidu.com/union/home");

    partial void OnIsBusyChanged(bool value) => StartLoginCommand.NotifyCanExecuteChanged();

    partial void OnVerificationUriChanged(Uri? value) => OpenBrowserCommand.NotifyCanExecuteChanged();

    partial void OnUserCodeChanged(string value) => OnPropertyChanged(nameof(HasDeviceCode));

    private async Task StartLoginAsync()
    {
        if (IsBusy) return;
        if (string.IsNullOrWhiteSpace(AppKey) || string.IsNullOrWhiteSpace(SecretKey))
        {
            StatusMessage = "AppKey 和 SecretKey 不能为空。";
            return;
        }

        RemotePath root;
        try
        {
            root = new RemotePath(RemoteRoot);
        }
        catch (ArgumentException exception)
        {
            StatusMessage = exception.Message;
            return;
        }

        _loginCancellation?.Dispose();
        _loginCancellation = new CancellationTokenSource();
        IsBusy = true;
        IsAuthorized = false;
        try
        {
            var device = await _authorizationService.BeginAsync(AppKey.Trim(), _loginCancellation.Token);
            UserCode = device.UserCode;
            VerificationUri = device.VerificationUri;
            QrCodeUri = device.QrCodeUri;
            StatusMessage = "请在百度授权页面输入用户码并确认。";
            var progress = new Progress<DeviceAuthorizationProgress>(value =>
            {
                StatusMessage = value.Message;
                RemainingText = value.Remaining > TimeSpan.Zero
                    ? $"剩余 {Math.Ceiling(value.Remaining.TotalMinutes)} 分钟"
                    : string.Empty;
            });
            var settings = new BaiduApplicationSettings(AppKey.Trim(), root.Value, RememberApplication);
            await _authorizationService.PollAsync(
                settings,
                SecretKey,
                SessionOnly ? CredentialPersistenceMode.SessionOnly : CredentialPersistenceMode.ProtectedLocal,
                device,
                progress,
                _loginCancellation.Token);
            IsAuthorized = _accountSession.Snapshot.State == AccountSessionState.Authenticated;
            if (IsAuthorized) AuthorizationSucceeded?.Invoke(this, EventArgs.Empty);
        }
        catch (OperationCanceledException)
        {
            StatusMessage = "登录已取消。";
        }
        catch (Exception exception) when (exception is BaiduApiException or InvalidOperationException)
        {
            StatusMessage = exception.Message;
        }
        finally
        {
            IsBusy = false;
            // PasswordBox 并不存在于当前 SDK；清空绑定字符串可缩短 SecretKey 在 UI 对象中的存活时间。
            SecretKey = string.Empty;
        }
    }

    private Task OpenBrowserAsync() => VerificationUri is null
        ? Task.CompletedTask
        : _browserService.OpenAsync(VerificationUri, CancellationToken.None);

    private Task OpenDeveloperPortalAsync() =>
        _browserService.OpenAsync(DeveloperPortalUri, CancellationToken.None);

    private void Cancel() => _loginCancellation?.Cancel();

    public void Dispose()
    {
        _loginCancellation?.Cancel();
        _loginCancellation?.Dispose();
        _loginCancellation = null;
    }
}
