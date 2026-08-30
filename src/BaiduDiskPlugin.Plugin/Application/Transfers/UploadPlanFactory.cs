using BaiduDiskPlugin.Domain.Accounts;
using BaiduDiskPlugin.Domain.Transfers;

namespace BaiduDiskPlugin.Application.Transfers;

public interface IUploadPlanFactory
{
    UploadPlan Create(AccountSnapshot account, long fileSize);
}

/// <summary>只负责把会员事实转换成上传分片边界，不读取文件也不访问网络。</summary>
internal sealed class UploadPlanFactory : IUploadPlanFactory
{
    private const int MiB = 1024 * 1024;
    private const long GiB = 1024L * 1024 * 1024;

    public UploadPlan Create(AccountSnapshot account, long fileSize)
    {
        ArgumentNullException.ThrowIfNull(account);
        if (fileSize < 0) throw new ArgumentOutOfRangeException(nameof(fileSize));

        // 百度当前 vip_type 中 2 表示超级会员、1 表示普通会员；未知值按普通账号保守处理。
        var plan = account.VipType switch
        {
            2 => new UploadPlan(32 * MiB, 20 * GiB, 1024),
            1 => new UploadPlan(16 * MiB, 10 * GiB, 1024),
            _ => new UploadPlan(4 * MiB, 4 * GiB, 1024)
        };
        if (fileSize > plan.MaximumFileSize)
            throw new InvalidOperationException($"当前账号单文件上传上限为 {plan.MaximumFileSize / GiB} GiB。");
        var partCount = Math.Max(1L, (fileSize + plan.PartSize - 1) / plan.PartSize);
        if (partCount > plan.MaximumParts)
            throw new InvalidOperationException($"上传分片数不能超过 {plan.MaximumParts}。");
        return plan;
    }
}
