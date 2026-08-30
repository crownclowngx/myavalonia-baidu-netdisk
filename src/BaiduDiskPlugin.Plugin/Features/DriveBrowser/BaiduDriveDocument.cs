using System.Collections.ObjectModel;
using BaiduDiskPlugin.Application.Authentication;
using BaiduDiskPlugin.Application.Common;
using BaiduDiskPlugin.Application.Ports;
using BaiduDiskPlugin.Application.RemoteFiles;
using BaiduDiskPlugin.Application.Transfers;
using BaiduDiskPlugin.Domain.Accounts;
using BaiduDiskPlugin.Domain.RemoteFiles;
using BaiduDiskPlugin.Features.Login;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MyAvaloniaManagement.PluginSdk;

namespace BaiduDiskPlugin.Features.DriveBrowser;

public enum DriveBrowserState { Idle, AuthenticationRequired, Loading, Ready, Empty, Faulted }
public enum DriveNoticeKind { Information, Error }
public enum DriveFileOperation { None, CreateDirectory, Rename, Copy, Move, Delete }
public enum DriveContentMode { Directory, Category, KeywordSearch, SessionIndex, SemanticSearch }
public sealed record BreadcrumbItem(string DisplayName, RemotePath Path);
public sealed record RemoteCategoryFilterOption(string DisplayName, RemoteFileCategory? Category);
internal sealed record DriveLocation(RemotePath Path, int Start);
internal enum DriveNavigationMode { Replace, PushHistory, Back }

