using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Serialization;
using BaiduDiskPlugin.Application.Ports;
using BaiduDiskPlugin.Domain.RemoteFiles;
using BaiduDiskPlugin.Domain.Transfers;
using BaiduDiskPlugin.Domain.Errors;
using Flurl.Http;

namespace BaiduDiskPlugin.Infrastructure.Http;

internal sealed class BaiduUploadApi(BaiduFlurlClients clients) : BaiduApiAdapter, IBaiduUploadApi
{
    public Task<UploadPrecreateResult> PrecreateAsync(string accessToken, RemotePath path, long size, IReadOnlyList<string> blockMd5, CancellationToken cancellationToken) =>
        ExecuteAsync(async () =>
        {
            var response = await clients.Pan.Request("rest/2.0/xpan/file")
                .SetQueryParams(new { method = "precreate", access_token = accessToken })
                .PostUrlEncodedAsync(new
                {
                    path = path.Value,
                    size,
                    isdir = 0,
                    autoinit = 1,
                    rtype = 3,
                    block_list = JsonSerializer.Serialize(blockMd5)
                }, cancellationToken: cancellationToken)
                .ReceiveJson<PrecreateDto>();
            response.EnsureSuccess();
            return new UploadPrecreateResult(
                response.UploadId ?? string.Empty,
                response.BlockList ?? [],
                response.ReturnType == 2);
        });

    public Task<UploadSliceResult> UploadSliceAsync(string accessToken, RemotePath path, string uploadId, int partIndex, Stream content, long contentLength, CancellationToken cancellationToken) =>
        ExecuteAsync(async () =>
        {
            var streamContent = new StreamContent(content);
            streamContent.Headers.ContentLength = contentLength;
            streamContent.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
            var multipart = new MultipartFormDataContent();
            multipart.Add(streamContent, "file", "slice.bin");
            var response = await clients.Pcs.Request("rest/2.0/pcs/superfile2")
                .SetQueryParams(new
                {
                    method = "upload",
                    access_token = accessToken,
                    type = "tmpfile",
                    path = path.Value,
                    uploadid = uploadId,
                    partseq = partIndex
                })
                .PostAsync(multipart, cancellationToken: cancellationToken)
                .ReceiveJson<SliceDto>();
            response.EnsureSuccess();
            return new UploadSliceResult(response.Md5.Required("md5"));
        });

    public Task<UploadedFile> CreateAsync(string accessToken, RemotePath path, long size, string uploadId, IReadOnlyList<string> blockMd5, CancellationToken cancellationToken) =>
        ExecuteAsync(async () =>
        {
            var response = await clients.Pan.Request("rest/2.0/xpan/file")
                .SetQueryParams(new { method = "create", access_token = accessToken })
                .PostUrlEncodedAsync(new
                {
                    path = path.Value,
                    size,
                    isdir = 0,
                    rtype = 3,
                    uploadid = uploadId,
                    block_list = JsonSerializer.Serialize(blockMd5)
                }, cancellationToken: cancellationToken)
                .ReceiveJson<CreateDto>();
            response.EnsureSuccess();
            return new UploadedFile(
                response.FileSystemId,
                new RemotePath(response.Path ?? path.Value),
                Math.Max(0, response.Size),
                response.Md5);
        });

    private sealed class PrecreateDto : ErrorFieldsDto
    {
        [JsonPropertyName("uploadid")] public string? UploadId { get; init; }
        [JsonPropertyName("block_list")] public List<int>? BlockList { get; init; }
        [JsonPropertyName("return_type")] public int ReturnType { get; init; }
    }

    private sealed class SliceDto : ErrorFieldsDto
    {
        [JsonPropertyName("md5")] public string? Md5 { get; init; }
    }

    private sealed class CreateDto : ErrorFieldsDto
    {
        [JsonPropertyName("fs_id")] public long FileSystemId { get; init; }
        [JsonPropertyName("path")] public string? Path { get; init; }
        [JsonPropertyName("size")] public long Size { get; init; }
        [JsonPropertyName("md5")] public string? Md5 { get; init; }
    }
}

internal sealed class BaiduDownloadApi(BaiduFlurlClients clients) : BaiduApiAdapter, IBaiduDownloadApi
{
    public Task<DownloadMetadata> GetMetadataAsync(string accessToken, long fileSystemId, CancellationToken cancellationToken) =>
        ExecuteAsync(async () =>
        {
            var dto = await clients.Pan.Request("rest/2.0/xpan/multimedia")
                .SetQueryParams(new
                {
                    method = "filemetas",
                    access_token = accessToken,
                    fsids = JsonSerializer.Serialize(new[] { fileSystemId }),
                    dlink = 1
                })
                .GetJsonAsync<MetadataDto>(cancellationToken: cancellationToken);
            dto.EnsureSuccess();
            var item = dto.List?.SingleOrDefault()
                ?? throw new Application.Common.BaiduApiException(BaiduErrorCategory.NotFound, "百度服务未返回下载文件信息。");
            return new DownloadMetadata(
                item.FileSystemId,
                item.FileName.Required("server_filename"),
                Math.Max(0, item.Size),
                item.Md5,
                new Uri(item.Dlink.Required("dlink")));
        });

    public Task<Stream> OpenReadAsync(string accessToken, Uri downloadUri, CancellationToken cancellationToken) =>
        ExecuteAsync(() => downloadUri.AbsoluteUri
            .WithHeader("User-Agent", "pan.baidu.com")
            .SetQueryParam("access_token", accessToken)
            .GetStreamAsync(HttpCompletionOption.ResponseHeadersRead, cancellationToken));

    private sealed class MetadataDto : ErrorFieldsDto
    {
        [JsonPropertyName("list")] public List<MetadataItemDto>? List { get; init; }
    }

    private sealed class MetadataItemDto
    {
        [JsonPropertyName("fs_id")] public long FileSystemId { get; init; }
        [JsonPropertyName("server_filename")] public string? FileName { get; init; }
        [JsonPropertyName("size")] public long Size { get; init; }
        [JsonPropertyName("md5")] public string? Md5 { get; init; }
        [JsonPropertyName("dlink")] public string? Dlink { get; init; }
    }
}
