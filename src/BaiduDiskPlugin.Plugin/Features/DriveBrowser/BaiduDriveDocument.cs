using System.Collections.ObjectModel;
using BaiduDiskPlugin.Application.Authentication;
using BaiduDiskPlugin.Application.Common;
using BaiduDiskPlugin.Application.Ports;
using BaiduDiskPlugin.Domain.Accounts;
using BaiduDiskPlugin.Domain.RemoteFiles;
using BaiduDiskPlugin.Features.Login;
using BaiduDiskPlugin.Application.Transfers;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MyAvaloniaManagement.PluginSdk;

namespace BaiduDiskPlugin.Features.DriveBrowser;

public enum DriveBrowserState
{
    Idle,
    AuthenticationRequired,
    Loading,
    Ready,
    Empty,
    Faulted
}

public sealed record BreadcrumbItem(string DisplayName, RemotePath Path);

public sealed partial class RemoteItemRowViewModel(RemoteItem model) : ObservableObject
{
    public RemoteItem Model { get; } = model;
    public string Name => Model.Name;
    public string TypeText => Model.IsDirectory ? "文件夹" : "文件";
    public string SizeText => Model.IsDirectory ? "—" : ByteSize.Format(Model.Size);
    public string ModifiedText => Model.ModifiedAt.LocalDateTime.ToString("yyyy-MM-dd HH:mm", System.Globalization.CultureInfo.CurrentCulture);
}

internal static class ByteSize
{
    public static string Format(long bytes)
    {
        string[] units = ["B", "KB", "MB", "GB", "TB"];
        var value = Math.Max(0, bytes);
        var index = 0;
        var display = (double)value;
        while (display >= 1024 && index < units.Length - 1) { display /= 1024; index++; }
        return index == 0 ? $"{value} {units[index]}" : $"{display:0.##} {units[index]}";
    }
}

/// <summary>一个网盘浏览标签页的全部局部状态。</summary>
public sealed partial class BaiduDriveDocument : ObservableObject, IPluginDocument, IDisposable
{
    private readonly IBaiduAccountSession _accountSession;
    private readonly IBaiduRemoteFileApi _remoteFileApi;
    private readonly ILoginDialogService _loginDialog;
    private readonly IUiDispatcher _dispatcher;
    private readonly IDocumentLifetime _lifetime;
    private readonly ILocalFilePicker _filePicker;
    private readonly IUploadSubmissionService _uploadSubmission;
    private readonly IRemoteDirectoryChangePublisher _directoryChanges;
    private readonly ILocalSaveFilePicker _saveFilePicker;
    private readonly IDownloadSubmissionService _downloadSubmission;
    private readonly ObservableCollection<RemoteItemRowViewModel> _items = [];
    private CancellationTokenSource? _loadCancellation;
    private long _loadGeneration;
    private bool _disposed;
    private DocumentPresentationState _presentation = new("百度网盘");

    public BaiduDriveDocument(
        IBaiduAccountSession accountSession,
        IBaiduRemoteFileApi remoteFileApi,
        ILoginDialogService loginDialog,
        IUiDispatcher dispatcher,
        IDocumentLifetime lifetime,
        ILocalFilePicker filePicker,
        IUploadSubmissionService uploadSubmission,
        IRemoteDirectoryChangePublisher directoryChanges,
        ILocalSaveFilePicker saveFilePicker,
        IDownloadSubmissionService downloadSubmission)
    {
        _accountSession = accountSession;
        _remoteFileApi = remoteFileApi;
        _loginDialog = loginDialog;
        _dispatcher = dispatcher;
        _lifetime = lifetime;
        _filePicker = filePicker;
        _uploadSubmission = uploadSubmission;
        _directoryChanges = directoryChanges;
        _saveFilePicker = saveFilePicker;
        _downloadSubmission = downloadSubmission;
        Items = new ReadOnlyObservableCollection<RemoteItemRowViewModel>(_items);
        RefreshCommand = new AsyncRelayCommand(RefreshAsync, CanLoad);
        LoginCommand = new AsyncRelayCommand(LoginAsync, () => !IsAuthenticated);
        LogoutCommand = new AsyncRelayCommand(LogoutAsync, () => IsAuthenticated);
        GoUpCommand = new AsyncRelayCommand(GoUpAsync, () => CurrentPath.Parent is not null && IsAuthenticated);
        OpenSelectedCommand = new AsyncRelayCommand(OpenSelectedAsync, () => SelectedItem?.Model.IsDirectory == true && !IsLoading);
        NextPageCommand = new AsyncRelayCommand(NextPageAsync, () => HasNextPage && !IsLoading);
        PreviousPageCommand = new AsyncRelayCommand(PreviousPageAsync, () => Start > 0 && !IsLoading);
        NavigateBreadcrumbCommand = new AsyncRelayCommand<RemotePath>(NavigateBreadcrumbAsync, path => path is not null && IsAuthenticated && !IsLoading);
        CycleSortCommand = new RelayCommand(CycleSort);
        ToggleSortDirectionCommand = new RelayCommand(ToggleSortDirection);
        UploadCommand = new AsyncRelayCommand(UploadAsync, () => CanUpload);
        DownloadCommand = new AsyncRelayCommand(DownloadAsync, () => CanDownload);
        _accountSession.Changed += OnAccountChanged;
        _directoryChanges.Changed += OnRemoteDirectoryChanged;
        ApplyAccountSnapshot(_accountSession.Snapshot);
    }

