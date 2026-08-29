using System.Collections.ObjectModel;
using BaiduDiskPlugin.Application.Authentication;
using BaiduDiskPlugin.Application.Common;
using BaiduDiskPlugin.Application.Transfers;
using BaiduDiskPlugin.Domain.Accounts;
using BaiduDiskPlugin.Domain.Transfers;
using BaiduDiskPlugin.Features.DriveBrowser;
using BaiduDiskPlugin.Features.Login;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BaiduDiskPlugin.Features.TransferCenter;

public enum TransferTaskFilter { Active, Completed, Failed }
public enum TransferToolNoticeKind { Information, Error }
public enum TransferBulkAction { None, CancelActive, ClearCompleted, RetryProblems, ClearProblems }

/// <summary>
/// 一个稳定 Task ID 对应一个稳定行实例。Coordinator 最多 10Hz 发布进度时只更新属性，
/// 不重建命令或集合项，从而保留列表滚动位置、键盘焦点和上下文菜单状态。
/// </summary>
public sealed class TransferTaskRowViewModel : ObservableObject
{
    private readonly IErrorPresentationService _errorPresentationService;
    private readonly Func<TransferTaskRowViewModel, Task> _cancel;
    private readonly Func<TransferTaskRowViewModel, Task> _retry;
    private readonly Func<TransferTaskRowViewModel, Task> _login;
    private readonly Func<TransferTaskRowViewModel, Task> _openDirectory;
    private readonly Func<TransferTaskRowViewModel, Task> _remove;
    private readonly Func<TransferTaskRowViewModel, string, Task> _copy;
    private TransferTaskRecord _task;
    private AccountSnapshot? _account;
    private ErrorPresentation _errorPresentation;
    private bool _isBusy;

    internal TransferTaskRowViewModel(
        TransferTaskRecord task,
        AccountSnapshot? account,
        IErrorPresentationService errorPresentationService,
        Func<TransferTaskRowViewModel, Task> cancel,
        Func<TransferTaskRowViewModel, Task> retry,
        Func<TransferTaskRowViewModel, Task> login,
        Func<TransferTaskRowViewModel, Task> openDirectory,
        Func<TransferTaskRowViewModel, Task> remove,
        Func<TransferTaskRowViewModel, string, Task> copy)
    {
        _task = task;
        _account = account;
        _errorPresentationService = errorPresentationService;
        _errorPresentation = errorPresentationService.Present(task.ErrorCategory, task.SafeError);
        _cancel = cancel;
        _retry = retry;
        _login = login;
        _openDirectory = openDirectory;
        _remove = remove;
        _copy = copy;
        CancelCommand = new AsyncRelayCommand(() => _cancel(this), () => CanCancel && !IsBusy);
        RetryCommand = new AsyncRelayCommand(() => _retry(this), () => CanRetry && !IsBusy);
        LoginCommand = new AsyncRelayCommand(() => _login(this), () => CanLogin && !IsBusy);
        OpenDirectoryCommand = new AsyncRelayCommand(() => _openDirectory(this), () => CanOpenDirectory && !IsBusy);
        RemoveCommand = new AsyncRelayCommand(() => _remove(this), () => CanRemove && !IsBusy);
        CopySourceCommand = new AsyncRelayCommand(() => _copy(this, Task.Source), () => !IsBusy);
        CopyTargetCommand = new AsyncRelayCommand(() => _copy(this, Task.Target), () => !IsBusy);
        CopyErrorCommand = new AsyncRelayCommand(() => _copy(this, Task.SafeError ?? string.Empty), () => HasError && !IsBusy);
    }

