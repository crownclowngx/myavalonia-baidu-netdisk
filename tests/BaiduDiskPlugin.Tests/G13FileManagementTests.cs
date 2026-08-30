using System.Net.Http;
using BaiduDiskPlugin.Application.Authentication;
using BaiduDiskPlugin.Application.Ports;
using BaiduDiskPlugin.Application.RemoteFiles;
using BaiduDiskPlugin.Application.Transfers;
using BaiduDiskPlugin.Domain.Accounts;
using BaiduDiskPlugin.Domain.RemoteFiles;
using BaiduDiskPlugin.Infrastructure.Http;
using Flurl.Http.Configuration;
using Flurl.Http.Testing;
using Xunit;

namespace BaiduDiskPlugin.Tests;

public sealed class G13FileManagementTests
{
    [Fact]
    public async Task 新建文件夹使用Fail策略且映射实际路径()
    {
        using var http = new HttpTest();
        http.RespondWithJson(new { errno = 0, fs_id = 42, path = "/apps/test/新目录", server_mtime = 1 });
        var api = CreateApi();

        var item = await api.CreateDirectoryAsync("token", new RemotePath("/apps/test/新目录"), RemoteFileConflictPolicy.Fail, CancellationToken.None);

        Assert.True(item.IsDirectory);
        Assert.Equal("/apps/test/新目录", item.Path.Value);
        http.ShouldHaveCalled("https://pan.baidu.com/rest/2.0/xpan/file*")
            .WithQueryParam("method", "create").WithRequestBody("*rtype=0*").Times(1);
    }

    [Theory]
    [InlineData(RemoteFileOperation.Copy, "copy", "\"ondup\":\"newcopy\"")]
    [InlineData(RemoteFileOperation.Move, "move", "\"ondup\":\"fail\"")]
    [InlineData(RemoteFileOperation.Rename, "rename", "\"newname\":\"new.bin\"")]
    [InlineData(RemoteFileOperation.Delete, "delete", "\"path\":\"/apps/test/old.bin\"")]
    public async Task 文件管理操作使用同步公开协议(RemoteFileOperation operation, string opera, string bodyPart)
    {
        using var http = new HttpTest();
        http.RespondWithJson(new { errno = 0, info = new[] { new { errno = 0 } } });
        var api = CreateApi();
        var request = operation switch
        {
            RemoteFileOperation.Copy => new RemoteFileOperationRequest(operation, new("/apps/test/old.bin"), new("/apps/test/target"), null, RemoteFileConflictPolicy.AutoRename),
            RemoteFileOperation.Move => new RemoteFileOperationRequest(operation, new("/apps/test/old.bin"), new("/apps/test/target")),
            RemoteFileOperation.Rename => new RemoteFileOperationRequest(operation, new("/apps/test/old.bin"), NewName: "new.bin"),
            _ => new RemoteFileOperationRequest(operation, new("/apps/test/old.bin"))
        };

        await api.ExecuteAsync("token", [request], CancellationToken.None);

        http.ShouldHaveCalled("https://pan.baidu.com/rest/2.0/xpan/file*")
            .WithVerb(HttpMethod.Post).WithQueryParam("opera", opera)
            .Times(1);
        var requestBody = http.CallLog.Single().RequestBody ?? string.Empty;
        var decodedBody = Uri.UnescapeDataString(requestBody);
        Assert.Contains("async=0", decodedBody, StringComparison.Ordinal);
        Assert.Contains(bodyPart, decodedBody, StringComparison.Ordinal);
    }

    [Fact]
    public async Task 应用服务统一拒绝越界根目录和移动到自身子目录()
    {
        var service = CreateService(new RecordingManagementApi(), out _);

        await Assert.ThrowsAsync<ArgumentException>(() => service.DeleteAsync(new RemotePath("/apps/test"), CancellationToken.None));
        await Assert.ThrowsAsync<ArgumentException>(() => service.DeleteAsync(new RemotePath("/apps/other/file.bin"), CancellationToken.None));
        await Assert.ThrowsAsync<ArgumentException>(() => service.MoveAsync(
            new RemotePath("/apps/test/folder"), new RemotePath("/apps/test/folder/inside"), CancellationToken.None));
    }

    [Fact]
    public async Task 成功操作发布来源与目标目录失效事件()
    {
        var service = CreateService(new RecordingManagementApi(), out var changes);
        var published = new List<RemotePath>();
        changes.Changed += (_, value) => published.Add(value.Directory);

        var result = await service.CopyAsync(
            new RemotePath("/apps/test/source/file.bin"), new RemotePath("/apps/test/target"), CancellationToken.None);

        Assert.Equal("/apps/test/target/file.bin", result.ActualPath!.Value);
        Assert.Equal([new RemotePath("/apps/test/source"), new RemotePath("/apps/test/target")], published);
    }

    private static RemoteFileCommandService CreateService(IBaiduFileManagementApi api, out RemoteDirectoryChangePublisher changes)
    {
        var session = new AuthenticatedSession();
        changes = new RemoteDirectoryChangePublisher();
        return new RemoteFileCommandService(session, new AccountRemotePathScope(session), api, changes);
    }

    private static BaiduFileManagementApi CreateApi() =>
        new(new BaiduFlurlClients(new FlurlClientCache(), BaiduHttpEndpoints.Production));

    private sealed class RecordingManagementApi : IBaiduFileManagementApi
    {
        public Task<RemoteItem> CreateDirectoryAsync(string accessToken, RemotePath path, RemoteFileConflictPolicy conflictPolicy, CancellationToken cancellationToken) =>
            Task.FromResult(new RemoteItem(42, path, path.Value.Split('/').Last(), 0, true, DateTimeOffset.UtcNow, null));

        public Task<IReadOnlyList<RemoteFileOperationResult>> ExecuteAsync(string accessToken, IReadOnlyList<RemoteFileOperationRequest> requests, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<RemoteFileOperationResult>>(requests.Select(request => new RemoteFileOperationResult(
                request.Source,
                request.Operation == RemoteFileOperation.Delete ? null : request.Operation == RemoteFileOperation.Rename
                    ? request.Source.Parent!.Combine(request.NewName!)
                    : request.DestinationDirectory!.Combine(request.Source.Value.Split('/').Last()))).ToArray());
    }

    private sealed class AuthenticatedSession : IBaiduAccountSession
    {
        public AccountSessionSnapshot Snapshot { get; } = new(AccountSessionState.Authenticated,
            new BaiduApplicationSettings("app", "/apps/test", true), new AccountSnapshot("account", "测试", 0, 100, 0, 7), null);
        public event EventHandler<AccountSessionSnapshot>? Changed { add { } remove { } }
        public Task InitializeAsync(CancellationToken cancellationToken) => Task.CompletedTask;
        public Task TryRestoreAccountAsync(CancellationToken cancellationToken) => Task.CompletedTask;
        public Task ConfigureAsync(BaiduApplicationSettings settings, string secretKey, CredentialPersistenceMode mode, CancellationToken cancellationToken) => Task.CompletedTask;
        public Task AcceptTokensAsync(TokenSet tokens, CancellationToken cancellationToken) => Task.CompletedTask;
        public Task<T> ExecuteAsync<T>(Func<string, CancellationToken, Task<T>> operation, bool replayAllowed, CancellationToken cancellationToken) => operation("token", cancellationToken);
        public Task SignOutAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    }
}
