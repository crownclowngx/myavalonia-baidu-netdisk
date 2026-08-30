using System.Net;
using System.Text.Json;
using System.Text.Json.Serialization;
using BaiduDiskPlugin.Application.Common;
using BaiduDiskPlugin.Domain.Errors;
using BaiduDiskPlugin.Application.Authentication;
using Flurl.Http;
using Flurl.Http.Configuration;

namespace BaiduDiskPlugin.Infrastructure.Http;

internal sealed record BaiduHttpEndpoints(string OAuthBase, string PanBase, string PcsBase)
{
    public static BaiduHttpEndpoints Production { get; } = new(
        "https://openapi.baidu.com",
        "https://pan.baidu.com",
        "https://d.pcs.baidu.com");
}

/// <summary>集中拥有命名 Flurl Client，禁止各适配器私自创建 HttpClient。</summary>
internal sealed class BaiduFlurlClients
{
    public BaiduFlurlClients(IFlurlClientCache cache, BaiduHttpEndpoints endpoints)
    {
        ArgumentNullException.ThrowIfNull(cache);
        ArgumentNullException.ThrowIfNull(endpoints);
        OAuth = cache.GetOrAdd("baidu-oauth", endpoints.OAuthBase);
        Pan = cache.GetOrAdd("baidu-pan", endpoints.PanBase);
        Pcs = cache.GetOrAdd("baidu-pcs", endpoints.PcsBase);
    }

    public IFlurlClient OAuth { get; }
    public IFlurlClient Pan { get; }
    public IFlurlClient Pcs { get; }
}

internal static class BaiduApiErrorParser
{
    private static readonly string[] SensitiveNames =
    [
        "access_token", "refresh_token", "client_secret", "secretkey", "device_code",
        "user_code", "dlink"
    ];

    public static void ThrowIfError(int? errno, string? oauthError, string? message = null)
    {
        var code = errno.GetValueOrDefault();
        if (string.IsNullOrWhiteSpace(oauthError) && code == 0)
        {
            return;
        }

        throw new BaiduApiException(
            Map(code, oauthError),
            SafeSummary(code, oauthError, message),
            errno);
    }

    public static async Task<Exception> FromHttpAsync(FlurlHttpException exception)
    {
        var status = exception.StatusCode;
        string? body = null;
        try
        {
            body = await exception.GetResponseStringAsync().ConfigureAwait(false);
        }
        catch
        {
            // 读取错误正文失败时必须继续返回保守摘要，不能把 Flurl 原始异常消息向上泄漏。
        }

        var oauthError = TryReadString(body, "error");
        var polling = MapPolling(oauthError);
        if (polling.HasValue)
        {
            return new OAuthPollingException(polling.Value);
        }

        var errno = TryReadCode(body);
        var category = errno.HasValue
            ? Map(errno.Value, null)
            : status switch
            {
                (int)HttpStatusCode.Unauthorized => BaiduErrorCategory.Authentication,
                (int)HttpStatusCode.Forbidden => BaiduErrorCategory.Permission,
                (int)HttpStatusCode.NotFound => BaiduErrorCategory.NotFound,
                429 => BaiduErrorCategory.RateLimited,
                >= 500 => BaiduErrorCategory.TransientNetwork,
                _ => BaiduErrorCategory.Unknown
            };

        // FlurlHttpException 的 Message/ToString 会包含完整 URL；把它作为 InnerException 同样会在
        // 上层记录异常时泄漏 access_token 或 dlink，因此这里只保留稳定分类、状态码和业务码。
        return new BaiduApiException(category, $"百度服务请求失败（HTTP {status?.ToString() ?? "未知"}）。", errno);
    }

    /// <summary>
    /// 为已显式读取状态码的流式请求创建不包含 URL、Token、dlink 或响应正文的安全异常。
    /// </summary>
    public static BaiduApiException FromHttpStatus(int status)
    {
        var category = status switch
        {
            (int)HttpStatusCode.Unauthorized => BaiduErrorCategory.Authentication,
            (int)HttpStatusCode.Forbidden => BaiduErrorCategory.Permission,
            (int)HttpStatusCode.NotFound => BaiduErrorCategory.NotFound,
            429 => BaiduErrorCategory.RateLimited,
            >= 500 => BaiduErrorCategory.TransientNetwork,
            _ => BaiduErrorCategory.Unknown
        };
        return new BaiduApiException(category, $"百度服务请求失败（HTTP {status}）。");
    }