    public DocumentPresentationState Presentation => _presentation;
    public event EventHandler? PresentationChanged;
    public ReadOnlyObservableCollection<RemoteItemRowViewModel> Items { get; }

    [ObservableProperty] private AccountSnapshot? _account;
    [ObservableProperty] private RemotePath _currentPath = RemotePath.Root;
    [ObservableProperty] private IReadOnlyList<BreadcrumbItem> _breadcrumbs = [new("根目录", RemotePath.Root)];
    [ObservableProperty] private RemoteItemRowViewModel? _selectedItem;
    [ObservableProperty] private DriveBrowserState _state = DriveBrowserState.Idle;
    [ObservableProperty] private string _statusMessage = "正在等待插件初始化。";
    [ObservableProperty] private int _start;
    [ObservableProperty] private int _limit = 100;
    [ObservableProperty] private RemoteSortField _sortField = RemoteSortField.Name;
    [ObservableProperty] private bool _sortDescending;
    [ObservableProperty] private bool _hasNextPage;

    public bool IsAuthenticated => Account is not null;
    public bool IsLoading => State == DriveBrowserState.Loading;
    public bool IsEmpty => State == DriveBrowserState.Empty;
    public bool IsFaulted => State == DriveBrowserState.Faulted;
    public bool IsAuthenticationRequired => State == DriveBrowserState.AuthenticationRequired;
    public bool CanUpload => IsAuthenticated && !IsLoading;
    public bool CanDownload => IsAuthenticated && !IsLoading && SelectedItem?.Model.IsDirectory == false;
    public string AccountDisplayName => Account?.DisplayName ?? "未登录";
    public string QuotaText => Account is null ? "登录后显示容量" : $"{ByteSize.Format(Account.UsedBytes)} / {ByteSize.Format(Account.TotalBytes)}";
    public double QuotaPercent => Account is null || Account.TotalBytes <= 0 ? 0 : Math.Clamp(Account.UsedBytes * 100d / Account.TotalBytes, 0, 100);
    public string SortText => SortField switch { RemoteSortField.Name => "名称", RemoteSortField.Time => "时间", _ => "大小" };
    public string SortDirectionText => SortDescending ? "降序" : "升序";

    public IAsyncRelayCommand RefreshCommand { get; }
    public IAsyncRelayCommand LoginCommand { get; }
    public IAsyncRelayCommand LogoutCommand { get; }
    public IAsyncRelayCommand GoUpCommand { get; }
    public IAsyncRelayCommand OpenSelectedCommand { get; }
    public IAsyncRelayCommand NextPageCommand { get; }
    public IAsyncRelayCommand PreviousPageCommand { get; }
    public IAsyncRelayCommand<RemotePath> NavigateBreadcrumbCommand { get; }
    public IRelayCommand CycleSortCommand { get; }
    public IRelayCommand ToggleSortDirectionCommand { get; }
    public IAsyncRelayCommand UploadCommand { get; }
    public IAsyncRelayCommand DownloadCommand { get; }

    public async ValueTask InitializeAsync(DocumentActivation activation, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(activation);
        cancellationToken.ThrowIfCancellationRequested();
        if (!string.IsNullOrWhiteSpace(activation.Title))
        {
            _presentation = new DocumentPresentationState(activation.Title);
            PresentationChanged?.Invoke(this, EventArgs.Empty);
        }

        if (IsAuthenticated) await LoadAsync(CurrentPath, 0, cancellationToken).ConfigureAwait(false);
        else _dispatcher.Post(() => SetState(DriveBrowserState.AuthenticationRequired, "请先登录百度网盘。"));
    }

    public Task NavigateAsync(RemotePath path, CancellationToken cancellationToken = default) => LoadAsync(path, 0, cancellationToken);

    partial void OnSelectedItemChanged(RemoteItemRowViewModel? value)
    {
        OpenSelectedCommand.NotifyCanExecuteChanged();
        OnPropertyChanged(nameof(CanDownload));
        DownloadCommand.NotifyCanExecuteChanged();
    }

