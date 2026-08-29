using BaiduDiskPlugin.Application.Common;
using BaiduDiskPlugin.Domain.Errors;
using BaiduDiskPlugin.Application.Ports;
using BaiduDiskPlugin.Domain.Accounts;

namespace BaiduDiskPlugin.Application.Authentication;

internal sealed class DeviceAuthorizationService(
    IBaiduOAuthApi oauthApi,
    IBaiduAccountSession accountSession,
    IClock clock,
    IDelay delay) : IDeviceAuthorizationService
{
    public Task<DeviceCodeInfo> BeginAsync(string appKey, CancellationToken cancellationToken) =>
        oauthApi.RequestDeviceCodeAsync(appKey, cancellationToken);

    public async Task<TokenSet> PollAsync(
        BaiduApplicationSettings settings,
        string secretKey,
        CredentialPersistenceMode mode,
        DeviceCodeInfo deviceCode,
        IProgress<DeviceAuthorizationProgress>? progress,
        CancellationToken cancellationToken)
    {
        await accountSession.ConfigureAsync(settings, secretKey, mode, cancellationToken).ConfigureAwait(false);
        var interval = deviceCode.PollInterval;
        while (clock.UtcNow < deviceCode.ExpiresAt)
        {
            cancellationToken.ThrowIfCancellationRequested();
            progress?.Report(new DeviceAuthorizationProgress(
                DeviceAuthorizationState.WaitingForUser,
                deviceCode.ExpiresAt - clock.UtcNow,
                "等待用户在百度授权页面确认。"));
            try
            {
                var tokens = await oauthApi.ExchangeDeviceCodeAsync(
                    settings.AppKey,
                    secretKey,
                    deviceCode.DeviceCode,
                    cancellationToken).ConfigureAwait(false);
                await accountSession.AcceptTokensAsync(tokens, cancellationToken).ConfigureAwait(false);
                progress?.Report(new DeviceAuthorizationProgress(DeviceAuthorizationState.Authorized, TimeSpan.Zero, "登录成功。"));
                return tokens;
            }
            catch (OAuthPollingException exception) when (exception.State is OAuthPollingState.Pending or OAuthPollingState.SlowDown)
            {
                if (exception.State == OAuthPollingState.SlowDown) interval += TimeSpan.FromSeconds(5);
                await delay.WaitAsync(interval, cancellationToken).ConfigureAwait(false);
            }
            catch (OAuthPollingException exception) when (exception.State == OAuthPollingState.Denied)
            {
                progress?.Report(new DeviceAuthorizationProgress(DeviceAuthorizationState.Denied, TimeSpan.Zero, "用户拒绝了授权。"));
                throw new BaiduApiException(BaiduErrorCategory.Permission, "用户拒绝了百度网盘授权。");
            }
            catch (OAuthPollingException exception) when (exception.State == OAuthPollingState.Expired)
            {
                break;
            }
        }

        progress?.Report(new DeviceAuthorizationProgress(DeviceAuthorizationState.Expired, TimeSpan.Zero, "授权码已过期。"));
        throw new BaiduApiException(BaiduErrorCategory.Authentication, "百度授权码已过期，请重新获取。");
    }
}