public sealed partial class RemoteItemRowViewModel(RemoteItem model) : ObservableObject
{
    public RemoteItem Model { get; } = model;
    public string Name => Model.Name;
    public string TypeText => Model.IsDirectory ? "文件夹" : "文件";
    public string SizeText => Model.IsDirectory ? "—" : ByteSize.Format(Model.Size);
    public string ModifiedText => Model.ModifiedAt.LocalDateTime.ToString("yyyy-MM-dd HH:mm", System.Globalization.CultureInfo.CurrentCulture);
    public string AutomationName => $"{TypeText} {Name}，{SizeText}，修改于 {ModifiedText}";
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

/// <summary>
/// 一个网盘浏览标签页的全部局部状态。每个实例独占路径、选择、历史和请求代际；账号与传输仍来自
/// 插件级服务。这样关闭或切换一个 Document 不会改变其他 Document，也不会停止后台传输。
/// </summary>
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
    private readonly IClipboardService _clipboard;
    private readonly IRemotePathScope _pathScope;
    private readonly IRemoteFileCommandService? _fileCommands;
    private readonly IRemoteMetadataQueryService? _metadataQueries;
    private readonly IRemoteSearchService? _searchQueries;
    private readonly ISemanticSearchService? _semanticSearch;
    private readonly Dictionary<long, SemanticSearchHit> _semanticHits = [];
    private readonly ObservableCollection<RemoteItemRowViewModel> _items = [];
    private readonly List<DriveLocation> _backStack = [];
    private CancellationTokenSource? _loadCancellation;
    private CancellationTokenSource? _detailsCancellation;
    private long _loadGeneration;
    private long _detailsGeneration;
    private bool _disposed;
    private RemotePath _remoteRoot = RemotePath.Root;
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
        IDownloadSubmissionService downloadSubmission,
        IClipboardService? clipboard = null,
        IRemotePathScope? pathScope = null,
        IRemoteFileCommandService? fileCommands = null,
        IRemoteMetadataQueryService? metadataQueries = null,
        IRemoteSearchService? searchQueries = null,
        ISemanticSearchService? semanticSearch = null)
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
        _clipboard = clipboard ?? UnavailableClipboardService.Instance;
        _pathScope = pathScope ?? new AccountRemotePathScope(accountSession);
        _fileCommands = fileCommands;
        _metadataQueries = metadataQueries;
        _searchQueries = searchQueries;
        _semanticSearch = semanticSearch;
        Items = new ReadOnlyObservableCollection<RemoteItemRowViewModel>(_items);

        RefreshCommand = new AsyncRelayCommand(RefreshAsync, CanLoad);
        RetryLoadCommand = new AsyncRelayCommand(RefreshAsync, CanLoad);
        LoginCommand = new AsyncRelayCommand(LoginAsync, () => !IsAuthenticated);
        LogoutCommand = new AsyncRelayCommand(LogoutAsync, () => IsAuthenticated);
        GoUpCommand = new AsyncRelayCommand(GoUpAsync, () => CurrentPath != _remoteRoot && CanLoad());
        GoBackCommand = new AsyncRelayCommand(GoBackAsync, () => CanGoBack && CanLoad());
        ActivateSelectedCommand = new AsyncRelayCommand(ActivateSelectedAsync, () => CanActivateSelected);
        OpenSelectedCommand = new AsyncRelayCommand(OpenSelectedFolderAsync, () => SelectedItem?.Model.IsDirectory == true && CanLoad());
        NextPageCommand = new AsyncRelayCommand(NextPageAsync, () => HasNextPage && CanLoad());
        PreviousPageCommand = new AsyncRelayCommand(PreviousPageAsync, () => Start > 0 && CanLoad());
        NavigateBreadcrumbCommand = new AsyncRelayCommand<RemotePath>(NavigateBreadcrumbAsync, path => path is not null && CanLoad());
        SortCommand = new AsyncRelayCommand<RemoteSortField>(SortAsync, _ => CanLoad());
        // 旧命令保留为兼容入口，但同样走真实异步加载；正式 View 不再展示轮换式排序按钮。
        CycleSortCommand = new AsyncRelayCommand(CycleSortAsync, CanLoad);
        ToggleSortDirectionCommand = new AsyncRelayCommand(ToggleSortDirectionAsync, CanLoad);
        UploadCommand = new AsyncRelayCommand(UploadAsync, () => CanUpload);
        DownloadCommand = new AsyncRelayCommand(DownloadAsync, () => CanDownload);
        CopySelectedPathCommand = new AsyncRelayCommand(CopySelectedPathAsync, () => SelectedItem is not null && !IsLoading);
        ClearSelectionCommand = new RelayCommand(() => SelectedItem = null, () => SelectedItem is not null);
        DismissNoticeCommand = new RelayCommand(ClearNotice, () => HasOperationNotice);
        RequestCreateDirectoryCommand = new RelayCommand(() => BeginFileOperation(DriveFileOperation.CreateDirectory), () => CanManageFiles);
        RequestRenameCommand = new RelayCommand(() => BeginFileOperation(DriveFileOperation.Rename), () => CanManageSelected);
        RequestCopyCommand = new RelayCommand(() => BeginFileOperation(DriveFileOperation.Copy), () => CanManageSelected);
        RequestMoveCommand = new RelayCommand(() => BeginFileOperation(DriveFileOperation.Move), () => CanManageSelected);
        RequestDeleteCommand = new RelayCommand(() => BeginFileOperation(DriveFileOperation.Delete), () => CanManageSelected);
        ConfirmFileOperationCommand = new AsyncRelayCommand(ConfirmFileOperationAsync, () => IsFileOperationPending && !IsLoading);
        CancelFileOperationCommand = new RelayCommand(CancelFileOperation, () => IsFileOperationPending);
        ShowCategoryCommand = new AsyncRelayCommand<RemoteFileCategory>(ShowCategoryAsync, _ => CanLoad() && _metadataQueries is not null);
        ShowDirectoryViewCommand = new AsyncRelayCommand(ShowDirectoryViewAsync, () => ActiveCategory is not null && CanLoad());
        SearchCommand = new AsyncRelayCommand(
            () => LoadSearchAsync(1, CancellationToken.None),
            () => CanSearch,
            AsyncRelayCommandOptions.AllowConcurrentExecutions);
        ClearSearchCommand = new AsyncRelayCommand(ShowDirectoryViewAsync,
            () => ContentMode is (DriveContentMode.KeywordSearch or DriveContentMode.SessionIndex or DriveContentMode.SemanticSearch) && CanLoad());
        BuildIndexCommand = new AsyncRelayCommand(BuildIndexAsync, () => CanSearch);
        SearchIndexCommand = new RelayCommand(SearchCurrentIndex, () => CanSearch && _searchQueries?.CurrentIndex is not null);
        OpenContainingDirectoryCommand = new AsyncRelayCommand(OpenContainingDirectoryAsync, () => CanOpenContainingDirectory);
        ProbeSemanticCapabilityCommand = new AsyncRelayCommand(ProbeSemanticCapabilityAsync, () => _semanticSearch is not null && IsAuthenticated && !IsLoading);
        SemanticSearchCommand = new AsyncRelayCommand(SemanticSearchAsync, () => CanRunSemanticSearch);

        _accountSession.Changed += OnAccountChanged;
        _directoryChanges.Changed += OnRemoteDirectoryChanged;
        ApplyAccountSnapshot(_accountSession.Snapshot);
    }

    public DocumentPresentationState Presentation => _presentation;
    public event EventHandler? PresentationChanged;
    public ReadOnlyObservableCollection<RemoteItemRowViewModel> Items { get; }
    public static IReadOnlyList<RemoteCategoryFilterOption> DefaultSearchCategoryOptions { get; } =
    [
        new("全部分类", null), new("视频", RemoteFileCategory.Video), new("音频", RemoteFileCategory.Audio),
        new("图片", RemoteFileCategory.Image), new("文档", RemoteFileCategory.Document),
        new("应用", RemoteFileCategory.Application), new("其他", RemoteFileCategory.Other),
        new("种子", RemoteFileCategory.Torrent)
    ];
    public IReadOnlyList<RemoteCategoryFilterOption> SearchCategoryOptions => DefaultSearchCategoryOptions;

    [ObservableProperty] private AccountSnapshot? _account;
    [ObservableProperty] private RemotePath _currentPath = RemotePath.Root;
    [ObservableProperty] private IReadOnlyList<BreadcrumbItem> _breadcrumbs = [new("根目录", RemotePath.Root)];
    [ObservableProperty] private RemoteItemRowViewModel? _selectedItem;
    [ObservableProperty] private DriveBrowserState _state = DriveBrowserState.Idle;
    [ObservableProperty] private string _statusMessage = "正在等待插件初始化。";
    [ObservableProperty] private string? _operationNotice;
    [ObservableProperty] private DriveNoticeKind _operationNoticeKind;
    [ObservableProperty] private int _start;
    [ObservableProperty] private int _limit = 100;
    [ObservableProperty] private RemoteSortField _sortField = RemoteSortField.Name;
    [ObservableProperty] private bool _sortDescending;
    [ObservableProperty] private bool _hasNextPage;
    [ObservableProperty] private DriveFileOperation _pendingFileOperation;
    [ObservableProperty] private string _fileOperationValue = string.Empty;
    [ObservableProperty] private RemoteFileDetails? _selectedDetails;
    [ObservableProperty] private bool _isDetailsLoading;
    [ObservableProperty] private string? _detailsError;
    [ObservableProperty] private RemoteFileCategory? _activeCategory;
    [ObservableProperty] private string _categoryCountsText = string.Empty;
    [ObservableProperty] private string _categoryExtensionFilter = string.Empty;
    [ObservableProperty] private DriveContentMode _contentMode;
    [ObservableProperty] private string _searchKeyword = string.Empty;
    [ObservableProperty] private bool _searchInApplicationRoot = true;
    [ObservableProperty] private bool _searchRecursively = true;
    [ObservableProperty] private RemoteFileCategory? _searchCategory;
    [ObservableProperty] private RemoteCategoryFilterOption? _selectedSearchCategoryOption;
    [ObservableProperty] private string _indexStatusText = "会话索引尚未建立";
    [ObservableProperty] private SemanticSearchCapability _semanticCapability;
    [ObservableProperty] private string _semanticQuery = string.Empty;
    [ObservableProperty] private string _semanticStatusText = "语义搜索尚未探测";

    public bool IsAuthenticated => Account is not null;
    public bool IsLoading => State == DriveBrowserState.Loading;
    public bool IsEmpty => State == DriveBrowserState.Empty;
    public bool IsFaulted => State == DriveBrowserState.Faulted;
    public bool IsAuthenticationRequired => State == DriveBrowserState.AuthenticationRequired;
    public bool IsBlockingLoading => IsLoading && Items.Count == 0;
    public bool IsRefreshing => IsLoading && Items.Count > 0;
    public bool ShowBlockingFault => IsFaulted && Items.Count == 0;
    public bool HasOperationNotice => !string.IsNullOrWhiteSpace(OperationNotice);
    public bool IsOperationNoticeError => HasOperationNotice && OperationNoticeKind == DriveNoticeKind.Error;
    public bool CanUpload => IsAuthenticated && !IsLoading;
    public bool CanDownload => IsAuthenticated && !IsLoading && SelectedItem?.Model.IsDirectory == false;
    public bool CanActivateSelected => IsAuthenticated && !IsLoading && SelectedItem is not null;
    public bool CanManageFiles => _fileCommands is not null && IsAuthenticated && !IsLoading;
    public bool CanManageSelected => CanManageFiles && SelectedItem is not null;
    public bool IsFileOperationPending => PendingFileOperation != DriveFileOperation.None;
    public bool FileOperationNeedsValue => PendingFileOperation != DriveFileOperation.Delete;
    public bool IsDestructiveFileOperation => PendingFileOperation == DriveFileOperation.Delete;
    public string FileOperationTitle => PendingFileOperation switch
    {
        DriveFileOperation.CreateDirectory => "新建文件夹",
        DriveFileOperation.Rename => "重命名所选项目",
        DriveFileOperation.Copy => "复制到目标目录",
        DriveFileOperation.Move => "移动到目标目录",
        DriveFileOperation.Delete => "确认删除所选项目",
        _ => string.Empty
    };
    public string FileOperationHint => PendingFileOperation switch
    {
        DriveFileOperation.CreateDirectory or DriveFileOperation.Rename => "输入一个名称，不包含路径分隔符。",
        DriveFileOperation.Copy or DriveFileOperation.Move => $"输入 {RemoteRoot.Value} 内的目标目录绝对路径。",
        DriveFileOperation.Delete => $"将删除：{SelectedItem?.Model.Path.Value}。文件夹内内容也会受影响。",
        _ => string.Empty
    };
    public bool HasSelectedDetails => SelectedDetails is not null;
    public bool IsCategoryView => ActiveCategory is not null;
    public bool IsSearchView => ContentMode == DriveContentMode.KeywordSearch;
    public bool IsIndexView => ContentMode == DriveContentMode.SessionIndex;
    public bool IsSemanticSearchView => ContentMode == DriveContentMode.SemanticSearch;
    public bool IsSemanticSearchAvailable => SemanticCapability == SemanticSearchCapability.Available;
    public bool CanSearch => _searchQueries is not null && IsAuthenticated && !string.IsNullOrWhiteSpace(SearchKeyword);
    public bool CanRunSemanticSearch => _semanticSearch is not null && IsAuthenticated && !IsLoading
        && IsSemanticSearchAvailable && !string.IsNullOrWhiteSpace(SemanticQuery);
    public bool CanOpenContainingDirectory => IsAuthenticated && !IsLoading
        && ContentMode is (DriveContentMode.KeywordSearch or DriveContentMode.SessionIndex or DriveContentMode.SemanticSearch)
        && SelectedItem is not null;
    public string ActiveViewText => ContentMode switch
    {
        DriveContentMode.Category when ActiveCategory is { } category => CategoryName(category),
        DriveContentMode.KeywordSearch => "关键词搜索",
        DriveContentMode.SessionIndex => "会话索引",
        DriveContentMode.SemanticSearch => "语义搜索",
        _ => "目录"
    };
    public string EmptyStateTitle => ContentMode switch
    {
        DriveContentMode.KeywordSearch => "没有匹配的关键词结果",
        DriveContentMode.SessionIndex => "会话索引中没有匹配项",
        DriveContentMode.SemanticSearch => "语义搜索没有结果",
        DriveContentMode.Category => "当前分类为空",
        _ => "当前目录为空"
    };
    public string FaultStateTitle => ContentMode is DriveContentMode.KeywordSearch or DriveContentMode.SemanticSearch
        ? "搜索失败"
        : "目录加载失败";
    public string DetailsSummary => SelectedDetails is null ? string.Empty
        : $"创建：{SelectedDetails.CreatedAt.LocalDateTime:yyyy-MM-dd HH:mm} · 修改：{SelectedDetails.ModifiedAt.LocalDateTime:yyyy-MM-dd HH:mm}"
          + (SelectedDetails.Width is { } width && SelectedDetails.Height is { } height ? $" · {width}×{height}" : string.Empty)
          + (SelectedDetails.DurationSeconds is { } duration ? $" · {TimeSpan.FromSeconds(duration):g}" : string.Empty);
    public string? SelectedThumbnailUrl => SelectedDetails?.ThumbnailUri?.AbsoluteUri;
    public bool HasSelectedThumbnail => SelectedDetails?.ThumbnailUri is not null;
    public string SelectedSemanticSummary => SelectedItem is not null && _semanticHits.TryGetValue(SelectedItem.Model.FileSystemId, out var hit)
        ? hit.Abstract ?? hit.Content ?? string.Empty
        : string.Empty;
    public bool HasSelectedSemanticSummary => !string.IsNullOrWhiteSpace(SelectedSemanticSummary);
    public string AccountAvatarText => Account?.AvatarUri is null ? string.Empty : "头像信息可用";
    public string QuotaExpiryText => Account?.HasExpiringQuota == true ? "含限时容量" : string.Empty;
    public bool CanGoBack => _backStack.Count > 0;
    public RemotePath RemoteRoot => _remoteRoot;
    public string AccountDisplayName => Account?.DisplayName ?? "未登录";
    public string QuotaText => Account is null ? "登录后显示容量" : $"{ByteSize.Format(Account.UsedBytes)} / {ByteSize.Format(Account.TotalBytes)}";
    public double QuotaPercent => Account is null || Account.TotalBytes <= 0 ? 0 : Math.Clamp(Account.UsedBytes * 100d / Account.TotalBytes, 0, 100);
    public string SortText => SortField switch { RemoteSortField.Name => "名称", RemoteSortField.Time => "修改时间", _ => "大小" };
    public string SortDirectionText => SortDescending ? "降序" : "升序";
    public string NameSortIndicator => SortField == RemoteSortField.Name ? (SortDescending ? " ↓" : " ↑") : string.Empty;
    public string SizeSortIndicator => SortField == RemoteSortField.Size ? (SortDescending ? " ↓" : " ↑") : string.Empty;
    public string TimeSortIndicator => SortField == RemoteSortField.Time ? (SortDescending ? " ↓" : " ↑") : string.Empty;
    public string PageText => $"第 {Start / Math.Max(1, Limit) + 1} 页 · 本页 {Items.Count} 项";
    public string SelectionText => SelectedItem is null ? "未选择项目" : $"已选择：{SelectedItem.Name}";
    public string PrimaryActionText => SelectedItem?.Model.IsDirectory == true ? "打开文件夹" : "下载";

    public IAsyncRelayCommand RefreshCommand { get; }
    public IAsyncRelayCommand RetryLoadCommand { get; }
    public IAsyncRelayCommand LoginCommand { get; }
    public IAsyncRelayCommand LogoutCommand { get; }
    public IAsyncRelayCommand GoUpCommand { get; }
    public IAsyncRelayCommand GoBackCommand { get; }
    public IAsyncRelayCommand ActivateSelectedCommand { get; }
    public IAsyncRelayCommand OpenSelectedCommand { get; }
    public IAsyncRelayCommand NextPageCommand { get; }
    public IAsyncRelayCommand PreviousPageCommand { get; }
    public IAsyncRelayCommand<RemotePath> NavigateBreadcrumbCommand { get; }
    public IAsyncRelayCommand<RemoteSortField> SortCommand { get; }
    public IAsyncRelayCommand CycleSortCommand { get; }
    public IAsyncRelayCommand ToggleSortDirectionCommand { get; }
    public IAsyncRelayCommand UploadCommand { get; }
    public IAsyncRelayCommand DownloadCommand { get; }
    public IAsyncRelayCommand CopySelectedPathCommand { get; }
    public IRelayCommand ClearSelectionCommand { get; }
    public IRelayCommand DismissNoticeCommand { get; }
    public IRelayCommand RequestCreateDirectoryCommand { get; }
    public IRelayCommand RequestRenameCommand { get; }
    public IRelayCommand RequestCopyCommand { get; }
    public IRelayCommand RequestMoveCommand { get; }
    public IRelayCommand RequestDeleteCommand { get; }
    public IAsyncRelayCommand ConfirmFileOperationCommand { get; }
    public IRelayCommand CancelFileOperationCommand { get; }
    public IAsyncRelayCommand<RemoteFileCategory> ShowCategoryCommand { get; }
    public IAsyncRelayCommand ShowDirectoryViewCommand { get; }
    public IAsyncRelayCommand SearchCommand { get; }
    public IAsyncRelayCommand ClearSearchCommand { get; }
    public IAsyncRelayCommand BuildIndexCommand { get; }
    public IRelayCommand SearchIndexCommand { get; }
    public IAsyncRelayCommand OpenContainingDirectoryCommand { get; }
    public IAsyncRelayCommand ProbeSemanticCapabilityCommand { get; }
    public IAsyncRelayCommand SemanticSearchCommand { get; }

    public async ValueTask InitializeAsync(DocumentActivation activation, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(activation);
        cancellationToken.ThrowIfCancellationRequested();
        if (!string.IsNullOrWhiteSpace(activation.Title))
        {
            _presentation = new DocumentPresentationState(activation.Title);
            PresentationChanged?.Invoke(this, EventArgs.Empty);
        }

        if (IsAuthenticated)
        {
            await LoadAsync(CurrentPath, 0, DriveNavigationMode.Replace, cancellationToken).ConfigureAwait(false);
            await LoadCategoryCountsAsync(cancellationToken).ConfigureAwait(false);
        }
        else _dispatcher.Post(() => SetState(DriveBrowserState.AuthenticationRequired, "请先登录百度网盘。"));
    }

    public Task NavigateAsync(RemotePath path, CancellationToken cancellationToken = default) =>
        LoadAsync(path, 0, DriveNavigationMode.PushHistory, cancellationToken);

    partial void OnSelectedItemChanged(RemoteItemRowViewModel? value)
    {
        OnPropertyChanged(nameof(CanDownload));
        OnPropertyChanged(nameof(CanActivateSelected));
        OnPropertyChanged(nameof(SelectionText));
        OnPropertyChanged(nameof(PrimaryActionText));
        ActivateSelectedCommand.NotifyCanExecuteChanged();
        OpenSelectedCommand.NotifyCanExecuteChanged();
        DownloadCommand.NotifyCanExecuteChanged();
        CopySelectedPathCommand.NotifyCanExecuteChanged();
        ClearSelectionCommand.NotifyCanExecuteChanged();
        NotifyFileOperationCommands();
        OnPropertyChanged(nameof(CanOpenContainingDirectory));
        OnPropertyChanged(nameof(SelectedSemanticSummary));
        OnPropertyChanged(nameof(HasSelectedSemanticSummary));
        OpenContainingDirectoryCommand.NotifyCanExecuteChanged();
        StartDetailsLoad(value?.Model);
    }

    partial void OnStateChanged(DriveBrowserState value)
    {
        OnPropertyChanged(nameof(IsLoading));
        OnPropertyChanged(nameof(IsEmpty));
        OnPropertyChanged(nameof(IsFaulted));
        OnPropertyChanged(nameof(IsAuthenticationRequired));
        OnPropertyChanged(nameof(IsBlockingLoading));
        OnPropertyChanged(nameof(IsRefreshing));
        OnPropertyChanged(nameof(ShowBlockingFault));
        OnPropertyChanged(nameof(CanUpload));
        OnPropertyChanged(nameof(CanDownload));
        OnPropertyChanged(nameof(CanActivateSelected));
        NotifyCommands();
    }

    partial void OnOperationNoticeChanged(string? value)
    {
        OnPropertyChanged(nameof(HasOperationNotice));
        OnPropertyChanged(nameof(IsOperationNoticeError));
        DismissNoticeCommand.NotifyCanExecuteChanged();
    }

    partial void OnOperationNoticeKindChanged(DriveNoticeKind value) => OnPropertyChanged(nameof(IsOperationNoticeError));

    partial void OnPendingFileOperationChanged(DriveFileOperation value)
    {
        OnPropertyChanged(nameof(IsFileOperationPending));
        OnPropertyChanged(nameof(FileOperationNeedsValue));
        OnPropertyChanged(nameof(IsDestructiveFileOperation));
        OnPropertyChanged(nameof(FileOperationTitle));
        OnPropertyChanged(nameof(FileOperationHint));
        NotifyFileOperationCommands();
    }

    partial void OnFileOperationValueChanged(string value) => ConfirmFileOperationCommand.NotifyCanExecuteChanged();

    partial void OnSelectedDetailsChanged(RemoteFileDetails? value)
    {
        OnPropertyChanged(nameof(HasSelectedDetails));
        OnPropertyChanged(nameof(DetailsSummary));
        OnPropertyChanged(nameof(SelectedThumbnailUrl));
        OnPropertyChanged(nameof(HasSelectedThumbnail));
    }

    partial void OnActiveCategoryChanged(RemoteFileCategory? value)
    {
        OnPropertyChanged(nameof(IsCategoryView));
        OnPropertyChanged(nameof(ActiveViewText));
        OnPropertyChanged(nameof(EmptyStateTitle));
        OnPropertyChanged(nameof(FaultStateTitle));
        ShowDirectoryViewCommand.NotifyCanExecuteChanged();
    }

    partial void OnContentModeChanged(DriveContentMode value)
    {
        OnPropertyChanged(nameof(IsSearchView));
        OnPropertyChanged(nameof(IsIndexView));
        OnPropertyChanged(nameof(IsSemanticSearchView));
        OnPropertyChanged(nameof(ActiveViewText));
        OnPropertyChanged(nameof(CanOpenContainingDirectory));
        ClearSearchCommand.NotifyCanExecuteChanged();
        OpenContainingDirectoryCommand.NotifyCanExecuteChanged();
    }

    partial void OnSearchKeywordChanged(string value)
    {
        OnPropertyChanged(nameof(CanSearch));
        SearchCommand.NotifyCanExecuteChanged();
        BuildIndexCommand.NotifyCanExecuteChanged();
        SearchIndexCommand.NotifyCanExecuteChanged();
    }

    partial void OnSelectedSearchCategoryOptionChanged(RemoteCategoryFilterOption? value) => SearchCategory = value?.Category;

    partial void OnSemanticCapabilityChanged(SemanticSearchCapability value)
    {
        OnPropertyChanged(nameof(IsSemanticSearchAvailable));
        OnPropertyChanged(nameof(CanRunSemanticSearch));
        SemanticSearchCommand.NotifyCanExecuteChanged();
    }

    partial void OnSemanticQueryChanged(string value)
    {
        OnPropertyChanged(nameof(CanRunSemanticSearch));
        SemanticSearchCommand.NotifyCanExecuteChanged();
    }

    private bool CanLoad() => IsAuthenticated && !IsLoading;
    private Task RefreshAsync() => ContentMode switch
    {
        DriveContentMode.Category when ActiveCategory is { } category => LoadCategoryAsync(category, Start, CancellationToken.None),
        DriveContentMode.KeywordSearch => LoadSearchAsync(Start / Math.Max(1, Limit) + 1, CancellationToken.None),
        DriveContentMode.SessionIndex => RefreshIndexAsync(),
        DriveContentMode.SemanticSearch => SemanticSearchAsync(),
        _ => LoadAsync(CurrentPath, Start, DriveNavigationMode.Replace, CancellationToken.None)
    };
    private Task RefreshIndexAsync() { SearchCurrentIndex(); return Task.CompletedTask; }
    private Task GoUpAsync() => CurrentPath != _remoteRoot && CurrentPath.Parent is { } parent
        ? LoadAsync(parent, 0, DriveNavigationMode.PushHistory, CancellationToken.None)
        : Task.CompletedTask;
    private Task OpenSelectedFolderAsync() => SelectedItem?.Model is { IsDirectory: true } item ? LoadAsync(item.Path, 0, DriveNavigationMode.PushHistory, CancellationToken.None) : Task.CompletedTask;
    private Task NextPageAsync() => ContentMode switch
    {
        DriveContentMode.Category when ActiveCategory is { } category => LoadCategoryAsync(category, Start + Limit, CancellationToken.None),
        DriveContentMode.KeywordSearch => LoadSearchAsync(Start / Math.Max(1, Limit) + 2, CancellationToken.None),
        _ => LoadAsync(CurrentPath, Start + Limit, DriveNavigationMode.Replace, CancellationToken.None)
    };
    private Task PreviousPageAsync() => ContentMode switch
    {
        DriveContentMode.Category when ActiveCategory is { } category => LoadCategoryAsync(category, Math.Max(0, Start - Limit), CancellationToken.None),
        DriveContentMode.KeywordSearch => LoadSearchAsync(Math.Max(1, Start / Math.Max(1, Limit)), CancellationToken.None),
        _ => LoadAsync(CurrentPath, Math.Max(0, Start - Limit), DriveNavigationMode.Replace, CancellationToken.None)
    };
    private Task NavigateBreadcrumbAsync(RemotePath? path) => path is null ? Task.CompletedTask : LoadAsync(path, 0, DriveNavigationMode.PushHistory, CancellationToken.None);

    private Task GoBackAsync()
    {
        if (_backStack.Count == 0) return Task.CompletedTask;
        var target = _backStack[^1];
        return LoadAsync(target.Path, target.Start, DriveNavigationMode.Back, CancellationToken.None);
    }

    private async Task ActivateSelectedAsync()
    {
        if (SelectedItem?.Model.IsDirectory == true) await OpenSelectedFolderAsync().ConfigureAwait(false);
        else await DownloadAsync().ConfigureAwait(false);
    }

    private async Task SortAsync(RemoteSortField field)
    {
        if (field == SortField) SortDescending = !SortDescending;
        else { SortField = field; SortDescending = field != RemoteSortField.Name; }
        NotifySortProjection();
        await LoadAsync(CurrentPath, 0, DriveNavigationMode.Replace, CancellationToken.None).ConfigureAwait(false);
    }

    private Task CycleSortAsync()
    {
        var next = SortField switch { RemoteSortField.Name => RemoteSortField.Time, RemoteSortField.Time => RemoteSortField.Size, _ => RemoteSortField.Name };
        SortField = next;
        SortDescending = next != RemoteSortField.Name;
        NotifySortProjection();
        return LoadAsync(CurrentPath, 0, DriveNavigationMode.Replace, CancellationToken.None);
    }

    private Task ToggleSortDirectionAsync()
    {
        SortDescending = !SortDescending;
        NotifySortProjection();
        return LoadAsync(CurrentPath, 0, DriveNavigationMode.Replace, CancellationToken.None);
    }

    private void NotifySortProjection()
    {
        OnPropertyChanged(nameof(SortText));
        OnPropertyChanged(nameof(SortDirectionText));
        OnPropertyChanged(nameof(NameSortIndicator));
        OnPropertyChanged(nameof(SizeSortIndicator));
        OnPropertyChanged(nameof(TimeSortIndicator));
    }

    private Task LoginAsync() => _loginDialog.ShowAsync(_lifetime.ClosingToken);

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
            _dispatcher.Post(() => SetNotice("已加入上传队列，可在传输中心查看进度。", DriveNoticeKind.Information));
        }
        catch (OperationCanceledException) when (_lifetime.IsClosing) { }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException)
        {
            _dispatcher.Post(() => SetNotice(exception.Message, DriveNoticeKind.Error));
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
            _dispatcher.Post(() => SetNotice("已加入下载队列，可在传输中心查看进度。", DriveNoticeKind.Information));
        }
        catch (OperationCanceledException) when (_lifetime.IsClosing) { }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException)
        {
            _dispatcher.Post(() => SetNotice(exception.Message, DriveNoticeKind.Error));
        }
    }

    private async Task CopySelectedPathAsync()
    {
        var path = SelectedItem?.Model.Path.Value;
        if (string.IsNullOrWhiteSpace(path)) return;
        try
        {
            var copied = await _clipboard.TryCopyAsync(path, _lifetime.ClosingToken).ConfigureAwait(false);
            _dispatcher.Post(() => SetNotice(copied ? "网盘路径已复制。" : "当前环境无法使用剪贴板。", copied ? DriveNoticeKind.Information : DriveNoticeKind.Error));
        }
        catch (OperationCanceledException) when (_lifetime.IsClosing) { }
        catch (Exception exception) when (exception is InvalidOperationException or ArgumentException)
        {
            _dispatcher.Post(() => SetNotice(exception.Message, DriveNoticeKind.Error));
        }
    }

    private void BeginFileOperation(DriveFileOperation operation)
    {
        PendingFileOperation = operation;
        FileOperationValue = operation == DriveFileOperation.Rename ? SelectedItem?.Name ?? string.Empty : string.Empty;
    }

    private void CancelFileOperation()
    {
        PendingFileOperation = DriveFileOperation.None;
        FileOperationValue = string.Empty;
    }

    private async Task ConfirmFileOperationAsync()
    {
        if (_fileCommands is null) return;
        try
        {
            var selected = SelectedItem?.Model;
            switch (PendingFileOperation)
            {
                case DriveFileOperation.CreateDirectory:
                    await _fileCommands.CreateDirectoryAsync(CurrentPath, FileOperationValue, _lifetime.ClosingToken).ConfigureAwait(false); break;
                case DriveFileOperation.Rename when selected is not null:
                    await _fileCommands.RenameAsync(selected.Path, FileOperationValue, _lifetime.ClosingToken).ConfigureAwait(false); break;
                case DriveFileOperation.Copy when selected is not null:
                    await _fileCommands.CopyAsync(selected.Path, new RemotePath(FileOperationValue), _lifetime.ClosingToken).ConfigureAwait(false); break;
                case DriveFileOperation.Move when selected is not null:
                    await _fileCommands.MoveAsync(selected.Path, new RemotePath(FileOperationValue), _lifetime.ClosingToken).ConfigureAwait(false); break;
                case DriveFileOperation.Delete when selected is not null:
                    await _fileCommands.DeleteAsync(selected.Path, _lifetime.ClosingToken).ConfigureAwait(false); break;
                default: return;
            }
            _dispatcher.Post(() => { CancelFileOperation(); SetNotice("文件操作已完成。", DriveNoticeKind.Information); });
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidOperationException or BaiduApiException)
        {
            _dispatcher.Post(() => SetNotice(exception.Message, DriveNoticeKind.Error));
        }
    }

    private Task ShowCategoryAsync(RemoteFileCategory category) => LoadCategoryAsync(category, 0, CancellationToken.None);

    private Task ShowDirectoryViewAsync()
    {
        ActiveCategory = null;
        ContentMode = DriveContentMode.Directory;
        return LoadAsync(CurrentPath, 0, DriveNavigationMode.Replace, CancellationToken.None);
    }

    private async Task LoadCategoryAsync(RemoteFileCategory category, int start, CancellationToken callerCancellation)
    {
        if (_metadataQueries is null || !IsAuthenticated || _disposed || _lifetime.IsClosing) return;
        CancelCurrentLoad();
        var generation = Interlocked.Increment(ref _loadGeneration);
        _loadCancellation = CancellationTokenSource.CreateLinkedTokenSource(callerCancellation, _lifetime.ClosingToken);
        var token = _loadCancellation.Token;
        _dispatcher.Post(() => SetState(DriveBrowserState.Loading, $"正在加载{CategoryName(category)}分类"));
        try
        {
            var page = await _metadataQueries.ListCategoryAsync(category, CategoryExtensionFilter, start, Limit, token).ConfigureAwait(false);
            if (generation != Volatile.Read(ref _loadGeneration) || token.IsCancellationRequested || _lifetime.IsClosing) return;
            _dispatcher.Post(() =>
            {
                ActiveCategory = category;
                ContentMode = DriveContentMode.Category;
                Start = page.Start;
                HasNextPage = page.HasMore;
                SelectedItem = null;
                _items.Clear();
                foreach (var item in page.Items) _items.Add(new RemoteItemRowViewModel(item));
                SetState(_items.Count == 0 ? DriveBrowserState.Empty : DriveBrowserState.Ready,
                    _items.Count == 0 ? $"{CategoryName(category)}分类为空。" : $"已加载 {_items.Count} 个{CategoryName(category)}项目。");
                OnPropertyChanged(nameof(PageText));
                NotifyCommands();
            });
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception exception) when (exception is BaiduApiException or InvalidOperationException or ArgumentException)
        {
            if (generation == Volatile.Read(ref _loadGeneration)) _dispatcher.Post(() => SetState(DriveBrowserState.Faulted, exception.Message));
        }
    }

    private async Task LoadSearchAsync(int pageNumber, CancellationToken callerCancellation)
    {
        if (_searchQueries is null || !IsAuthenticated || _disposed || _lifetime.IsClosing) return;
        CancelCurrentLoad();
        var generation = Interlocked.Increment(ref _loadGeneration);
        _loadCancellation = CancellationTokenSource.CreateLinkedTokenSource(callerCancellation, _lifetime.ClosingToken);
        var token = _loadCancellation.Token;
        _dispatcher.Post(() => SetState(DriveBrowserState.Loading, "正在搜索应用目录"));
        try
        {
            // 短延迟只合并用户连续触发的搜索命令；取消旧请求和 generation 校验共同阻止迟到结果覆盖新关键字。
            await Task.Delay(TimeSpan.FromMilliseconds(250), token).ConfigureAwait(false);
            var directory = SearchInApplicationRoot ? _remoteRoot : CurrentPath;
            var result = await _searchQueries.SearchAsync(directory, SearchKeyword, SearchRecursively, SearchCategory, pageNumber, Limit, token).ConfigureAwait(false);
            if (generation != Volatile.Read(ref _loadGeneration) || token.IsCancellationRequested || _lifetime.IsClosing) return;
            _dispatcher.Post(() =>
            {
                ActiveCategory = null;
                ContentMode = DriveContentMode.KeywordSearch;
                Start = (result.Page - 1) * result.Limit;
                HasNextPage = result.HasMore;
                ReplaceVisibleItems(result.Items, result.Items.Count == 0 ? "没有匹配的文件。" : $"找到 {result.Items.Count} 个结果。");
            });
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception exception) when (exception is BaiduApiException or InvalidOperationException or ArgumentException)
        {
            if (generation == Volatile.Read(ref _loadGeneration)) _dispatcher.Post(() => SetState(DriveBrowserState.Faulted, exception.Message));
        }
    }

    private async Task BuildIndexAsync()
    {
        if (_searchQueries is null) return;
        try
        {
            var snapshot = await _searchQueries.BuildNextIndexPageAsync(Limit, null, null, _lifetime.ClosingToken).ConfigureAwait(false);
            _dispatcher.Post(() =>
            {
                IndexStatusText = snapshot.HasMore
                    ? $"已索引 {snapshot.Items.Count} 项，可继续获取下一页"
                    : $"索引完成，共 {snapshot.Items.Count} 项";
                SearchCurrentIndex();
                SearchIndexCommand.NotifyCanExecuteChanged();
            });
        }
        catch (Exception exception) when (exception is BaiduApiException or InvalidOperationException or ArgumentException)
        {
            _dispatcher.Post(() => SetNotice(exception.Message, DriveNoticeKind.Error));
        }
    }

    private void SearchCurrentIndex()
    {
        if (_searchQueries is null) return;
        try
        {
            var results = _searchQueries.SearchIndex(SearchKeyword);
            ActiveCategory = null;
            ContentMode = DriveContentMode.SessionIndex;
            Start = 0;
            HasNextPage = false;
            ReplaceVisibleItems(results, results.Count == 0 ? "会话索引中没有匹配项。" : $"会话索引命中 {results.Count} 项。");
        }
        catch (Exception exception) when (exception is InvalidOperationException or ArgumentException)
        {
            SetNotice(exception.Message, DriveNoticeKind.Error);
        }
    }

    private Task OpenContainingDirectoryAsync()
    {
        var parent = SelectedItem?.Model.Path.Parent;
        return parent is null ? Task.CompletedTask : LoadAsync(parent, 0, DriveNavigationMode.PushHistory, CancellationToken.None);
    }

    private void ReplaceVisibleItems(IReadOnlyList<RemoteItem> items, string message)
    {
        SelectedItem = null;
        _items.Clear();
        foreach (var item in items) _items.Add(new RemoteItemRowViewModel(item));
        SetState(_items.Count == 0 ? DriveBrowserState.Empty : DriveBrowserState.Ready, message);
        OnPropertyChanged(nameof(PageText));
        NotifyCommands();
    }

    private async Task ProbeSemanticCapabilityAsync()
    {
        if (_semanticSearch is null) return;
        try
        {
            SemanticStatusText = "正在探测语义搜索权限";
            var capability = await _semanticSearch.ProbeAsync(_lifetime.ClosingToken).ConfigureAwait(false);
            _dispatcher.Post(() =>
            {
                SemanticCapability = capability;
                SemanticStatusText = capability switch
                {
                    SemanticSearchCapability.Available => "语义搜索可用",
                    SemanticSearchCapability.PermissionRequired => "当前应用未获得语义搜索权限",
                    SemanticSearchCapability.QuotaLimited => "语义搜索配额或频率受限",
                    SemanticSearchCapability.Unavailable => "当前环境不提供语义搜索",
                    _ => "语义搜索状态未知"
                };
            });
        }
        catch (Exception exception) when (exception is BaiduApiException or InvalidOperationException or ArgumentException)
        {
            _dispatcher.Post(() =>
            {
                SemanticCapability = SemanticSearchCapability.Unknown;
                SemanticStatusText = "探测失败，可稍后重试；关键词搜索仍可使用";
                SetNotice(exception.Message, DriveNoticeKind.Error);
            });
        }
    }

    private async Task SemanticSearchAsync()
    {
        if (_semanticSearch is null || !CanRunSemanticSearch) return;
        CancelCurrentLoad();
        var generation = Interlocked.Increment(ref _loadGeneration);
        _loadCancellation = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.ClosingToken);
        var token = _loadCancellation.Token;
        _dispatcher.Post(() => SetState(DriveBrowserState.Loading, "正在执行语义搜索"));
        try
        {
            var results = await _semanticSearch.SearchAsync(SemanticQuery, SearchCategory, Math.Min(Limit, 100), token).ConfigureAwait(false);
            if (generation != Volatile.Read(ref _loadGeneration) || token.IsCancellationRequested || _lifetime.IsClosing) return;
            _dispatcher.Post(() =>
            {
                _semanticHits.Clear();
                foreach (var hit in results) _semanticHits[hit.Item.FileSystemId] = hit;
                ActiveCategory = null;
                ContentMode = DriveContentMode.SemanticSearch;
                Start = 0;
                HasNextPage = false;
                ReplaceVisibleItems(results.Select(hit => hit.Item).ToArray(),
                    results.Count == 0 ? "语义搜索没有结果。" : $"语义搜索命中 {results.Count} 项。");
            });
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception exception) when (exception is BaiduApiException or InvalidOperationException or ArgumentException)
        {
            if (generation == Volatile.Read(ref _loadGeneration))
                _dispatcher.Post(() =>
                {
                    SemanticCapability = _semanticSearch.Capability;
                    SemanticStatusText = SemanticCapability == SemanticSearchCapability.Available
                        ? "语义搜索可用"
                        : "语义搜索能力已变化，请查看提示";
                    SetNotice(exception.Message, DriveNoticeKind.Error);
                });
        }
    }

    private void StartDetailsLoad(RemoteItem? item)
    {
        _detailsCancellation?.Cancel();
        _detailsCancellation?.Dispose();
        _detailsCancellation = null;
        var generation = Interlocked.Increment(ref _detailsGeneration);
        SelectedDetails = null;
        DetailsError = null;
        IsDetailsLoading = false;
        if (item is null || _metadataQueries is null || !IsAuthenticated || _lifetime.IsClosing) return;
        _detailsCancellation = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.ClosingToken);
        IsDetailsLoading = true;
        _ = LoadDetailsAsync(item, generation, _detailsCancellation.Token);
    }

    private async Task LoadDetailsAsync(RemoteItem item, long generation, CancellationToken cancellationToken)
    {
        try
        {
            var details = await _metadataQueries!.GetDetailsAsync(item, cancellationToken).ConfigureAwait(false);
            if (generation != Volatile.Read(ref _detailsGeneration) || cancellationToken.IsCancellationRequested) return;
            _dispatcher.Post(() => { SelectedDetails = details; IsDetailsLoading = false; });
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { }
        catch (Exception exception) when (exception is BaiduApiException or InvalidOperationException or ArgumentException)
        {
            if (generation == Volatile.Read(ref _detailsGeneration))
                _dispatcher.Post(() => { DetailsError = exception.Message; IsDetailsLoading = false; });
        }
    }

    private async Task LoadCategoryCountsAsync(CancellationToken cancellationToken)
    {
        if (_metadataQueries is null || !IsAuthenticated) return;
        try
        {
            var counts = await _metadataQueries.GetCategoryCountsAsync(cancellationToken).ConfigureAwait(false);
            var text = string.Join(" · ", counts.Values.Where(pair => pair.Value > 0).Select(pair => $"{CategoryName(pair.Key)} {pair.Value}"));
            _dispatcher.Post(() => CategoryCountsText = text);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { }
        catch (Exception exception) when (exception is BaiduApiException or InvalidOperationException or ArgumentException)
        {
            // 分类计数是辅助信息，失败不能覆盖目录或分类列表的主状态。
            _dispatcher.Post(() => CategoryCountsText = string.Empty);
        }
    }

    private static string CategoryName(RemoteFileCategory category) => category switch
    {
        RemoteFileCategory.Video => "视频", RemoteFileCategory.Audio => "音频", RemoteFileCategory.Image => "图片",
        RemoteFileCategory.Document => "文档", RemoteFileCategory.Application => "应用",
        RemoteFileCategory.Other => "其他", RemoteFileCategory.Torrent => "种子", _ => "文件"
    };

    private async Task LoadAsync(RemotePath path, int start, DriveNavigationMode navigationMode, CancellationToken callerCancellation)
    {
        ArgumentNullException.ThrowIfNull(path);
        // 所有导航入口最终都汇聚到此处，包括面包屑、后退、目录双击和测试公开入口。
        // 在发起 HTTP 前统一校验，既避免遗漏某个 UI 命令，也阻止服务端异常数据把用户带出应用目录。
        _pathScope.EnsureContains(path);
        ActiveCategory = null;
        ContentMode = DriveContentMode.Directory;
        if (!IsAuthenticated || _disposed || _lifetime.IsClosing) return;
        CancelCurrentLoad();
        var generation = Interlocked.Increment(ref _loadGeneration);
        var previous = new DriveLocation(CurrentPath, Start);
        var expectedBackTarget = navigationMode == DriveNavigationMode.Back && _backStack.Count > 0 ? _backStack[^1] : null;
        _loadCancellation = CancellationTokenSource.CreateLinkedTokenSource(callerCancellation, _lifetime.ClosingToken);
        var token = _loadCancellation.Token;
        _dispatcher.Post(() => SetState(DriveBrowserState.Loading, $"正在加载 {path.Value}"));
        try
        {
            var page = await _accountSession.ExecuteAsync(
                (accessToken, operationToken) => _remoteFileApi.ListAsync(accessToken, path, start, Limit, SortField, SortDescending, operationToken),
                replayAllowed: true,
                token).ConfigureAwait(false);

            foreach (var item in page.Items) _pathScope.EnsureContains(item.Path);

            if (generation != Volatile.Read(ref _loadGeneration) || token.IsCancellationRequested || _lifetime.IsClosing) return;
            _dispatcher.Post(() => ApplyPage(path, page, navigationMode, previous, expectedBackTarget));
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception exception) when (exception is BaiduApiException or InvalidOperationException or ArgumentException)
        {
            if (generation != Volatile.Read(ref _loadGeneration) || _lifetime.IsClosing) return;
            _dispatcher.Post(() => SetState(DriveBrowserState.Faulted, exception.Message));
        }
    }

    private void ApplyPage(RemotePath path, RemotePage page, DriveNavigationMode navigationMode, DriveLocation previous, DriveLocation? expectedBackTarget)
    {
        if (_disposed || _lifetime.IsClosing) return;

        // 历史只在网络结果成功并即将成为可见页面时提交。请求失败、取消和迟到结果都不会改变栈，
        // 因而“后退”始终指向用户确实看见过的页面，而不是曾经尝试访问的地址。
        if (navigationMode == DriveNavigationMode.PushHistory && (previous.Path != path || previous.Start != page.Start)) _backStack.Add(previous);
        else if (navigationMode == DriveNavigationMode.Back && expectedBackTarget is not null && _backStack.Count > 0 && _backStack[^1] == expectedBackTarget) _backStack.RemoveAt(_backStack.Count - 1);

        CurrentPath = path;
        Start = page.Start;
        HasNextPage = page.HasMore;
        SelectedItem = null;
        _items.Clear();
        foreach (var item in page.Items) _items.Add(new RemoteItemRowViewModel(item));
        Breadcrumbs = CreateBreadcrumbs(path, _remoteRoot);
        SetState(_items.Count == 0 ? DriveBrowserState.Empty : DriveBrowserState.Ready, _items.Count == 0 ? "当前目录为空。" : $"已加载 {_items.Count} 项。");
        OnPropertyChanged(nameof(PageText));
        OnPropertyChanged(nameof(IsBlockingLoading));
        OnPropertyChanged(nameof(IsRefreshing));
        OnPropertyChanged(nameof(ShowBlockingFault));
        OnPropertyChanged(nameof(CanGoBack));
        NotifyCommands();
    }

    private static IReadOnlyList<BreadcrumbItem> CreateBreadcrumbs(RemotePath path, RemotePath root)
    {
        var rootLabel = root == RemotePath.Root ? "根目录" : "应用根目录";
        var result = new List<BreadcrumbItem> { new(rootLabel, root) };
        if (path == root) return result;

        // 只展示 RemoteRoot 以下的相对层级，不把应用不可见的父目录泄露成可点击面包屑。
        var relativePath = root == RemotePath.Root
            ? path.Value.TrimStart('/')
            : path.Value[(root.Value.Length + 1)..];
        var current = root;
        foreach (var segment in relativePath.Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            current = current.Combine(segment);
            result.Add(new BreadcrumbItem(segment, current));
        }
        return result;
    }

    private void OnAccountChanged(object? sender, AccountSessionSnapshot snapshot) => _dispatcher.Post(() => ApplyAccountSnapshotAndRefresh(snapshot));

    private void OnRemoteDirectoryChanged(object? sender, RemoteDirectoryChanged change)
    {
        _searchQueries?.InvalidateIndex();
        if (_disposed || change.Directory != CurrentPath) return;
        _dispatcher.Post(() =>
        {
            if (!_disposed && change.Directory == CurrentPath && CanLoad()) RefreshCommand.Execute(null);
        });
    }

    private void ApplyAccountSnapshot(AccountSessionSnapshot snapshot)
    {
        var nextRoot = ResolveRemoteRoot(snapshot);
        var rootChanged = nextRoot != _remoteRoot;
        var accountIdentityChanged = Account?.AccountId != snapshot.Account?.AccountId
            || Account?.Generation != snapshot.Account?.Generation;
        _remoteRoot = nextRoot;
        OnPropertyChanged(nameof(RemoteRoot));
        Account = snapshot.Account;
        SemanticCapability = _semanticSearch?.Capability ?? SemanticSearchCapability.Unknown;
        OnPropertyChanged(nameof(IsAuthenticated));
        OnPropertyChanged(nameof(AccountDisplayName));
        OnPropertyChanged(nameof(QuotaText));
        OnPropertyChanged(nameof(QuotaPercent));
        OnPropertyChanged(nameof(AccountAvatarText));
        OnPropertyChanged(nameof(QuotaExpiryText));
        LoginCommand.NotifyCanExecuteChanged();
        LogoutCommand.NotifyCanExecuteChanged();
        if (snapshot.Account is null || rootChanged || accountIdentityChanged || !_pathScope.Contains(CurrentPath))
        {
            CancelCurrentLoad();
            _items.Clear();
            _backStack.Clear();
            CurrentPath = _remoteRoot;
            Start = 0;
            HasNextPage = false;
            Breadcrumbs = CreateBreadcrumbs(_remoteRoot, _remoteRoot);
            SelectedItem = null;
            _semanticHits.Clear();
            SemanticStatusText = snapshot.Account is null ? "登录后可探测语义搜索" : "语义搜索尚未探测";
            ClearNotice();
            SetState(
                snapshot.Account is null ? DriveBrowserState.AuthenticationRequired : DriveBrowserState.Idle,
                snapshot.Account is null ? snapshot.SafeMessage ?? "请先登录百度网盘。" : "应用根目录已更新，正在等待刷新。");
            OnPropertyChanged(nameof(PageText));
            OnPropertyChanged(nameof(CanGoBack));
        }
    }

    private void ApplyAccountSnapshotAndRefresh(AccountSessionSnapshot snapshot)
    {
        var wasAuthenticated = IsAuthenticated;
        var previousRoot = _remoteRoot;
        ApplyAccountSnapshot(snapshot);
        if (IsAuthenticated && (!wasAuthenticated || previousRoot != _remoteRoot) && !_lifetime.IsClosing && CanLoad())
        {
            RefreshCommand.Execute(null);
            _ = LoadCategoryCountsAsync(_lifetime.ClosingToken);
        }
    }

    private static RemotePath ResolveRemoteRoot(AccountSessionSnapshot snapshot)
    {
        if (string.IsNullOrWhiteSpace(snapshot.Settings?.RemoteRoot)) return RemotePath.Root;
        try
        {
            return new RemotePath(snapshot.Settings.RemoteRoot);
        }
        catch (ArgumentException)
        {
            // 配置页面负责给出具体校验错误；Document 在未修复配置前只展示安全空态，绝不据此发起请求。
            return RemotePath.Root;
        }
    }

    private void SetState(DriveBrowserState state, string message) { State = state; StatusMessage = message; }
    private void SetNotice(string message, DriveNoticeKind kind) { OperationNoticeKind = kind; OperationNotice = message; }
    private void ClearNotice() => OperationNotice = null;

    private void NotifyCommands()
    {
        RefreshCommand.NotifyCanExecuteChanged();
        RetryLoadCommand.NotifyCanExecuteChanged();
        GoUpCommand.NotifyCanExecuteChanged();
        GoBackCommand.NotifyCanExecuteChanged();
        ActivateSelectedCommand.NotifyCanExecuteChanged();
        OpenSelectedCommand.NotifyCanExecuteChanged();
        NextPageCommand.NotifyCanExecuteChanged();
        PreviousPageCommand.NotifyCanExecuteChanged();
        NavigateBreadcrumbCommand.NotifyCanExecuteChanged();
        SortCommand.NotifyCanExecuteChanged();
        CycleSortCommand.NotifyCanExecuteChanged();
        ToggleSortDirectionCommand.NotifyCanExecuteChanged();
        UploadCommand.NotifyCanExecuteChanged();
        DownloadCommand.NotifyCanExecuteChanged();
        CopySelectedPathCommand.NotifyCanExecuteChanged();
        ShowCategoryCommand.NotifyCanExecuteChanged();
        ShowDirectoryViewCommand.NotifyCanExecuteChanged();
        SearchCommand.NotifyCanExecuteChanged();
        ClearSearchCommand.NotifyCanExecuteChanged();
        BuildIndexCommand.NotifyCanExecuteChanged();
        SearchIndexCommand.NotifyCanExecuteChanged();
        OpenContainingDirectoryCommand.NotifyCanExecuteChanged();
        ProbeSemanticCapabilityCommand.NotifyCanExecuteChanged();
        SemanticSearchCommand.NotifyCanExecuteChanged();
        NotifyFileOperationCommands();
    }

    private void NotifyFileOperationCommands()
    {
        RequestCreateDirectoryCommand.NotifyCanExecuteChanged();
        RequestRenameCommand.NotifyCanExecuteChanged();
        RequestCopyCommand.NotifyCanExecuteChanged();
        RequestMoveCommand.NotifyCanExecuteChanged();
        RequestDeleteCommand.NotifyCanExecuteChanged();
        ConfirmFileOperationCommand.NotifyCanExecuteChanged();
        CancelFileOperationCommand.NotifyCanExecuteChanged();
        OnPropertyChanged(nameof(CanManageFiles));
        OnPropertyChanged(nameof(CanManageSelected));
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
        _backStack.Clear();
        CancelCurrentLoad();
        _detailsCancellation?.Cancel();
        _detailsCancellation?.Dispose();
        _detailsCancellation = null;
    }

    private sealed class UnavailableClipboardService : IClipboardService
    {
        public static readonly UnavailableClipboardService Instance = new();
        public Task<bool> TryCopyAsync(string text, CancellationToken cancellationToken) => Task.FromResult(false);
    }
}