    public TransferTaskRecord Task => _task;
    public Guid Id => Task.Id;
    public string DisplayName => Task.DisplayName;
    public string DirectionText => Task.Direction == TransferDirection.Upload ? "上传" : "下载";
    public string StatusText => Task.Status switch
    {
        TransferTaskStatus.Queued => "排队中",
        TransferTaskStatus.Running => "传输中",
        TransferTaskStatus.WaitingForAuthentication => "等待登录",
        TransferTaskStatus.Cancelling => "正在取消",
        TransferTaskStatus.Completed => "已完成",
        TransferTaskStatus.Failed => "失败",
        _ => Task.SafeError == "任务已取消。" ? "已取消" : "已中断"
    };
    public string DetailText => Task.SafeError is null
        ? $"{ByteSize.Format(Task.TransferredBytes)} / {ByteSize.Format(Task.TotalBytes)}"
        : _errorPresentation.Summary;
    public string RecoveryText => Task.SafeError is null ? string.Empty : _errorPresentation.RecoveryAction;
    public string SpeedText => Task.BytesPerSecond <= 0 ? string.Empty : $"{ByteSize.Format((long)Task.BytesPerSecond)}/s";
    public string AttemptText => Task.Attempt <= 0 ? string.Empty : $"第 {Task.Attempt + 1} 次尝试";
    public string UpdatedText => Task.UpdatedAt.LocalDateTime.ToString("MM-dd HH:mm:ss", System.Globalization.CultureInfo.CurrentCulture);
    public string ProgressText => IsProgressIndeterminate ? "进度未知" : $"{ProgressPercent:0.#}%";
    public double ProgressPercent => Task.Status == TransferTaskStatus.Completed
        ? 100
        : Task.TotalBytes <= 0 ? 0 : Math.Clamp(Task.TransferredBytes * 100d / Task.TotalBytes, 0, 100);
    public bool IsProgressIndeterminate => Task.TotalBytes <= 0 && Task.Status is TransferTaskStatus.Queued or TransferTaskStatus.Running;
    public bool HasError => !string.IsNullOrWhiteSpace(Task.SafeError);
    public bool CanCancel => Task.Status is TransferTaskStatus.Queued or TransferTaskStatus.Running or TransferTaskStatus.WaitingForAuthentication;
    public bool CanLogin => Task.Status == TransferTaskStatus.WaitingForAuthentication && _account is null;
    public bool CanRetry => (Task.Status is TransferTaskStatus.Failed or TransferTaskStatus.Interrupted or TransferTaskStatus.WaitingForAuthentication)
        && _account is not null
        && string.Equals(_account.AccountId, Task.AccountId, StringComparison.Ordinal);
    public bool CanOpenDirectory => Task.Direction == TransferDirection.Download && Task.Status == TransferTaskStatus.Completed;
    public bool CanRemove => Task.Status is TransferTaskStatus.Completed or TransferTaskStatus.Failed or TransferTaskStatus.Interrupted;
    public bool IsBusy
    {
        get => _isBusy;
        internal set
        {
            if (!SetProperty(ref _isBusy, value)) return;
            NotifyCommands();
        }
    }

    public IAsyncRelayCommand CancelCommand { get; }
    public IAsyncRelayCommand RetryCommand { get; }
    public IAsyncRelayCommand LoginCommand { get; }
    public IAsyncRelayCommand OpenDirectoryCommand { get; }
    public IAsyncRelayCommand RemoveCommand { get; }
    public IAsyncRelayCommand CopySourceCommand { get; }
    public IAsyncRelayCommand CopyTargetCommand { get; }
    public IAsyncRelayCommand CopyErrorCommand { get; }

