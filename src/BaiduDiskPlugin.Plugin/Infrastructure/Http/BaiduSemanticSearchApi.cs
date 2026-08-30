using System.Text.Json;
using System.Text.Json.Serialization;
using BaiduDiskPlugin.Application.Ports;
using BaiduDiskPlugin.Domain.RemoteFiles;
using Flurl.Http;

namespace BaiduDiskPlugin.Infrastructure.Http;

/// <summary>官方 `/xpan/unisearch` 的独立适配器。</summary>
/// <remarks>
/// 现行协议要求业务参数位于 query、body 为非空 JSON 对象。这里固定 scene=mcpserver、stream=0、
/// search_type=1，避免 UI 或应用服务自行拼接协议字符串。
/// </remarks>
internal sealed class BaiduSemanticSearchApi(BaiduFlurlClients clients) : BaiduApiAdapter, IBaiduSemanticSearchApi
{
    public Task<IReadOnlyList<SemanticSearchHit>> SearchAsync(
        string accessToken,
        long userId,
        RemotePath root,
        string query,
        RemoteFileCategory? category,
        int limit,
        CancellationToken cancellationToken) =>
        ExecuteAsync<IReadOnlyList<SemanticSearchHit>>(async () =>
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(query);
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(userId);
            ArgumentOutOfRangeException.ThrowIfLessThan(limit, 1);
            var request = clients.Pan.Request("xpan/unisearch")
                .SetQueryParams(new
                {
                    access_token = accessToken,
                    query,
                    scene = "mcpserver",
                    dirs = JsonSerializer.Serialize(new[] { new { uk = userId, path = root.Value } }),
                    num = limit,
                    stream = 0,
                    search_type = 1
                });
            if (category is not null)
                request.SetQueryParam("category", JsonSerializer.Serialize(new[] { (int)category.Value }));
            var response = await request.PostJsonAsync(new { }, cancellationToken: cancellationToken)
                .ReceiveJson<SemanticResponseDto>();
            BaiduApiErrorParser.ThrowIfError(response.ErrorNo, null, response.ErrorMessage);
            return (response.Data ?? [])
                .Where(group => group?.List is not null)
                .SelectMany(group => group!.List!)
                .Where(item => item is not null)
                .Select(item => ToHit(item!))
                .ToArray();
        });

    private static SemanticSearchHit ToHit(ItemDto item)
    {
        RemoteFileCategory? category = Enum.IsDefined(typeof(RemoteFileCategory), item.Category)
            ? (RemoteFileCategory)item.Category
            : null;
        var remoteItem = new RemoteItem(item.FileSystemId, new RemotePath(item.Path.Required("path")),
            item.FileName.Required("filename"), Math.Max(0, item.Size), item.IsDirectory == 1,
            DateTimeOffset.FromUnixTimeSeconds(Math.Max(0, item.ModifiedAt)), null);
        return new SemanticSearchHit(remoteItem, category, LimitText(item.Content), LimitText(item.Abstract),
            Uri.TryCreate(item.Thumbnail, UriKind.Absolute, out var thumbnail) ? thumbnail : null);
    }

    // 派生内容可能很长且属于用户数据；在基础设施边界限长，避免任何上层意外长期持有完整段落。
    private static string? LimitText(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var trimmed = value.Trim();
        return trimmed.Length <= 500 ? trimmed : trimmed[..500];
    }

    private sealed class SemanticResponseDto
    {
        [JsonPropertyName("error_no")] public int ErrorNo { get; init; }
        [JsonPropertyName("error_msg")] public string? ErrorMessage { get; init; }
        [JsonPropertyName("data")] public List<DataGroupDto?>? Data { get; init; }
    }

    private sealed class DataGroupDto
    {
        [JsonPropertyName("list")] public List<ItemDto?>? List { get; init; }
    }

    private sealed class ItemDto
    {
        [JsonPropertyName("fsid")] public long FileSystemId { get; init; }
        [JsonPropertyName("path")] public string? Path { get; init; }
        [JsonPropertyName("filename")] public string? FileName { get; init; }
        [JsonPropertyName("size")] public long Size { get; init; }
        [JsonPropertyName("isdir")] public int IsDirectory { get; init; }
        [JsonPropertyName("server_mtime")] public long ModifiedAt { get; init; }
        [JsonPropertyName("category")] public int Category { get; init; }
        [JsonPropertyName("content")] public string? Content { get; init; }
        [JsonPropertyName("abstract")] public string? Abstract { get; init; }
        [JsonPropertyName("thumbnail")] public string? Thumbnail { get; init; }
    }
}
