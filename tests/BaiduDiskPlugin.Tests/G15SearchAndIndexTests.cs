using System.Net.Http;
using BaiduDiskPlugin.Application.Authentication;
using BaiduDiskPlugin.Application.Common;
using BaiduDiskPlugin.Application.Ports;
using BaiduDiskPlugin.Application.RemoteFiles;
using BaiduDiskPlugin.Domain.Accounts;
using BaiduDiskPlugin.Domain.Errors;
using BaiduDiskPlugin.Domain.RemoteFiles;
using BaiduDiskPlugin.Infrastructure.Http;
using Flurl.Http.Configuration;
using Flurl.Http.Testing;
using Xunit;

namespace BaiduDiskPlugin.Tests;

public sealed class G15SearchAndIndexTests
{
    [Fact]
    public async Task 关键词搜索只编码一次并携带目录递归分类和分页()
    {
        using var http = new HttpTest();
        http.RespondWithJson(new { errno = 0, has_more = 0, list = new[] { ItemDto(1, "/apps/test/中文 & 文件.pdf") } });
        var api = CreateApi();

        var result = await api.SearchAsync("token", new RemotePath("/apps/test/中文 目录"), "报告 & 预算", true,
            RemoteFileCategory.Document, 2, 50, CancellationToken.None);

        Assert.Equal("中文 & 文件.pdf", Assert.Single(result.Items).Name);
        http.ShouldHaveCalled("https://pan.baidu.com/rest/2.0/xpan/file*")
            .WithVerb(HttpMethod.Get).WithQueryParam("method", "search")
            .WithQueryParam("key", "报告 & 预算").WithQueryParam("dir", "/apps/test/中文 目录")
            .WithQueryParam("recursion", "1").WithQueryParam("category", "4")
            .WithQueryParam("page", "2").WithQueryParam("num", "50").Times(1);
    }

    [Fact]
    public async Task 递归列表使用服务端Cursor并携带增量时间条件()
    {
        using var http = new HttpTest();
        http.RespondWithJson(new { errno = 0, cursor = 17, has_more = 1, list = new[] { ItemDto(2, "/apps/test/a.txt") } });
        var created = DateTimeOffset.FromUnixTimeSeconds(100);
        var modified = DateTimeOffset.FromUnixTimeSeconds(200);

        var result = await CreateApi().ListAllAsync("token", new RemotePath("/apps/test"), 9, 100, created, modified, CancellationToken.None);

        Assert.Equal(17, result.NextCursor);
        Assert.True(result.HasMore);
        http.ShouldHaveCalled("https://pan.baidu.com/rest/2.0/xpan/multimedia*")
            .WithQueryParam("method", "listall").WithQueryParam("path", "/apps/test")
            .WithQueryParam("start", "9").WithQueryParam("ctime", "100").WithQueryParam("mtime", "200").Times(1);
    }

    [Fact]
    public async Task 空关键词在应用边界拒绝且不会调用Api()
    {
        var api = new RecordingSearchApi();
        using var service = CreateService(new MutableSession(), api, new MutableClock());

        await Assert.ThrowsAsync<ArgumentException>(() => service.SearchAsync(
            new RemotePath("/apps/test"), "   ", true, null, 1, 100, CancellationToken.None));

        Assert.Equal(0, api.SearchCalls);
    }

    [Fact]
    public async Task 索引绑定账号代次和网盘根目录且换号后立即失效()
    {
        var session = new MutableSession();
        var api = new RecordingSearchApi();
        using var service = CreateService(session, api, new MutableClock());

        var first = await service.BuildNextIndexPageAsync(100, null, null, CancellationToken.None);
        Assert.Single(first.Items);
        Assert.Equal(RemotePath.Root, first.Root);
        Assert.NotNull(service.CurrentIndex);

        session.Change("other-account", 8, "/apps/other");

        Assert.Null(service.CurrentIndex);
        Assert.Empty(service.SearchIndex("a"));
    }

    [Fact]
    public async Task 递归索引在一分钟内最多保留八次调用预算()
    {
        var api = new RecordingSearchApi(alwaysHasMore: true);
        using var service = CreateService(new MutableSession(), api, new MutableClock());

        for (var index = 0; index < 8; index++)
            await service.BuildNextIndexPageAsync(1, null, null, CancellationToken.None);

        var exception = await Assert.ThrowsAsync<BaiduApiException>(() =>
            service.BuildNextIndexPageAsync(1, null, null, CancellationToken.None));
        Assert.Equal(BaiduErrorCategory.RateLimited, exception.Category);
        Assert.Equal(8, api.ListAllCalls);
    }

    [Fact]
    public async Task 搜索结果可越过旧Apps配置正常展示()
    {
        var api = new RecordingSearchApi(searchItem: Item("/apps/other/leak.txt", 9));
        using var service = CreateService(new MutableSession(), api, new MutableClock());

        var result = await service.SearchAsync(
            RemotePath.Root, "leak", true, null, 1, 100, CancellationToken.None);

        Assert.Equal("/apps/other/leak.txt", Assert.Single(result.Items).Path.Value);
    }