    internal void Update(TransferTaskRecord task, AccountSnapshot? account)
    {
        if (task.Id != Id) throw new ArgumentException("不能用其他任务更新现有传输行。", nameof(task));
        if (task == _task && account == _account) return;
        _task = task;
        _account = account;
        _errorPresentation = _errorPresentationService.Present(task.ErrorCategory, task.SafeError);
        OnPropertyChanged(nameof(Task));
        OnPropertyChanged(nameof(DisplayName));
        OnPropertyChanged(nameof(DirectionText));
        OnPropertyChanged(nameof(StatusText));
        OnPropertyChanged(nameof(DetailText));
        OnPropertyChanged(nameof(RecoveryText));
        OnPropertyChanged(nameof(SpeedText));
        OnPropertyChanged(nameof(AttemptText));
        OnPropertyChanged(nameof(UpdatedText));
        OnPropertyChanged(nameof(ProgressText));
        OnPropertyChanged(nameof(ProgressPercent));
        OnPropertyChanged(nameof(IsProgressIndeterminate));
        OnPropertyChanged(nameof(HasError));
        OnPropertyChanged(nameof(CanCancel));
        OnPropertyChanged(nameof(CanLogin));
        OnPropertyChanged(nameof(CanRetry));
        OnPropertyChanged(nameof(CanOpenDirectory));
        OnPropertyChanged(nameof(CanRemove));
        NotifyCommands();
    }

    private void NotifyCommands()
    {
        CancelCommand.NotifyCanExecuteChanged();
        RetryCommand.NotifyCanExecuteChanged();
        LoginCommand.NotifyCanExecuteChanged();
        OpenDirectoryCommand.NotifyCanExecuteChanged();
        RemoveCommand.NotifyCanExecuteChanged();
        CopySourceCommand.NotifyCanExecuteChanged();
        CopyTargetCommand.NotifyCanExecuteChanged();
        CopyErrorCommand.NotifyCanExecuteChanged();
    }
}

/// <summary>
/// Tool 负责把插件级不可变任务事实投影为用户操作；它不拥有 worker 生命周期。
/// 行命令统一回到本 ViewModel，确保忙碌态、错误通知和确认策略只有一个所有者。
/// </summary>
public sealed partial class TransferCenterToolViewModel : ObservableObject, IDisposable
{
    private readonly IBaiduTransferCoordinator _coordinator;
    private readonly IUiDispatcher _dispatcher;
    private readonly ILocalDirectoryLauncher _directoryLauncher;
    private readonly IErrorPresentationService _errorPresentation;
    private readonly IBaiduAccountSession? _accountSession;
    private readonly ILoginDialogService? _loginDialog;
    private readonly IClipboardService? _clipboard;
    private readonly ObservableCollection<TransferTaskRowViewModel> _items = [];
    private readonly Dictionary<Guid, TransferTaskRowViewModel> _rows = [];
    private readonly CancellationTokenSource _operationCancellation = new();
    private IReadOnlyList<TransferTaskRecord> _snapshot;
    private AccountSnapshot? _account;
    private bool _disposed;

    public TransferCenterToolViewModel(
        IBaiduTransferCoordinator coordinator,
        IUiDispatcher dispatcher,
        ILocalDirectoryLauncher directoryLauncher,
        IErrorPresentationService errorPresentation,
        IBaiduAccountSession? accountSession = null,
        ILoginDialogService? loginDialog = null,
        IClipboardService? clipboard = null)
    {
        _coordinator = coordinator;
        _dispatcher = dispatcher;
        _directoryLauncher = directoryLauncher;
        _errorPresentation = errorPresentation;
        _accountSession = accountSession;
        _loginDialog = loginDialog;
        _clipboard = clipboard;
        _snapshot = coordinator.Snapshot;
        _account = accountSession?.Snapshot.Account;
        Items = new ReadOnlyObservableCollection<TransferTaskRowViewModel>(_items);
        ShowActiveCommand = new RelayCommand(() => Filter = TransferTaskFilter.Active);
        ShowCompletedCommand = new RelayCommand(() => Filter = TransferTaskFilter.Completed);
        ShowFailedCommand = new RelayCommand(() => Filter = TransferTaskFilter.Failed);
        RequestCancelAllCommand = new RelayCommand(() => RequestBulkAction(TransferBulkAction.CancelActive), () => ActiveCount > 0 && !IsBatchBusy);
        RequestClearCompletedCommand = new RelayCommand(() => RequestBulkAction(TransferBulkAction.ClearCompleted), () => CompletedCount > 0 && !IsBatchBusy);
        RequestRetryProblemsCommand = new RelayCommand(() => RequestBulkAction(TransferBulkAction.RetryProblems), () => RetryableCount > 0 && !IsBatchBusy);
        RequestClearProblemsCommand = new RelayCommand(() => RequestBulkAction(TransferBulkAction.ClearProblems), () => ProblemCount > 0 && !IsBatchBusy);
        ConfirmBulkActionCommand = new AsyncRelayCommand(ConfirmBulkActionAsync, () => IsConfirmationPending && !IsBatchBusy);
        CancelBulkActionCommand = new RelayCommand(CancelBulkAction, () => IsConfirmationPending && !IsBatchBusy);
        DismissNoticeCommand = new RelayCommand(() => Notice = null, () => HasNotice);
        coordinator.Changed += OnCoordinatorChanged;
        if (accountSession is not null) accountSession.Changed += OnAccountChanged;
        ReconcileProjection();
    }