    partial void OnStateChanged(DriveBrowserState value)
    {
        OnPropertyChanged(nameof(IsLoading));
        OnPropertyChanged(nameof(IsEmpty));
        OnPropertyChanged(nameof(IsFaulted));
        OnPropertyChanged(nameof(IsAuthenticationRequired));
        NotifyCommands();
        OnPropertyChanged(nameof(CanUpload));
    }

    private bool CanLoad() => IsAuthenticated && !IsLoading;
    private Task RefreshAsync() => LoadAsync(CurrentPath, Start, CancellationToken.None);
    private Task GoUpAsync() => CurrentPath.Parent is { } parent ? LoadAsync(parent, 0, CancellationToken.None) : Task.CompletedTask;
    private Task OpenSelectedAsync() => SelectedItem?.Model is { IsDirectory: true } item ? LoadAsync(item.Path, 0, CancellationToken.None) : Task.CompletedTask;
    private Task NextPageAsync() => LoadAsync(CurrentPath, Start + Limit, CancellationToken.None);
    private Task PreviousPageAsync() => LoadAsync(CurrentPath, Math.Max(0, Start - Limit), CancellationToken.None);
    private Task NavigateBreadcrumbAsync(RemotePath? path) => path is null ? Task.CompletedTask : LoadAsync(path, 0, CancellationToken.None);

    private void CycleSort()
    {
        SortField = SortField switch { RemoteSortField.Name => RemoteSortField.Time, RemoteSortField.Time => RemoteSortField.Size, _ => RemoteSortField.Name };
        OnPropertyChanged(nameof(SortText));
    }

    private void ToggleSortDirection()
    {
        SortDescending = !SortDescending;
        OnPropertyChanged(nameof(SortDirectionText));
    }

    private async Task LoginAsync()
    {
        // 登录窗口只负责完成认证。账号从未登录变为已登录后的目录刷新统一由 OnAccountChanged 驱动，
        // 避免“会话已经认证，但账号投影仍在 UI Dispatcher 排队”时用旧 IsAuthenticated 提前返回。
        await _loginDialog.ShowAsync(_lifetime.ClosingToken);
    }

    private async Task LogoutAsync()
    {
        await _accountSession.SignOutAsync(_lifetime.ClosingToken).ConfigureAwait(false);
        CancelCurrentLoad();
    }