    [Fact]
    public async Task 搜索进行中账号代次变化会丢弃旧账号结果()
    {
        var session = new MutableSession();
        using var service = CreateService(session, new IdentityChangingSearchApi(session), new MutableClock());

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => service.SearchAsync(
            new RemotePath("/apps/test"), "a", true, null, 1, 100, CancellationToken.None));

        Assert.Contains("账号", exception.Message, StringComparison.Ordinal);
    }

    private static RemoteSearchService CreateService(MutableSession session, IBaiduFileSearchApi api, IClock clock) =>
        new(session, new NetdiskRootPathScope(), api, clock);

    private static BaiduFileSearchApi CreateApi() =>
        new(new BaiduFlurlClients(new FlurlClientCache(), BaiduHttpEndpoints.Production));

    private static object ItemDto(long id, string path) => new
    {
        fs_id = id, path, server_filename = path[(path.LastIndexOf('/') + 1)..], size = 3,
        isdir = 0, server_mtime = 10, md5 = "abc"
    };

    private static RemoteItem Item(string path, long id) => new(id, new RemotePath(path),
        path[(path.LastIndexOf('/') + 1)..], 3, false, DateTimeOffset.FromUnixTimeSeconds(10), "abc");

    private sealed class RecordingSearchApi(bool alwaysHasMore = false, RemoteItem? searchItem = null) : IBaiduFileSearchApi
    {
        public int SearchCalls { get; private set; }
        public int ListAllCalls { get; private set; }

        public Task<RemoteSearchPage> SearchAsync(string accessToken, RemotePath directory, string keyword, bool recursive,
            RemoteFileCategory? category, int page, int limit, CancellationToken cancellationToken)
        {
            SearchCalls++;
            return Task.FromResult(new RemoteSearchPage([searchItem ?? Item("/apps/test/a.txt", 1)], page, limit, false));
        }

        public Task<RemoteListAllPage> ListAllAsync(string accessToken, RemotePath root, long cursor, int limit,
            DateTimeOffset? createdAfter, DateTimeOffset? modifiedAfter, CancellationToken cancellationToken)
        {
            ListAllCalls++;
            var next = cursor + 1;
            return Task.FromResult(new RemoteListAllPage([Item($"{root.Value}/a-{next}.txt", next)], next, alwaysHasMore));
        }
    }

    private sealed class IdentityChangingSearchApi(MutableSession session) : IBaiduFileSearchApi
    {
        public Task<RemoteSearchPage> SearchAsync(string accessToken, RemotePath directory, string keyword, bool recursive,
            RemoteFileCategory? category, int page, int limit, CancellationToken cancellationToken)
        {
            session.Change("other-account", 8, "/apps/test");
            return Task.FromResult(new RemoteSearchPage([Item("/apps/test/old.txt", 1)], page, limit, false));
        }

        public Task<RemoteListAllPage> ListAllAsync(string accessToken, RemotePath root, long cursor, int limit,
            DateTimeOffset? createdAfter, DateTimeOffset? modifiedAfter, CancellationToken cancellationToken) => throw new NotSupportedException();
    }

    private sealed class MutableSession : IBaiduAccountSession
    {
        public AccountSessionSnapshot Snapshot { get; private set; } = SnapshotFor("account", 7, "/apps/test");
        public event EventHandler<AccountSessionSnapshot>? Changed;

        public void Change(string accountId, long generation, string root)
        {
            Snapshot = SnapshotFor(accountId, generation, root);
            Changed?.Invoke(this, Snapshot);
        }

        public Task<T> ExecuteAsync<T>(Func<string, CancellationToken, Task<T>> operation, bool replayAllowed, CancellationToken cancellationToken) => operation("token", cancellationToken);
        public Task InitializeAsync(CancellationToken cancellationToken) => Task.CompletedTask;
        public Task TryRestoreAccountAsync(CancellationToken cancellationToken) => Task.CompletedTask;
        public Task ConfigureAsync(BaiduApplicationSettings settings, string secretKey, CredentialPersistenceMode mode, CancellationToken cancellationToken) => Task.CompletedTask;
        public Task AcceptTokensAsync(TokenSet tokens, CancellationToken cancellationToken) => Task.CompletedTask;
        public Task SignOutAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        private static AccountSessionSnapshot SnapshotFor(string accountId, long generation, string root) => new(
            AccountSessionState.Authenticated, new BaiduApplicationSettings("app", root, true),
            new AccountSnapshot(accountId, "测试", 0, 100, 0, generation), null);
    }

    private sealed class MutableClock : IClock
    {
        public DateTimeOffset UtcNow { get; set; } = new(2026, 8, 30, 0, 0, 0, TimeSpan.Zero);
    }
}