    public ReadOnlyObservableCollection<TransferTaskRowViewModel> Items { get; }
    public IRelayCommand ShowActiveCommand { get; }
    public IRelayCommand ShowCompletedCommand { get; }
    public IRelayCommand ShowFailedCommand { get; }
    public IRelayCommand RequestCancelAllCommand { get; }
    public IRelayCommand RequestClearCompletedCommand { get; }
    public IRelayCommand RequestRetryProblemsCommand { get; }
    public IRelayCommand RequestClearProblemsCommand { get; }
    public IAsyncRelayCommand ConfirmBulkActionCommand { get; }
    public IRelayCommand CancelBulkActionCommand { get; }
    public IRelayCommand DismissNoticeCommand { get; }

    [ObservableProperty] private TransferTaskFilter _filter = TransferTaskFilter.Active;
    [ObservableProperty] private TransferBulkAction _pendingBulkAction;
    [ObservableProperty] private bool _isBatchBusy;
    [ObservableProperty] private string? _notice;
    [ObservableProperty] private TransferToolNoticeKind _noticeKind;
    [ObservableProperty] private int _activeCount;
    [ObservableProperty] private int _completedCount;
    [ObservableProperty] private int _problemCount;
    [ObservableProperty] private int _retryableCount;
    [ObservableProperty] private double _totalBytesPerSecond;

    public bool IsEmpty => Items.Count == 0;
    public bool HasNotice => !string.IsNullOrWhiteSpace(Notice);
    public bool IsNoticeError => HasNotice && NoticeKind == TransferToolNoticeKind.Error;
    public bool IsConfirmationPending => PendingBulkAction != TransferBulkAction.None;
    public bool IsActiveFilter => Filter == TransferTaskFilter.Active;
    public bool IsCompletedFilter => Filter == TransferTaskFilter.Completed;
    public bool IsProblemFilter => Filter == TransferTaskFilter.Failed;
    public string ActiveFilterText => $"进行中 {ActiveCount}";
    public string CompletedFilterText => $"已完成 {CompletedCount}";
    public string ProblemFilterText => $"异常 {ProblemCount}";
    public string SummaryText => ActiveCount == 0 ? "当前没有活动任务" : $"{ActiveCount} 个活动 · {ByteSize.Format((long)TotalBytesPerSecond)}/s";
    public string EmptyMessage => Filter switch
    {
        TransferTaskFilter.Active => "当前没有活动任务",
        TransferTaskFilter.Completed => "还没有完成的任务",
        _ => "没有失败、取消或中断的任务"
    };
    public int ConfirmationCount => PendingBulkAction switch
    {
        TransferBulkAction.CancelActive => ActiveCount,
        TransferBulkAction.ClearCompleted => CompletedCount,
        TransferBulkAction.RetryProblems => RetryableCount,
        TransferBulkAction.ClearProblems => ProblemCount,
        _ => 0
    };
    public string ConfirmationTitle => PendingBulkAction switch
    {
        TransferBulkAction.CancelActive => $"取消 {ConfirmationCount} 个活动任务？",
        TransferBulkAction.ClearCompleted => $"清空 {ConfirmationCount} 条已完成记录？",
        TransferBulkAction.RetryProblems => $"重试 {ConfirmationCount} 个可重试任务？",
        TransferBulkAction.ClearProblems => $"清空 {ConfirmationCount} 条异常记录？",
        _ => string.Empty
    };
    public string ConfirmationDescription => PendingBulkAction is TransferBulkAction.ClearCompleted or TransferBulkAction.ClearProblems
        ? "此操作只删除传输记录，不会删除本地或网盘文件。"
        : PendingBulkAction == TransferBulkAction.CancelActive
            ? "运行中的传输会协作取消，已完成的任务不受影响。"
            : "只重试属于当前登录账号且状态允许的任务。";

