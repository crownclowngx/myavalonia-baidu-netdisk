using System.Collections.ObjectModel;
using BaiduDiskPlugin.Application.Common;
using BaiduDiskPlugin.Application.Transfers;
using BaiduDiskPlugin.Domain.Transfers;
using BaiduDiskPlugin.Features.DriveBrowser;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BaiduDiskPlugin.Features.TransferCenter;

/// <summary>传输中心的三个稳定筛选入口。</summary>
public enum TransferTaskFilter
{
    Active,
    Completed,
    Failed
}

/// <summary>把不可变任务快照转换为一行紧凑、可绑定的显示模型。</summary>
public sealed class TransferTaskRowViewModel
{
    private readonly IBaiduTransferCoordinator _coordinator;
    private readonly ILocalDirectoryLauncher _directoryLauncher;
    private readonly ErrorPresentation _errorPresentation;
    private readonly Action? _retrySubmitted;

    public TransferTaskRowViewModel(
        TransferTaskRecord task,
        IBaiduTransferCoordinator coordinator,
        ILocalDirectoryLauncher directoryLauncher,
        IErrorPresentationService errorPresentation,
        Action? retrySubmitted = null)
    {
        Task = task;
        _coordinator = coordinator;
        _directoryLauncher = directoryLauncher;
        _errorPresentation = errorPresentation.Present(task.ErrorCategory, task.SafeError);
        _retrySubmitted = retrySubmitted;
        CancelCommand = new AsyncRelayCommand(CancelAsync, () => CanCancel);
        RetryCommand = new AsyncRelayCommand(RetryAsync, () => CanRetry);
        OpenDirectoryCommand = new AsyncRelayCommand(OpenDirectoryAsync, () => CanOpenDirectory);
    }

    public TransferTaskRecord Task { get; }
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
        _ => "已中断"
    };
    public string DetailText => Task.SafeError is null ? $"{ByteSize.Format(Task.TransferredBytes)} / {ByteSize.Format(Task.TotalBytes)}" : _errorPresentation.Summary;
    public string RecoveryText => Task.SafeError is null ? string.Empty : _errorPresentation.RecoveryAction;
    public string SpeedText => Task.BytesPerSecond <= 0 ? string.Empty : $"{ByteSize.Format((long)Task.BytesPerSecond)}/s";
    public double ProgressPercent => Task.TotalBytes <= 0 ? 0 : Math.Clamp(Task.TransferredBytes * 100d / Task.TotalBytes, 0, 100);
    public bool CanCancel => Task.Status is TransferTaskStatus.Queued or TransferTaskStatus.Running or TransferTaskStatus.WaitingForAuthentication;
    public bool CanRetry => Task.Status is TransferTaskStatus.Failed or TransferTaskStatus.Interrupted or TransferTaskStatus.WaitingForAuthentication;
    public bool CanOpenDirectory => Task.Direction == TransferDirection.Download && Task.Status == TransferTaskStatus.Completed;
    public IAsyncRelayCommand CancelCommand { get; }
    public IAsyncRelayCommand RetryCommand { get; }
    public IAsyncRelayCommand OpenDirectoryCommand { get; }

    private Task CancelAsync() => _coordinator.CancelAsync(Task.Id, CancellationToken.None);
    private async Task RetryAsync()
    {
        await _coordinator.RetryAsync(Task.Id, CancellationToken.None);
        _retrySubmitted?.Invoke();
    }
    private Task OpenDirectoryAsync() => _directoryLauncher.OpenContainingDirectoryAsync(Task.Target, CancellationToken.None);
}

/// <summary>
/// 传输中心只负责把 Coordinator 快照投影到界面，不拥有 worker 的生命周期。
/// 因而 Host 隐藏 Tool、销毁 View，或者重新创建 View 时，后台任务都不会被意外停止。
/// </summary>
public sealed partial class TransferCenterToolViewModel : ObservableObject, IDisposable
{
    private readonly IBaiduTransferCoordinator _coordinator;
    private readonly IUiDispatcher _dispatcher;
    private readonly ILocalDirectoryLauncher _directoryLauncher;
    private readonly IErrorPresentationService _errorPresentation;
    private readonly ObservableCollection<TransferTaskRowViewModel> _items = [];
    private IReadOnlyList<TransferTaskRecord> _snapshot;
    private bool _disposed;

