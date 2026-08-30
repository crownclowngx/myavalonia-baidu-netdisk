using System.Text.Json.Serialization;
using BaiduDiskPlugin.Application.Ports;
using BaiduDiskPlugin.Domain.Accounts;
using BaiduDiskPlugin.Domain.RemoteFiles;
using Flurl.Http;

namespace BaiduDiskPlugin.Infrastructure.Http;

internal sealed class BaiduAccountApi(BaiduFlurlClients clients) : BaiduApiAdapter, IBaiduAccountApi
{
    public Task<AccountInfo> GetAccountAsync(string accessToken, CancellationToken cancellationToken) => ExecuteAsync(async () =>
    {
        var dto = await clients.Pan.Request("rest/2.0/xpan/nas")
            .SetQueryParams(new { method = "uinfo", access_token = accessToken })
            .GetJsonAsync<AccountDto>(cancellationToken: cancellationToken);
        dto.EnsureSuccess();
        var avatar = Uri.TryCreate(dto.AvatarUrl, UriKind.Absolute, out var parsedAvatar) ? parsedAvatar : null;
        return new AccountInfo(dto.UserId.ToString(System.Globalization.CultureInfo.InvariantCulture), dto.BaiduName ?? "百度用户", dto.VipType, avatar);
    });

    public Task<QuotaInfo> GetQuotaAsync(string accessToken, CancellationToken cancellationToken) => ExecuteAsync(async () =>
    {
        var dto = await clients.Pan.Request("api/quota")
            .SetQueryParams(new { checkfree = 1, checkexpire = 1, access_token = accessToken })
            .GetJsonAsync<QuotaDto>(cancellationToken: cancellationToken);
        dto.EnsureSuccess();
        return new QuotaInfo(Math.Max(0, dto.Total), Math.Max(0, dto.Used), dto.Free >= 0 ? dto.Free : null, HasExpiry(dto.Expire));
    });

    private sealed class AccountDto : ErrorFieldsDto
    {
        [JsonPropertyName("uk")] public long UserId { get; init; }
        [JsonPropertyName("baidu_name")] public string? BaiduName { get; init; }
        [JsonPropertyName("vip_type")] public int VipType { get; init; }
        [JsonPropertyName("avatar_url")] public string? AvatarUrl { get; init; }
    }

    private sealed class QuotaDto : ErrorFieldsDto
    {
        [JsonPropertyName("total")] public long Total { get; init; }
        [JsonPropertyName("used")] public long Used { get; init; }
        [JsonPropertyName("free")] public long Free { get; init; } = -1;
        [JsonPropertyName("expire")] public System.Text.Json.JsonElement Expire { get; init; }
    }

    private static bool HasExpiry(System.Text.Json.JsonElement value) => value.ValueKind switch
    {
        System.Text.Json.JsonValueKind.Array => value.GetArrayLength() > 0,
        System.Text.Json.JsonValueKind.Object => value.EnumerateObject().Any(),
        System.Text.Json.JsonValueKind.Number => value.TryGetInt64(out var number) && number > 0,
        _ => false
    };
}

internal sealed class BaiduRemoteFileApi(BaiduFlurlClients clients) : BaiduApiAdapter, IBaiduRemoteFileApi
{
    public Task<RemotePage> ListAsync(string accessToken, RemotePath path, int start, int limit, RemoteSortField sort, bool descending, CancellationToken cancellationToken) =>
        ExecuteAsync(async () =>
        {
            ArgumentOutOfRangeException.ThrowIfNegative(start);
            ArgumentOutOfRangeException.ThrowIfLessThan(limit, 1);
            var dto = await clients.Pan.Request("rest/2.0/xpan/file")
                .SetQueryParams(new
                {
                    method = "list",
                    access_token = accessToken,
                    dir = path.Value,
                    start,
                    limit,
                    order = sort.ToString().ToLowerInvariant(),
                    desc = descending ? 1 : 0,
                    web = 0
                })
                .GetJsonAsync<ListDto>(cancellationToken: cancellationToken);
            dto.EnsureSuccess();
            var items = (dto.List ?? [])
                .Select(item => new RemoteItem(
                    item.FileSystemId,
                    new RemotePath(item.Path.Required("path")),
                    item.FileName.Required("server_filename"),
                    Math.Max(0, item.Size),
                    item.IsDirectory == 1,
                    DateTimeOffset.FromUnixTimeSeconds(Math.Max(0, item.ModifiedAt)),
                    string.IsNullOrWhiteSpace(item.Md5) ? null : item.Md5))
                .ToArray();
            return new RemotePage(items, start, limit, items.Length >= limit);
        });

    private sealed class ListDto : ErrorFieldsDto
    {
        [JsonPropertyName("list")] public List<ItemDto>? List { get; init; }
    }

    private sealed class ItemDto
    {
        [JsonPropertyName("fs_id")] public long FileSystemId { get; init; }
        [JsonPropertyName("path")] public string? Path { get; init; }
        [JsonPropertyName("server_filename")] public string? FileName { get; init; }
        [JsonPropertyName("size")] public long Size { get; init; }
        [JsonPropertyName("isdir")] public int IsDirectory { get; init; }
        [JsonPropertyName("server_mtime")] public long ModifiedAt { get; init; }
        [JsonPropertyName("md5")] public string? Md5 { get; init; }
    }
}