    partial void OnFilterChanged(TransferTaskFilter value)
    {
        CancelBulkAction();
        NotifyFilterProjection();
        ReconcileVisibleItems();
    }

    partial void OnPendingBulkActionChanged(TransferBulkAction value) => NotifyConfirmationProjection();
    partial void OnNoticeChanged(string? value) { OnPropertyChanged(nameof(HasNotice)); OnPropertyChanged(nameof(IsNoticeError)); DismissNoticeCommand.NotifyCanExecuteChanged(); }
    partial void OnNoticeKindChanged(TransferToolNoticeKind value) => OnPropertyChanged(nameof(IsNoticeError));
    partial void OnIsBatchBusyChanged(bool value) => NotifyBulkCommands();

    private void OnCoordinatorChanged(object? sender, IReadOnlyList<TransferTaskRecord> snapshot)
    {
        if (_disposed) return;
        _dispatcher.Post(() =>
        {
            if (_disposed) return;
            _snapshot = snapshot;
            ReconcileProjection();
        });
    }

    private void OnAccountChanged(object? sender, AccountSessionSnapshot snapshot)
    {
        if (_disposed) return;
        _dispatcher.Post(() =>
        {
            if (_disposed) return;
            _account = snapshot.Account;
            ReconcileProjection();
        });
    }

    private void ReconcileProjection()
    {
        var activeIds = _snapshot.Select(task => task.Id).ToHashSet();
        foreach (var stale in _rows.Keys.Where(id => !activeIds.Contains(id)).ToArray()) _rows.Remove(stale);
        foreach (var task in _snapshot)
        {
            if (!_rows.TryGetValue(task.Id, out var row))
            {
                row = new TransferTaskRowViewModel(task, _account, _errorPresentation,
                    CancelRowAsync, RetryRowAsync, LoginRowAsync, OpenDirectoryRowAsync, RemoveRowAsync, CopyRowTextAsync);
                _rows.Add(task.Id, row);
            }
            else row.Update(task, _account);
        }

        ActiveCount = _snapshot.Count(task => IsActive(task.Status));
        CompletedCount = _snapshot.Count(task => task.Status == TransferTaskStatus.Completed);
        ProblemCount = _snapshot.Count(task => task.Status is TransferTaskStatus.Failed or TransferTaskStatus.Interrupted);
        RetryableCount = _snapshot.Count(task => IsRetryableForCurrentAccount(task));
        TotalBytesPerSecond = _snapshot.Where(task => task.Status == TransferTaskStatus.Running).Sum(task => task.BytesPerSecond);
        OnPropertyChanged(nameof(ActiveFilterText));
        OnPropertyChanged(nameof(CompletedFilterText));
        OnPropertyChanged(nameof(ProblemFilterText));
        OnPropertyChanged(nameof(SummaryText));
        NotifyConfirmationProjection();
        NotifyBulkCommands();
        ReconcileVisibleItems();
    }

    private void ReconcileVisibleItems()
    {
        var desired = _snapshot.Where(MatchesFilter).Select(task => _rows[task.Id]).ToArray();
        for (var index = 0; index < desired.Length; index++)
        {
            if (index < _items.Count && ReferenceEquals(_items[index], desired[index])) continue;
            var existingIndex = _items.IndexOf(desired[index]);
            if (existingIndex >= 0) _items.Move(existingIndex, index);
            else _items.Insert(index, desired[index]);
        }
        while (_items.Count > desired.Length) _items.RemoveAt(_items.Count - 1);
        OnPropertyChanged(nameof(IsEmpty));
        OnPropertyChanged(nameof(EmptyMessage));
    }

