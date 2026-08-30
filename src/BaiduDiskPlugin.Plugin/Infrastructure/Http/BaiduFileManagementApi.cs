using System.Text.Json;
using System.Text.Json.Serialization;
using BaiduDiskPlugin.Application.Ports;
using BaiduDiskPlugin.Domain.RemoteFiles;
using Flurl.Http;

namespace BaiduDiskPlugin.Infrastructure.Http;

internal sealed class BaiduFileManagementApi(BaiduFlurlClients clients) : BaiduApiAdapter, IBaiduFileManagementApi
{
    public Task<RemoteItem> CreateDirectoryAsync(string accessToken, RemotePath path, RemoteFileConflictPolicy conflictPolicy, CancellationToken cancellationToken) =>
        ExecuteAsync(async () =>
        {
            var response = await clients.Pan.Request("rest/2.0/xpan/file")
                .SetQueryParams(new { method = "create", access_token = accessToken })
                .PostUrlEncodedAsync(new { path = path.Value, size = 0, isdir = 1, rtype = ToReturnType(conflictPolicy) }, cancellationToken: cancellationToken)
                .ReceiveJson<CreateDirectoryDto>();
            response.EnsureSuccess();
            var actual = new RemotePath(response.Path ?? path.Value);
            return new RemoteItem(response.FileSystemId, actual, actual.Value.Split('/').Last(), 0, true,
                DateTimeOffset.FromUnixTimeSeconds(Math.Max(0, response.ServerModified)), null);
        });

    public Task<IReadOnlyList<RemoteFileOperationResult>> ExecuteAsync(string accessToken, IReadOnlyList<RemoteFileOperationRequest> requests, CancellationToken cancellationToken) =>
        ExecuteAsync<IReadOnlyList<RemoteFileOperationResult>>(async () =>
        {
            ArgumentNullException.ThrowIfNull(requests);
            if (requests.Count == 0) throw new ArgumentException("文件操作不能为空。", nameof(requests));
            var operation = requests[0].Operation;
            if (requests.Any(value => value.Operation != operation))
                throw new ArgumentException("一次请求只能包含同一种文件操作。", nameof(requests));
            var response = await clients.Pan.Request("rest/2.0/xpan/file")
                .SetQueryParams(new { method = "filemanager", access_token = accessToken, opera = OperationName(operation) })
                .PostUrlEncodedAsync(new { @async = 0, filelist = JsonSerializer.Serialize(requests.Select(ToWireRequest)) }, cancellationToken: cancellationToken)
                .ReceiveJson<FileManagerDto>();
            response.EnsureSuccess();
            if (response.Info is { Count: > 0 } && response.Info.Any(value => value.Errno != 0))
                throw new InvalidOperationException("百度网盘未能完成全部文件操作。");
            return requests.Select((request, index) => new RemoteFileOperationResult(
                request.Source,
                ResolveActualPath(request, response.Info?.ElementAtOrDefault(index)?.Path))).ToArray();
        });

    private static object ToWireRequest(RemoteFileOperationRequest request) => request.Operation switch
    {
        RemoteFileOperation.Copy or RemoteFileOperation.Move => new
        {
            path = request.Source.Value,
            dest = request.DestinationDirectory!.Value,
            newname = request.NewName ?? request.Source.Value.Split('/').Last(),
            ondup = ToOnDuplicate(request.ConflictPolicy)
        },
        RemoteFileOperation.Rename => new { path = request.Source.Value, newname = request.NewName },
        RemoteFileOperation.Delete => new { path = request.Source.Value },
        _ => throw new ArgumentOutOfRangeException(nameof(request))
    };

    private static RemotePath? ResolveActualPath(RemoteFileOperationRequest request, string? returnedPath)
    {
        if (!string.IsNullOrWhiteSpace(returnedPath)) return new RemotePath(returnedPath);
        return request.Operation switch
        {
            RemoteFileOperation.Delete => null,
            RemoteFileOperation.Rename => (request.Source.Parent ?? RemotePath.Root).Combine(request.NewName!),
            _ => request.DestinationDirectory!.Combine(request.NewName ?? request.Source.Value.Split('/').Last())
        };
    }

    private static string OperationName(RemoteFileOperation operation) => operation switch
    {
        RemoteFileOperation.Copy => "copy", RemoteFileOperation.Move => "move",
        RemoteFileOperation.Rename => "rename", RemoteFileOperation.Delete => "delete",
        _ => throw new ArgumentOutOfRangeException(nameof(operation))
    };
    private static int ToReturnType(RemoteFileConflictPolicy policy) => policy switch
    {
        RemoteFileConflictPolicy.Fail => 0, RemoteFileConflictPolicy.AutoRename => 1,
        RemoteFileConflictPolicy.Overwrite => 3, _ => throw new ArgumentOutOfRangeException(nameof(policy))
    };
    private static string ToOnDuplicate(RemoteFileConflictPolicy policy) => policy switch
    {
        RemoteFileConflictPolicy.Fail => "fail", RemoteFileConflictPolicy.AutoRename => "newcopy",
        RemoteFileConflictPolicy.Overwrite => "overwrite", _ => throw new ArgumentOutOfRangeException(nameof(policy))
    };

    private sealed class CreateDirectoryDto : ErrorFieldsDto
    {
        [JsonPropertyName("fs_id")] public long FileSystemId { get; init; }
        [JsonPropertyName("path")] public string? Path { get; init; }
        [JsonPropertyName("server_mtime")] public long ServerModified { get; init; }
    }
    private sealed class FileManagerDto : ErrorFieldsDto
    {
        [JsonPropertyName("info")] public List<FileManagerItemDto>? Info { get; init; }
    }
    private sealed class FileManagerItemDto
    {
        [JsonPropertyName("errno")] public int Errno { get; init; }
        [JsonPropertyName("path")] public string? Path { get; init; }
    }
}