    public static string Redact(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return string.Empty;
        }

        var result = text;
        foreach (var name in SensitiveNames)
        {
            result = System.Text.RegularExpressions.Regex.Replace(
                result,
                $"(?i)({System.Text.RegularExpressions.Regex.Escape(name)}(?:=|%3D|\\\"\\s*:\\s*\\\"))[^&\\\"\\s]+",
                "$1***");
        }

        return result;
    }

    private static int? TryReadCode(string? body)
    {
        if (string.IsNullOrWhiteSpace(body)) return null;
        try
        {
            using var document = JsonDocument.Parse(body);
            foreach (var name in new[] { "errno", "error_code", "error_no" })
            {
                if (document.RootElement.TryGetProperty(name, out var property) && property.TryGetInt32(out var code))
                {
                    return code;
                }
            }
        }
        catch (JsonException)
        {
            // 非 JSON 错误页不参与解析，也绝不直接进入异常文本。
        }

        return null;
    }

    private static string? TryReadString(string? body, string name)
    {
        if (string.IsNullOrWhiteSpace(body)) return null;
        try
        {
            using var document = JsonDocument.Parse(body);
            return document.RootElement.TryGetProperty(name, out var property) ? property.GetString() : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static OAuthPollingState? MapPolling(string? error) => error switch
    {
        "authorization_pending" => OAuthPollingState.Pending,
        "slow_down" => OAuthPollingState.SlowDown,
        "access_denied" => OAuthPollingState.Denied,
        "expired_token" => OAuthPollingState.Expired,
        _ => null
    };

    private static BaiduErrorCategory Map(int code, string? oauthError) => (code, oauthError) switch
    {
        (-6, _) or (_, "invalid_grant") or (_, "invalid_client") => BaiduErrorCategory.Authentication,
        (-7, _) or (2, _) => BaiduErrorCategory.Validation,
        (-8, _) => BaiduErrorCategory.Conflict,
        (-9, _) => BaiduErrorCategory.NotFound,
        (-10, _) => BaiduErrorCategory.Quota,
        (20012, _) or (31034, _) or (_, "slow_down") => BaiduErrorCategory.RateLimited,
        (20011, _) => BaiduErrorCategory.Quota,
        (20013, _) => BaiduErrorCategory.Permission,
        (_, "access_denied") => BaiduErrorCategory.Permission,
        _ => BaiduErrorCategory.Unknown
    };

    private static string SafeSummary(int code, string? oauthError, string? message)
    {
        var reason = !string.IsNullOrWhiteSpace(oauthError) ? oauthError : code.ToString(System.Globalization.CultureInfo.InvariantCulture);
        var safeMessage = Redact(message);
        return string.IsNullOrWhiteSpace(safeMessage)
            ? $"百度服务返回业务错误（{reason}）。"
            : $"百度服务返回业务错误（{reason}）：{safeMessage}";
    }
}

internal abstract class BaiduApiAdapter
{
    protected static async Task<T> ExecuteAsync<T>(Func<Task<T>> action)
    {
        try
        {
            return await action().ConfigureAwait(false);
        }
        catch (BaiduApiException)
        {
            throw;
        }
        catch (FlurlHttpException exception)
        {
            throw await BaiduApiErrorParser.FromHttpAsync(exception).ConfigureAwait(false);
        }
    }
}

internal class ErrorFieldsDto
{
    [JsonPropertyName("errno")]
    public int? Errno { get; init; }

    [JsonPropertyName("error")]
    public string? Error { get; init; }

    [JsonPropertyName("error_description")]
    public string? ErrorDescription { get; init; }

    [JsonPropertyName("errmsg")]
    public string? ErrorMessage { get; init; }

    public void EnsureSuccess() => BaiduApiErrorParser.ThrowIfError(Errno, Error, ErrorDescription ?? ErrorMessage);
}
