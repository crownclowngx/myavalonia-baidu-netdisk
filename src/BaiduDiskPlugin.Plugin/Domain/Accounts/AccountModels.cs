namespace BaiduDiskPlugin.Domain.Accounts;

/// <summary>插件设置中可以明文保存的百度开放平台应用信息。</summary>
/// <remarks>
/// <c>RemoteRoot</c> 为 settings.json V1 兼容字段。G19 起正式产品始终将其归一化为 <c>/</c>，
/// 不再允许应用配置把“全部文件”缩小为 <c>/apps</c>。
/// </remarks>
public sealed record BaiduApplicationSettings(string AppKey, string RemoteRoot, bool RememberApplication)
{
    public bool IsConfigured => !string.IsNullOrWhiteSpace(AppKey) && !string.IsNullOrWhiteSpace(RemoteRoot);
}

/// <summary>当前账号对 UI 和应用服务公开的不可变快照。</summary>
public sealed record AccountSnapshot(
    string AccountId,
    string DisplayName,
    int VipType,
    long TotalBytes,
    long UsedBytes,
    long Generation,
    Uri? AvatarUri = null,
    long? ServerFreeBytes = null,
    bool HasExpiringQuota = false)
{
    public long FreeBytes => Math.Max(0, TotalBytes - UsedBytes);
}

/// <summary>OAuth 返回的敏感 Token 集合，只允许进入账号会话和专用凭据存储。</summary>
public sealed record TokenSet(string AccessToken, string RefreshToken, DateTimeOffset ExpiresAt, string Scope);

/// <summary>设备码登录一次会话所需的最小公开信息。</summary>
public sealed record DeviceCodeInfo(
    string DeviceCode,
    string UserCode,
    Uri VerificationUri,
    Uri? QrCodeUri,
    DateTimeOffset ExpiresAt,
    TimeSpan PollInterval);

public sealed record AccountInfo(string AccountId, string DisplayName, int VipType, Uri? AvatarUri = null);

public sealed record QuotaInfo(long TotalBytes, long UsedBytes, long? FreeBytes = null, bool HasExpiringQuota = false);
