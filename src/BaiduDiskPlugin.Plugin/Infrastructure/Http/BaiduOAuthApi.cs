using System.Text.Json.Serialization;
using BaiduDiskPlugin.Application.Common;
using BaiduDiskPlugin.Domain.Errors;
using BaiduDiskPlugin.Application.Authentication;
using BaiduDiskPlugin.Application.Ports;
using BaiduDiskPlugin.Domain.Accounts;
using Flurl.Http;

namespace BaiduDiskPlugin.Infrastructure.Http;

internal sealed class BaiduOAuthApi(BaiduFlurlClients clients, IClock clock) : BaiduApiAdapter, IBaiduOAuthApi
{
    public Task<DeviceCodeInfo> RequestDeviceCodeAsync(string appKey, CancellationToken cancellationToken) =>
        ExecuteAsync(async () =>
        {
            var dto = await clients.OAuth.Request("oauth/2.0/device/code")
                .SetQueryParams(new { client_id = appKey, response_type = "device_code", scope = "basic,netdisk" })
                .GetJsonAsync<DeviceCodeDto>(cancellationToken: cancellationToken);
            dto.EnsureSuccess();
            return new DeviceCodeInfo(
                dto.DeviceCode.Required("device_code"),
                dto.UserCode.Required("user_code"),
                new Uri(dto.VerificationUrl.Required("verification_url")),
                Uri.TryCreate(dto.QrCodeUrl, UriKind.Absolute, out var qr) ? qr : null,
                clock.UtcNow.AddSeconds(Math.Max(1, dto.ExpiresIn)),
                TimeSpan.FromSeconds(Math.Max(1, dto.Interval)));
        });

    public Task<TokenSet> ExchangeDeviceCodeAsync(string appKey, string secretKey, string deviceCode, CancellationToken cancellationToken) =>
        RequestTokenAsync(new
        {
            grant_type = "device_token",
            code = deviceCode,
            client_id = appKey,
            client_secret = secretKey
        }, cancellationToken);

    public Task<TokenSet> RefreshTokenAsync(string appKey, string secretKey, string refreshToken, CancellationToken cancellationToken) =>
        RequestTokenAsync(new
        {
            grant_type = "refresh_token",
            refresh_token = refreshToken,
            client_id = appKey,
            client_secret = secretKey
        }, cancellationToken);

    private Task<TokenSet> RequestTokenAsync(object query, CancellationToken cancellationToken) => ExecuteAsync(async () =>
    {
        var dto = await clients.OAuth.Request("oauth/2.0/token")
            .SetQueryParams(query)
            .GetJsonAsync<TokenDto>(cancellationToken: cancellationToken);
        if (dto.Error is not null)
        {
            throw new OAuthPollingException(dto.Error switch
            {
                "authorization_pending" => OAuthPollingState.Pending,
                "slow_down" => OAuthPollingState.SlowDown,
                "access_denied" => OAuthPollingState.Denied,
                "expired_token" => OAuthPollingState.Expired,
                _ => throw new BaiduApiException(BaiduErrorCategory.Authentication, "百度 OAuth 返回未知错误。")
            });
        }
        dto.EnsureSuccess();
        return new TokenSet(
            dto.AccessToken.Required("access_token"),
            dto.RefreshToken.Required("refresh_token"),
            clock.UtcNow.AddSeconds(Math.Max(1, dto.ExpiresIn)),
            dto.Scope ?? string.Empty);
    });

    private sealed class DeviceCodeDto : ErrorFieldsDto
    {
        [JsonPropertyName("device_code")] public string? DeviceCode { get; init; }
        [JsonPropertyName("user_code")] public string? UserCode { get; init; }
        [JsonPropertyName("verification_url")] public string? VerificationUrl { get; init; }
        [JsonPropertyName("qrcode_url")] public string? QrCodeUrl { get; init; }
        [JsonPropertyName("expires_in")] public int ExpiresIn { get; init; }
        [JsonPropertyName("interval")] public int Interval { get; init; }
    }

    private sealed class TokenDto : ErrorFieldsDto
    {
        [JsonPropertyName("access_token")] public string? AccessToken { get; init; }
        [JsonPropertyName("refresh_token")] public string? RefreshToken { get; init; }
        [JsonPropertyName("expires_in")] public int ExpiresIn { get; init; }
        [JsonPropertyName("scope")] public string? Scope { get; init; }
    }
}

internal static class RequiredDtoValue
{
    public static string Required(this string? value, string field) =>
        string.IsNullOrWhiteSpace(value)
            ? throw new BaiduApiException(BaiduErrorCategory.Unknown, $"百度服务响应缺少字段 {field}。")
            : value;
}
