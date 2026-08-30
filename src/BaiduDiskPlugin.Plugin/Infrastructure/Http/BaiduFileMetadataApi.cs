using System.Text.Json;
using System.Text.Json.Serialization;
using BaiduDiskPlugin.Application.Ports;
using BaiduDiskPlugin.Domain.RemoteFiles;
using Flurl.Http;

namespace BaiduDiskPlugin.Infrastructure.Http;

internal sealed class BaiduFileMetadataApi(BaiduFlurlClients clients) : BaiduApiAdapter, IBaiduFileMetadataApi
{
    public Task<IReadOnlyList<RemoteFileDetails>> GetDetailsAsync(string accessToken, IReadOnlyList<long> fileSystemIds, CancellationToken cancellationToken) =>
        ExecuteAsync<IReadOnlyList<RemoteFileDetails>>(async () =>
        {
            ArgumentNullException.ThrowIfNull(fileSystemIds);
            if (fileSystemIds.Count is < 1 or > 100) throw new ArgumentOutOfRangeException(nameof(fileSystemIds), "文件详情一次只允许 1–100 个 fsid。");
            var response = await clients.Pan.Request("rest/2.0/xpan/multimedia")
                .SetQueryParams(new
                {
                    method = "filemetas", access_token = accessToken,
                    fsids = JsonSerializer.Serialize(fileSystemIds), thumb = 1, extra = 1, needmedia = 1, dlink = 0
                })
                .GetJsonAsync<MetadataDto>(cancellationToken: cancellationToken);
            response.EnsureSuccess();
            return (response.List ?? []).Select(ToDetails).ToArray();
        });

    public Task<RemotePage> ListCategoryAsync(string accessToken, RemotePath root, RemoteFileCategory category, string? extension, int start, int limit, CancellationToken cancellationToken) =>
        ExecuteAsync(async () =>
        {
            ArgumentOutOfRangeException.ThrowIfNegative(start);
            ArgumentOutOfRangeException.ThrowIfLessThan(limit, 1);
            var response = await clients.Pan.Request("rest/2.0/xpan/multimedia")
                .SetQueryParams(new
                {
                    method = "categorylist", access_token = accessToken, category = (int)category,
                    parent_path = root.Value, recursion = 1, ext = extension, start, limit, order = "time", desc = 1
                })
                .GetJsonAsync<MetadataDto>(cancellationToken: cancellationToken);
            response.EnsureSuccess();
            var items = (response.List ?? []).Select(ToItem).ToArray();
            return new RemotePage(items, start, limit, items.Length >= limit);
        });

    public Task<RemoteCategoryCounts> GetCategoryCountsAsync(string accessToken, RemotePath root, CancellationToken cancellationToken) =>
        ExecuteAsync(async () =>
        {
            var response = await clients.Pan.Request("api/categoryinfo")
                .SetQueryParams(new { access_token = accessToken, parent_path = root.Value, recursion = 1 })
                .GetJsonAsync<CategoryCountsDto>(cancellationToken: cancellationToken);
            response.EnsureSuccess();
            var values = Enum.GetValues<RemoteFileCategory>().ToDictionary(category => category, _ => 0L);
            foreach (var item in response.Info ?? [])
                if (Enum.IsDefined(typeof(RemoteFileCategory), item.Category)) values[(RemoteFileCategory)item.Category] = Math.Max(0, item.Count);
            return new RemoteCategoryCounts(values);
        });

    private static RemoteFileDetails ToDetails(ItemDto item)
    {
        var thumbnail = item.Thumbs?.Values
            .Select(value => Uri.TryCreate(value, UriKind.Absolute, out var uri) ? uri : null)
            .FirstOrDefault(value => value is not null);
        RemoteFileCategory? category = Enum.IsDefined(typeof(RemoteFileCategory), item.Category)
            ? (RemoteFileCategory)item.Category
            : null;
        return new RemoteFileDetails(item.FileSystemId, new RemotePath(item.Path.Required("path")), item.FileName.Required("server_filename"),
            Math.Max(0, item.Size), item.IsDirectory == 1,
            DateTimeOffset.FromUnixTimeSeconds(Math.Max(0, item.CreatedAt)), DateTimeOffset.FromUnixTimeSeconds(Math.Max(0, item.ModifiedAt)),
            string.IsNullOrWhiteSpace(item.Md5) ? null : item.Md5, category,
            item.Width > 0 ? item.Width : null, item.Height > 0 ? item.Height : null,
            item.Duration > 0 ? item.Duration : null, thumbnail);
    }

    private static RemoteItem ToItem(ItemDto item) => new(item.FileSystemId, new RemotePath(item.Path.Required("path")),
        item.FileName.Required("server_filename"), Math.Max(0, item.Size), item.IsDirectory == 1,
        DateTimeOffset.FromUnixTimeSeconds(Math.Max(0, item.ModifiedAt)), string.IsNullOrWhiteSpace(item.Md5) ? null : item.Md5);

    private sealed class MetadataDto : ErrorFieldsDto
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
        [JsonPropertyName("server_ctime")] public long CreatedAt { get; init; }
        [JsonPropertyName("server_mtime")] public long ModifiedAt { get; init; }
        [JsonPropertyName("md5")] public string? Md5 { get; init; }
        [JsonPropertyName("category")] public int Category { get; init; }
        [JsonPropertyName("width")] public int Width { get; init; }
        [JsonPropertyName("height")] public int Height { get; init; }
        [JsonPropertyName("duration")] public long Duration { get; init; }
        [JsonPropertyName("thumbs")] public Dictionary<string, string>? Thumbs { get; init; }
    }
    private sealed class CategoryCountsDto : ErrorFieldsDto
    {
        [JsonPropertyName("info")] public List<CategoryCountItemDto>? Info { get; init; }
    }
    private sealed class CategoryCountItemDto
    {
        [JsonPropertyName("category")] public int Category { get; init; }
        [JsonPropertyName("count")] public long Count { get; init; }
    }
}
