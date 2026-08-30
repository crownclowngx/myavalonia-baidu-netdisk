using System.Text.Json.Serialization;
using BaiduDiskPlugin.Application.Ports;
using BaiduDiskPlugin.Domain.RemoteFiles;
using Flurl.Http;

namespace BaiduDiskPlugin.Infrastructure.Http;

/// <summary>百度关键词搜索与递归列表的窄 HTTP 适配器。</summary>
/// <remarks>
/// 业务层传入的路径和关键字始终是未编码值，由 Flurl 在 query 边界编码一次。listall 的下一页
/// 位置来自响应 cursor，不能由客户端用“当前页 + limit”猜测。
/// </remarks>
internal sealed class BaiduFileSearchApi(BaiduFlurlClients clients) : BaiduApiAdapter, IBaiduFileSearchApi
{
    public Task<RemoteSearchPage> SearchAsync(
        string accessToken,
        RemotePath directory,
        string keyword,
        bool recursive,
        RemoteFileCategory? category,
        int page,
        int limit,
        CancellationToken cancellationToken) =>
        ExecuteAsync(async () =>
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(keyword);
            ArgumentOutOfRangeException.ThrowIfLessThan(page, 1);
            ArgumentOutOfRangeException.ThrowIfLessThan(limit, 1);
            var request = clients.Pan.Request("rest/2.0/xpan/file")
                .SetQueryParams(new
                {
                    method = "search",
                    access_token = accessToken,
                    key = keyword,
                    dir = directory.Value,
                    recursion = recursive ? 1 : 0,
                    page,
                    num = limit,
                    web = 1
                });
            if (category is not null) request.SetQueryParam("category", (int)category.Value);
            var response = await request.GetJsonAsync<SearchResponseDto>(cancellationToken: cancellationToken);
            response.EnsureSuccess();
            var items = (response.List ?? []).Select(ToItem).ToArray();
            return new RemoteSearchPage(items, page, limit, response.HasMore == 1 || items.Length >= limit);
        });

    public Task<RemoteListAllPage> ListAllAsync(
        string accessToken,
        RemotePath root,
        long cursor,
        int limit,
        DateTimeOffset? createdAfter,
        DateTimeOffset? modifiedAfter,
        CancellationToken cancellationToken) =>
        ExecuteAsync(async () =>
        {
            ArgumentOutOfRangeException.ThrowIfNegative(cursor);
            ArgumentOutOfRangeException.ThrowIfLessThan(limit, 1);
            var request = clients.Pan.Request("rest/2.0/xpan/multimedia")
                .SetQueryParams(new
                {
                    method = "listall",
                    access_token = accessToken,
                    path = root.Value,
                    recursion = 1,
                    start = cursor,
                    limit,
                    order = "time",
                    desc = 1,
                    web = 1
                });
            if (createdAfter is not null) request.SetQueryParam("ctime", createdAfter.Value.ToUnixTimeSeconds());
            if (modifiedAfter is not null) request.SetQueryParam("mtime", modifiedAfter.Value.ToUnixTimeSeconds());
            var response = await request.GetJsonAsync<ListAllResponseDto>(cancellationToken: cancellationToken);
            response.EnsureSuccess();
            var items = (response.List ?? []).Select(ToItem).ToArray();
            var hasMore = response.HasMore == 1;
            if (hasMore && response.Cursor <= cursor)
                throw new InvalidOperationException("百度递归列表返回了无效的下一页游标。");
            return new RemoteListAllPage(items, response.Cursor, hasMore);
        });

    private static RemoteItem ToItem(ItemDto item) => new(
        item.FileSystemId,
        new RemotePath(item.Path.Required("path")),
        item.FileName.Required("server_filename"),
        Math.Max(0, item.Size),
        item.IsDirectory == 1,
        DateTimeOffset.FromUnixTimeSeconds(Math.Max(0, item.ModifiedAt)),
        string.IsNullOrWhiteSpace(item.Md5) ? null : item.Md5);

    private sealed class SearchResponseDto : ErrorFieldsDto
    {
        [JsonPropertyName("list")] public List<ItemDto>? List { get; init; }
        [JsonPropertyName("has_more")] public int HasMore { get; init; }
    }

    private sealed class ListAllResponseDto : ErrorFieldsDto
    {
        [JsonPropertyName("list")] public List<ItemDto>? List { get; init; }
        [JsonPropertyName("cursor")] public long Cursor { get; init; }
        [JsonPropertyName("has_more")] public int HasMore { get; init; }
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
