using BaiduDiskPlugin.Application.Authentication;
using BaiduDiskPlugin.Application.Transfers;
using MyAvaloniaManagement.PluginSdk;

namespace BaiduDiskPlugin.Plugin;

/// <summary>百度网盘插件级资源的唯一初始化与关闭所有者。</summary>
internal sealed class BaiduDiskPluginLifecycle(
    IBaiduDiskDataPaths paths,
    ITransferTaskStore taskStore,
    IBaiduAccountSession accountSession,
    ITransferRuntimeLifecycle transferRuntime,
    BaiduDiskPluginReadiness readiness) : IPluginLifecycle
{
    private CancellationTokenSource? _backgroundCancellation;
    private Task _accountRestore = Task.CompletedTask;

    public async Task InitializeAsync(CancellationToken cancellationToken)
    {
        readiness.Set(BaiduDiskReadinessState.Initializing, "正在初始化百度网盘插件。");
        try
        {
            Directory.CreateDirectory(paths.DataDirectory);
            _ = await taskStore.LoadAsync(cancellationToken).ConfigureAwait(false);
            await accountSession.InitializeAsync(cancellationToken).ConfigureAwait(false);
            await transferRuntime.StartAsync(cancellationToken).ConfigureAwait(false);
            readiness.Set(BaiduDiskReadinessState.Ready, "百度网盘插件已就绪。");

            _backgroundCancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            // 恢复验证故意不 await：Host 可立即使用本地 UI，网络故障只影响账号状态。
            _accountRestore = accountSession.TryRestoreAccountAsync(_backgroundCancellation.Token);
        }
        catch
        {
            readiness.Set(BaiduDiskReadinessState.Faulted, "百度网盘插件初始化失败。");
            throw;
        }
    }

    public async Task ShutdownAsync(CancellationToken cancellationToken)
    {
        readiness.Set(BaiduDiskReadinessState.Stopping, "正在停止百度网盘插件。");
        _backgroundCancellation?.Cancel();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(10));
        Exception? firstFailure = null;
        try { await _accountRestore.WaitAsync(timeout.Token).ConfigureAwait(false); }
        catch (OperationCanceledException) when (_backgroundCancellation?.IsCancellationRequested == true) { }
        catch (Exception exception) { firstFailure = exception; }

        try { await transferRuntime.StopAsync(timeout.Token).ConfigureAwait(false); }
        catch (Exception exception) { firstFailure ??= exception; }

        _backgroundCancellation?.Dispose();
        _backgroundCancellation = null;
        readiness.Set(BaiduDiskReadinessState.Stopped, "百度网盘插件已停止。");
        if (firstFailure is not null) throw new InvalidOperationException("百度网盘插件关闭时发生错误。", firstFailure);
    }
}