    private void RequestBulkAction(TransferBulkAction action)
    {
        if (IsBatchBusy) return;
        PendingBulkAction = action;
    }

    private void CancelBulkAction()
    {
        if (!IsBatchBusy) PendingBulkAction = TransferBulkAction.None;
    }

    private async Task ConfirmBulkActionAsync()
    {
        var action = PendingBulkAction;
        if (action == TransferBulkAction.None || IsBatchBusy) return;
        IsBatchBusy = true;
        try
        {
            var result = action switch
            {
                TransferBulkAction.CancelActive => await _coordinator.CancelAllAsync(_operationCancellation.Token),
                TransferBulkAction.ClearCompleted => await _coordinator.ClearTerminalAsync(TransferHistoryScope.Completed, _operationCancellation.Token),
                TransferBulkAction.RetryProblems => await _coordinator.RetryAllAsync(_operationCancellation.Token),
                TransferBulkAction.ClearProblems => await _coordinator.ClearTerminalAsync(TransferHistoryScope.Problems, _operationCancellation.Token),
                _ => new TransferBatchResult(0, 0, 0, 0)
            };
            SetNotice(FormatBatchResult(action, result), result.Failed > 0 ? TransferToolNoticeKind.Error : TransferToolNoticeKind.Information);
        }
        catch (OperationCanceledException) when (_operationCancellation.IsCancellationRequested) { }
        catch (Exception exception) { SetSafeExceptionNotice(exception); }
        finally
        {
            PendingBulkAction = TransferBulkAction.None;
            IsBatchBusy = false;
        }
    }

    private Task CancelRowAsync(TransferTaskRowViewModel row) => RunRowActionAsync(row,
        () => _coordinator.CancelAsync(row.Id, _operationCancellation.Token), "已提交取消请求。");

    private async Task RetryRowAsync(TransferTaskRowViewModel row)
    {
        await RunRowActionAsync(row, () => _coordinator.RetryAsync(row.Id, _operationCancellation.Token), "任务已重新加入队列。");
        // 重试后任务会从异常筛选移到进行中。主动切换可避免任务消失后用户误以为按钮没有生效。
        if (!IsNoticeError) Filter = TransferTaskFilter.Active;
    }

    private Task OpenDirectoryRowAsync(TransferTaskRowViewModel row) => RunRowActionAsync(row,
        () => _directoryLauncher.OpenContainingDirectoryAsync(row.Task.Target, _operationCancellation.Token), "已打开文件所在目录。");

    private Task RemoveRowAsync(TransferTaskRowViewModel row) => RunRowActionAsync(row,
        () => _coordinator.RemoveTerminalAsync(row.Id, _operationCancellation.Token), "传输记录已移除，不会删除文件。");

    private async Task LoginRowAsync(TransferTaskRowViewModel row)
    {
        if (_loginDialog is null) { SetNotice("当前环境不能打开登录窗口。", TransferToolNoticeKind.Error); return; }
        await RunRowActionAsync(row, async () =>
        {
            var loggedIn = await _loginDialog.ShowAsync(_operationCancellation.Token);
            if (!loggedIn) throw new OperationCanceledException("用户取消登录。", _operationCancellation.Token);
        }, "登录成功，请显式重试等待中的任务。", suppressUserCancellation: true);
    }

    private Task CopyRowTextAsync(TransferTaskRowViewModel row, string text) => RunRowActionAsync(row, async () =>
    {
        if (_clipboard is null || !await _clipboard.TryCopyAsync(text, _operationCancellation.Token))
            throw new InvalidOperationException("当前环境无法使用剪贴板。");
    }, "内容已复制。");

