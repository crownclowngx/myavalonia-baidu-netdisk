using BaiduDiskPlugin.Domain.Transfers;

namespace BaiduDiskPlugin.Application.Transfers;

/// <summary>
/// 集中声明传输状态的合法边，Coordinator、Tool 和后续执行器不得各自猜测转换规则。
/// 这个显式状态机保持业务约束可审查，也避免用多个布尔值组合出互相矛盾的状态。
/// </summary>
internal static class TransferTaskStateMachine
{
    public static bool CanTransition(TransferTaskStatus current, TransferTaskStatus next) => (current, next) switch
    {
        (TransferTaskStatus.Queued, TransferTaskStatus.Running or TransferTaskStatus.Cancelling or TransferTaskStatus.WaitingForAuthentication) => true,
        (TransferTaskStatus.Running, TransferTaskStatus.Completed or TransferTaskStatus.Failed or TransferTaskStatus.Cancelling or TransferTaskStatus.WaitingForAuthentication or TransferTaskStatus.Interrupted) => true,
        (TransferTaskStatus.Cancelling, TransferTaskStatus.Interrupted or TransferTaskStatus.Failed) => true,
        (TransferTaskStatus.WaitingForAuthentication, TransferTaskStatus.Queued or TransferTaskStatus.Cancelling or TransferTaskStatus.Interrupted) => true,
        (TransferTaskStatus.Failed, TransferTaskStatus.Queued) => true,
        (TransferTaskStatus.Interrupted, TransferTaskStatus.Queued) => true,
        _ => false
    };

    public static void Ensure(TransferTaskStatus current, TransferTaskStatus next)
    {
        if (!CanTransition(current, next))
        {
            throw new InvalidOperationException($"非法传输状态转换：{current} → {next}。");
        }
    }
}