    public TransferCenterToolViewModel(IBaiduTransferCoordinator coordinator, IUiDispatcher dispatcher, ILocalDirectoryLauncher directoryLauncher, IErrorPresentationService errorPresentation)
    {
        _coordinator = coordinator;
        _dispatcher = dispatcher;
        _directoryLauncher = directoryLauncher;
        _errorPresentation = errorPresentation;
        _snapshot = coordinator.Snapshot;
        Items = new ReadOnlyObservableCollection<TransferTaskRowViewModel>(_items);
        ShowActiveCommand = new RelayCommand(() => Filter = TransferTaskFilter.Active);
        ShowCompletedCommand = new RelayCommand(() => Filter = TransferTaskFilter.Completed);
        ShowFailedCommand = new RelayCommand(() => Filter = TransferTaskFilter.Failed);
        coordinator.Changed += OnCoordinatorChanged;
        RebuildProjection();
    }

    public ReadOnlyObservableCollection<TransferTaskRowViewModel> Items { get; }
    public IRelayCommand ShowActiveCommand { get; }
    public IRelayCommand ShowCompletedCommand { get; }
    public IRelayCommand ShowFailedCommand { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsEmpty))]
    [NotifyPropertyChangedFor(nameof(EmptyMessage))]
    private TransferTaskFilter _filter = TransferTaskFilter.Active;

    public bool IsEmpty => Items.Count == 0;
    public string EmptyMessage => Filter switch
    {
        TransferTaskFilter.Active => "当前没有活动任务",
        TransferTaskFilter.Completed => "还没有完成的任务",
        _ => "没有失败或中断的任务"
    };

    partial void OnFilterChanged(TransferTaskFilter value) => RebuildProjection();

    private void OnCoordinatorChanged(object? sender, IReadOnlyList<TransferTaskRecord> snapshot)
    {
        if (_disposed) return;
        // Coordinator 的事件来自后台 worker。界面集合只能在 UI 调度器内修改，
        // 同时先保存不可变快照，避免闭包读取下一次事件更新后的字段。
        _dispatcher.Post(() =>
        {
            if (_disposed) return;
            _snapshot = snapshot;
            RebuildProjection();
        });
    }

    private void RebuildProjection()
    {
        var filtered = _snapshot.Where(MatchesFilter).Select(task => new TransferTaskRowViewModel(
            task,
            _coordinator,
            _directoryLauncher,
            _errorPresentation,
            () => _dispatcher.Post(() =>
            {
                // 重试后任务立即从“失败”进入“活动”。同步切换筛选，避免任务从当前列表消失后
                // 被误认为按钮卡死；下载仍由 Coordinator 后台 worker 执行。
                if (!_disposed) Filter = TransferTaskFilter.Active;
            }))).ToArray();
        _items.Clear();
        foreach (var item in filtered) _items.Add(item);
        OnPropertyChanged(nameof(IsEmpty));
        OnPropertyChanged(nameof(EmptyMessage));
    }

    private bool MatchesFilter(TransferTaskRecord task) => Filter switch
    {
        TransferTaskFilter.Active => task.Status is TransferTaskStatus.Queued or TransferTaskStatus.Running
            or TransferTaskStatus.WaitingForAuthentication or TransferTaskStatus.Cancelling,
        TransferTaskFilter.Completed => task.Status == TransferTaskStatus.Completed,
        _ => task.Status is TransferTaskStatus.Failed or TransferTaskStatus.Interrupted
    };

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _coordinator.Changed -= OnCoordinatorChanged;
        // Tool 只是观察者。这里不能调用 Coordinator.StopAsync；后台生命周期只能由插件 Lifecycle 管理。
    }
}