    private async Task RunRowActionAsync(TransferTaskRowViewModel row, Func<Task> action, string success, bool suppressUserCancellation = false)
    {
        if (row.IsBusy || _disposed) return;
        row.IsBusy = true;
        try
        {
            await action();
            SetNotice(success, TransferToolNoticeKind.Information);
        }
        catch (OperationCanceledException) when (_operationCancellation.IsCancellationRequested || suppressUserCancellation) { }
        catch (Exception exception) { SetSafeExceptionNotice(exception); }
        finally { row.IsBusy = false; }
    }

    private void SetSafeExceptionNotice(Exception exception)
    {
        var message = exception is InvalidOperationException or ArgumentException
            ? exception.Message
            : ExceptionErrorClassifier.Classify(exception).SafeMessage;
        SetNotice(message, TransferToolNoticeKind.Error);
    }

    private void SetNotice(string message, TransferToolNoticeKind kind) { NoticeKind = kind; Notice = message; }

    private static string FormatBatchResult(TransferBulkAction action, TransferBatchResult result)
    {
        if (!string.IsNullOrWhiteSpace(result.SafeMessage) && result.Succeeded == 0) return result.SafeMessage;
        var verb = action switch
        {
            TransferBulkAction.CancelActive => "取消",
            TransferBulkAction.RetryProblems => "重试",
            _ => "清理"
        };
        var suffix = result.Skipped > 0 ? $"，跳过 {result.Skipped} 个" : string.Empty;
        return $"已{verb} {result.Succeeded} 个任务{suffix}。";
    }

    private bool IsRetryableForCurrentAccount(TransferTaskRecord task) =>
        (task.Status is TransferTaskStatus.Failed or TransferTaskStatus.Interrupted)
        && _account is not null
        && string.Equals(_account.AccountId, task.AccountId, StringComparison.Ordinal);

    private bool MatchesFilter(TransferTaskRecord task) => Filter switch
    {
        TransferTaskFilter.Active => IsActive(task.Status),
        TransferTaskFilter.Completed => task.Status == TransferTaskStatus.Completed,
        _ => task.Status is TransferTaskStatus.Failed or TransferTaskStatus.Interrupted
    };

    private static bool IsActive(TransferTaskStatus status) => status is TransferTaskStatus.Queued or TransferTaskStatus.Running
        or TransferTaskStatus.WaitingForAuthentication or TransferTaskStatus.Cancelling;

    private void NotifyFilterProjection()
    {
        OnPropertyChanged(nameof(IsActiveFilter));
        OnPropertyChanged(nameof(IsCompletedFilter));
        OnPropertyChanged(nameof(IsProblemFilter));
    }

    private void NotifyConfirmationProjection()
    {
        OnPropertyChanged(nameof(IsConfirmationPending));
        OnPropertyChanged(nameof(ConfirmationCount));
        OnPropertyChanged(nameof(ConfirmationTitle));
        OnPropertyChanged(nameof(ConfirmationDescription));
        ConfirmBulkActionCommand.NotifyCanExecuteChanged();
        CancelBulkActionCommand.NotifyCanExecuteChanged();
    }

    private void NotifyBulkCommands()
    {
        RequestCancelAllCommand.NotifyCanExecuteChanged();
        RequestClearCompletedCommand.NotifyCanExecuteChanged();
        RequestRetryProblemsCommand.NotifyCanExecuteChanged();
        RequestClearProblemsCommand.NotifyCanExecuteChanged();
        ConfirmBulkActionCommand.NotifyCanExecuteChanged();
        CancelBulkActionCommand.NotifyCanExecuteChanged();
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _coordinator.Changed -= OnCoordinatorChanged;
        if (_accountSession is not null) _accountSession.Changed -= OnAccountChanged;
        _operationCancellation.Cancel();
        _operationCancellation.Dispose();
        PendingBulkAction = TransferBulkAction.None;
        // Tool 只是观察者。不能在这里停止 Coordinator；后台生命周期仍只由插件 Lifecycle 管理。
    }
}
