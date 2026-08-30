using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Serialization;
using BaiduDiskPlugin.Application.Common;
using BaiduDiskPlugin.Application.Ports;
using BaiduDiskPlugin.Domain.RemoteFiles;
using BaiduDiskPlugin.Domain.Transfers;
using BaiduDiskPlugin.Domain.Errors;
using Flurl.Http;

namespace BaiduDiskPlugin.Infrastructure.Http;

internal sealed class BaiduUploadApi(BaiduFlurlClients clients) : BaiduApiAdapter, IBaiduUploadApi
{
    public Task<UploadPrecreateResult> PrecreateAsync(string accessToken, RemotePath path, long size, IReadOnlyList<string> blockMd5, UploadConflictPolicy conflictPolicy, CancellationToken cancellationToken) =>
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
                    rtype = ToReturnType(conflictPolicy),
                    block_list = JsonSerializer.Serialize(blockMd5)
                }, cancellationToken: cancellationToken)
                .ReceiveJson<PrecreateDto>();
            response.EnsureSuccess();
            return new UploadPrecreateResult(
                response.UploadId ?? string.Empty,
                response.BlockList ?? [],
                response.ReturnType == 2);
        });

    public Task<UploadRoute> LocateUploadAsync(string accessToken, RemotePath path, string uploadId, CancellationToken cancellationToken) =>
        ExecuteAsync(async () =>
        {
            var response = await clients.Pcs.Request("rest/2.0/pcs/file")
                .SetQueryParams(new { method = "locateupload", access_token = accessToken, path = path.Value, uploadid = uploadId })
                .GetJsonAsync<LocateUploadDto>(cancellationToken: cancellationToken);
            response.EnsureSuccess();
            var candidate = response.Servers?.FirstOrDefault() ?? response.Server;
            if (!Uri.TryCreate(candidate, UriKind.Absolute, out var server)
                || server.Scheme != Uri.UriSchemeHttps
                || !(server.Host.Equals("d.pcs.baidu.com", StringComparison.OrdinalIgnoreCase)
                     || server.Host.EndsWith(".pcs.baidu.com", StringComparison.OrdinalIgnoreCase)))
                throw new BaiduApiException(BaiduErrorCategory.Permission, "百度返回了不可信的上传服务地址。");
            return new UploadRoute(new Uri(server.GetLeftPart(UriPartial.Authority)));
        });

    public Task<UploadSliceResult> UploadSliceAsync(string accessToken, UploadRoute route, RemotePath path, string uploadId, int partIndex, Stream content, long contentLength, CancellationToken cancellationToken) =>
        ExecuteAsync(async () =>
        {
            var streamContent = new StreamContent(content);
            streamContent.Headers.ContentLength = contentLength;
            streamContent.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
            var multipart = new MultipartFormDataContent();
            multipart.Add(streamContent, "file", "slice.bin");
            var response = await new FlurlRequest(new Uri(route.Server, "/rest/2.0/pcs/superfile2").AbsoluteUri)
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

    public Task<UploadedFile> CreateAsync(string accessToken, RemotePath path, long size, string uploadId, IReadOnlyList<string> blockMd5, UploadConflictPolicy conflictPolicy, CancellationToken cancellationToken) =>
        ExecuteAsync(async () =>
        {
            var response = await clients.Pan.Request("rest/2.0/xpan/file")
                .SetQueryParams(new { method = "create", access_token = accessToken })
                .PostUrlEncodedAsync(new
                {
                    path = path.Value,
                    size,
                    isdir = 0,
                    rtype = ToReturnType(conflictPolicy),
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

    /// <summary>
    /// 百度协议使用数字表达冲突策略。映射集中留在 HTTP 边界，领域层只使用可读枚举，
    /// 从而避免调用方散落魔法数字，也防止未来新增策略时静默落到覆盖行为。
    /// </summary>
    private static int ToReturnType(UploadConflictPolicy conflictPolicy) => conflictPolicy switch
    {
        UploadConflictPolicy.AutoRename => 1,
        UploadConflictPolicy.Overwrite => 3,
        _ => throw new ArgumentOutOfRangeException(nameof(conflictPolicy), conflictPolicy, "不支持的上传冲突策略。")
    };

    private sealed class PrecreateDto : ErrorFieldsDto
    {
        [JsonPropertyName("uploadid")] public string? UploadId { get; init; }
        [JsonPropertyName("block_list")] public List<int>? BlockList { get; init; }
        [JsonPropertyName("return_type")] public int ReturnType { get; init; }
    }

    private sealed class LocateUploadDto : ErrorFieldsDto
    {
        [JsonPropertyName("servers")] public List<string>? Servers { get; init; }
        [JsonPropertyName("server")] public string? Server { get; init; }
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
    private const int MaxDownloadRedirects = 10;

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
                Math.Max(0, item.Size),
                Md5Digest.Normalize(item.Md5),
                new Uri(item.Dlink.Required("dlink")));
        });

    public Task<DownloadOpenResult> OpenReadAsync(string accessToken, Uri downloadUri, long startOffset, CancellationToken cancellationToken) =>
        ExecuteAsync(() => OpenReadFollowingRedirectsAsync(accessToken, downloadUri, startOffset, cancellationToken));

    private static async Task<DownloadOpenResult> OpenReadFollowingRedirectsAsync(
        string accessToken,
        Uri downloadUri,
        long startOffset,
        CancellationToken cancellationToken)
    {
        if (startOffset < 0) throw new ArgumentOutOfRangeException(nameof(startOffset));
        var current = downloadUri;
        for (var redirectCount = 0; redirectCount <= MaxDownloadRedirects; redirectCount++)
        {
            // 百度返回的 dlink 通常还会跳转到实际 CDN。官方 SDK 通过 Token Transport 给每一跳
            // 都重新注入 access_token；Flurl 的自动重定向既不会复制初始 URL 的查询参数，也不保证
            // 转发请求级 User-Agent。显式处理每一跳可确保最终 CDN 同时收到 Token 和规定的 UA。
            var request = current.AbsoluteUri
                .WithAutoRedirect(false)
                .AllowAnyHttpStatus()
                .WithHeader("User-Agent", "pan.baidu.com")
                .SetQueryParam("access_token", accessToken);
            if (startOffset > 0) request = request.WithHeader("Range", $"bytes={startOffset}-");
            var response = await request.GetAsync(HttpCompletionOption.ResponseHeadersRead, cancellationToken)
                .ConfigureAwait(false);

            if (response.StatusCode is >= 300 and <= 399
                && response.ResponseMessage.Headers.Location is { } location)
            {
                response.Dispose();
                if (redirectCount == MaxDownloadRedirects)
                    throw new BaiduApiException(BaiduErrorCategory.TransientNetwork, "百度下载重定向次数超过安全上限。");

                var next = location.IsAbsoluteUri ? location : new Uri(current, location);
                if (next.Scheme != Uri.UriSchemeHttp && next.Scheme != Uri.UriSchemeHttps
                    || current.Scheme == Uri.UriSchemeHttps && next.Scheme != Uri.UriSchemeHttps)
                    throw new BaiduApiException(BaiduErrorCategory.Permission, "百度下载返回了不安全的重定向地址。");
                current = next;
                continue;
            }

            if (response.StatusCode is not ((int)HttpStatusCode.OK or (int)HttpStatusCode.PartialContent))
            {
                var statusCode = response.StatusCode;
                response.Dispose();
                if (statusCode == (int)HttpStatusCode.RequestedRangeNotSatisfiable)
                    throw new BaiduApiException(BaiduErrorCategory.Integrity, "百度下载范围已失效，需要丢弃部分文件后重试。");
                throw BaiduApiErrorParser.FromHttpStatus(statusCode);
            }

            var actualStart = 0L;
            var partial = response.StatusCode == (int)HttpStatusCode.PartialContent;
            if (partial)
            {
                var range = response.ResponseMessage.Content.Headers.ContentRange;
                if (range?.From is not { } from || from != startOffset)
                {
                    response.Dispose();
                    throw new BaiduApiException(BaiduErrorCategory.Integrity, "百度下载响应的 Content-Range 与请求不一致。");
                }
                actualStart = from;
            }
            var stream = await response.GetStreamAsync().ConfigureAwait(false);
            return new DownloadOpenResult(new ResponseOwnedStream(stream, response), actualStart, partial);
        }

        throw new BaiduApiException(BaiduErrorCategory.TransientNetwork, "百度下载重定向次数超过安全上限。");
    }

    private sealed class MetadataDto : ErrorFieldsDto
    {
        [JsonPropertyName("list")] public List<MetadataItemDto>? List { get; init; }
    }

    private sealed class MetadataItemDto
    {
        [JsonPropertyName("fs_id")] public long FileSystemId { get; init; }
        [JsonPropertyName("size")] public long Size { get; init; }
        [JsonPropertyName("md5")] public string? Md5 { get; init; }
        [JsonPropertyName("dlink")] public string? Dlink { get; init; }
    }

    /// <summary>
    /// 将最终 HTTP 响应的生命周期绑定到内容流，调用方释放流时一并归还连接资源。
    /// </summary>
    private sealed class ResponseOwnedStream(Stream inner, IFlurlResponse response) : Stream
    {
        private bool _disposed;

        public override bool CanRead => inner.CanRead;
        public override bool CanSeek => inner.CanSeek;
        public override bool CanWrite => inner.CanWrite;
        public override long Length => inner.Length;
        public override long Position { get => inner.Position; set => inner.Position = value; }
        public override void Flush() => inner.Flush();
        public override Task FlushAsync(CancellationToken cancellationToken) => inner.FlushAsync(cancellationToken);
        public override int Read(byte[] buffer, int offset, int count) => inner.Read(buffer, offset, count);
        public override int Read(Span<byte> buffer) => inner.Read(buffer);
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
            inner.ReadAsync(buffer, cancellationToken);
        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
            inner.ReadAsync(buffer, offset, count, cancellationToken);
        public override long Seek(long offset, SeekOrigin origin) => inner.Seek(offset, origin);
        public override void SetLength(long value) => inner.SetLength(value);
        public override void Write(byte[] buffer, int offset, int count) => inner.Write(buffer, offset, count);
        public override void Write(ReadOnlySpan<byte> buffer) => inner.Write(buffer);
        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default) =>
            inner.WriteAsync(buffer, cancellationToken);

        protected override void Dispose(bool disposing)
        {
            if (disposing && !_disposed)
            {
                _disposed = true;
                inner.Dispose();
                response.Dispose();
            }
            base.Dispose(disposing);
        }

        public override async ValueTask DisposeAsync()
        {
            if (_disposed) return;
            _disposed = true;
            await inner.DisposeAsync().ConfigureAwait(false);
            response.Dispose();
            GC.SuppressFinalize(this);
        }
    }
}