    private async Task UploadAsync()
    {
        try
        {
            var localPath = await _filePicker.PickSingleFileAsync(_lifetime.ClosingToken).ConfigureAwait(false);
            if (localPath is null || _lifetime.IsClosing) return;
            await _uploadSubmission.SubmitAsync(localPath, CurrentPath, _lifetime.ClosingToken).ConfigureAwait(false);
            _dispatcher.Post(() => StatusMessage = "已提交上传任务，可在传输中心查看进度。");
        }
        catch (OperationCanceledException) when (_lifetime.IsClosing) { }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException)
        {
            _dispatcher.Post(() => SetState(DriveBrowserState.Faulted, exception.Message));
        }
    }

    private async Task DownloadAsync()
    {
        var remoteFile = SelectedItem?.Model;
        if (remoteFile is null || remoteFile.IsDirectory) return;
        try
        {
            var localPath = await _saveFilePicker.PickSavePathAsync(remoteFile.Name, _lifetime.ClosingToken).ConfigureAwait(false);
            if (localPath is null || _lifetime.IsClosing) return;
            await _downloadSubmission.SubmitAsync(remoteFile, localPath, _lifetime.ClosingToken).ConfigureAwait(false);
            _dispatcher.Post(() => StatusMessage = "已提交下载任务，可在传输中心查看进度。");
        }
        catch (OperationCanceledException) when (_lifetime.IsClosing) { }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException)
        {
            _dispatcher.Post(() => SetState(DriveBrowserState.Faulted, exception.Message));
        }
    }

    private async Task LoadAsync(RemotePath path, int start, CancellationToken callerCancellation)
    {
        if (!IsAuthenticated || _disposed || _lifetime.IsClosing) return;
        CancelCurrentLoad();
        var generation = Interlocked.Increment(ref _loadGeneration);
        _loadCancellation = CancellationTokenSource.CreateLinkedTokenSource(callerCancellation, _lifetime.ClosingToken);
        var token = _loadCancellation.Token;
        // 网络请求可以在任意线程执行，但 ObservableProperty、ObservableCollection 与命令通知都属于 UI 状态。
        // 先投递 Loading，再由完成/失败分支投递最终状态；同一 Dispatcher 队列可保持它们的先后顺序。
        _dispatcher.Post(() => SetState(DriveBrowserState.Loading, $"正在加载 {path.Value}"));
        try
        {
            var page = await _accountSession.ExecuteAsync(
                (accessToken, operationToken) => _remoteFileApi.ListAsync(
                    accessToken, path, start, Limit, SortField, SortDescending, operationToken),
                replayAllowed: true,
                token).ConfigureAwait(false);

            if (generation != Volatile.Read(ref _loadGeneration) || token.IsCancellationRequested || _lifetime.IsClosing) return;
            _dispatcher.Post(() => ApplyPage(path, page));
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception exception) when (exception is BaiduApiException or InvalidOperationException)
        {
            if (generation != Volatile.Read(ref _loadGeneration) || _lifetime.IsClosing) return;
            _dispatcher.Post(() => SetState(DriveBrowserState.Faulted, exception.Message));
        }
    }

    private void ApplyPage(RemotePath path, RemotePage page)
    {
        if (_disposed || _lifetime.IsClosing) return;
        CurrentPath = path;
        Start = page.Start;
        HasNextPage = page.HasMore;
        SelectedItem = null;
        _items.Clear();
        foreach (var item in page.Items) _items.Add(new RemoteItemRowViewModel(item));
        Breadcrumbs = CreateBreadcrumbs(path);
        SetState(_items.Count == 0 ? DriveBrowserState.Empty : DriveBrowserState.Ready, _items.Count == 0 ? "当前目录为空。" : $"已加载 {_items.Count} 项。" );
        NotifyCommands();
    }

    private static IReadOnlyList<BreadcrumbItem> CreateBreadcrumbs(RemotePath path)
    {
        var result = new List<BreadcrumbItem> { new("根目录", RemotePath.Root) };
        var current = RemotePath.Root;
        foreach (var segment in path.Value.Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            current = current.Combine(segment);
            result.Add(new BreadcrumbItem(segment, current));
        }
        return result;
    }

    private void OnAccountChanged(object? sender, AccountSessionSnapshot snapshot) =>
        _dispatcher.Post(() => ApplyAccountSnapshotAndRefresh(snapshot));

    private void OnRemoteDirectoryChanged(object? sender, RemoteDirectoryChanged change)
    {
        // 只让路径完全匹配的 Document 刷新；其他标签页保留自己的分页、选择和请求代际。
        if (_disposed || change.Directory != CurrentPath) return;
        _dispatcher.Post(() =>
        {
            if (!_disposed && change.Directory == CurrentPath && CanLoad()) RefreshCommand.Execute(null);
        });
    }

    private void ApplyAccountSnapshot(AccountSessionSnapshot snapshot)
    {
        Account = snapshot.Account;
        OnPropertyChanged(nameof(IsAuthenticated));
        OnPropertyChanged(nameof(AccountDisplayName));
        OnPropertyChanged(nameof(QuotaText));
        OnPropertyChanged(nameof(QuotaPercent));
        LoginCommand.NotifyCanExecuteChanged();
        LogoutCommand.NotifyCanExecuteChanged();
        if (snapshot.Account is null)
        {
            _items.Clear();
            SelectedItem = null;
            SetState(DriveBrowserState.AuthenticationRequired, snapshot.SafeMessage ?? "请先登录百度网盘。");
        }
    }

    private void ApplyAccountSnapshotAndRefresh(AccountSessionSnapshot snapshot)
    {
        var wasAuthenticated = IsAuthenticated;
        ApplyAccountSnapshot(snapshot);

        // Changed 可能来自登录轮询、启动恢复或未来的账号切换。只在“未登录 → 已登录”的边沿刷新一次，
        // 后续同账号状态通知不会重复请求；退出仍由 ApplyAccountSnapshot 清空列表并显示登录入口。
        if (!wasAuthenticated && IsAuthenticated && !_lifetime.IsClosing && CanLoad())
        {
            RefreshCommand.Execute(null);
        }
    }

    private void SetState(DriveBrowserState state, string message) { State = state; StatusMessage = message; }

    private void NotifyCommands()
    {
        RefreshCommand.NotifyCanExecuteChanged();
        GoUpCommand.NotifyCanExecuteChanged();
        OpenSelectedCommand.NotifyCanExecuteChanged();
        NextPageCommand.NotifyCanExecuteChanged();
        PreviousPageCommand.NotifyCanExecuteChanged();
        NavigateBreadcrumbCommand.NotifyCanExecuteChanged();
        UploadCommand.NotifyCanExecuteChanged();
        DownloadCommand.NotifyCanExecuteChanged();
    }

    private void CancelCurrentLoad()
    {
        Interlocked.Increment(ref _loadGeneration);
        _loadCancellation?.Cancel();
        _loadCancellation?.Dispose();
        _loadCancellation = null;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _accountSession.Changed -= OnAccountChanged;
        _directoryChanges.Changed -= OnRemoteDirectoryChanged;
        CancelCurrentLoad();
    }
}
