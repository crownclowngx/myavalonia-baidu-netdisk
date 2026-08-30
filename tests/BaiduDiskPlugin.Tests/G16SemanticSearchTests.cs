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

public sealed class G16SemanticSearchTests
{
    [Fact]
    public async Task 语义搜索固定官方Query参数并发送空Json对象()
    {
        using var http = new HttpTest();
        http.RespondWithJson(new
        {
            error_no = 0,
            data = new[] { new { source = 1, list = new[] { new { fsid = 42, path = "/apps/test/report.pdf",
                filename = "report.pdf", size = 12, isdir = 0, server_mtime = 20, category = 4,
                content = "命中段落", @abstract = "摘要", thumbnail = "https://thumb.test/report.jpg" } } } }
        });

        var result = await CreateApi().SearchAsync("token", 100, new RemotePath("/apps/test"), "上个月的预算报告",
            RemoteFileCategory.Document, 20, CancellationToken.None);

        var hit = Assert.Single(result);
        Assert.Equal("摘要", hit.Abstract);
        Assert.Equal(RemoteFileCategory.Document, hit.Category);
        http.ShouldHaveCalled("https://pan.baidu.com/xpan/unisearch*")
            .WithVerb(HttpMethod.Post).WithQueryParam("scene", "mcpserver")
            .WithQueryParam("search_type", "1").WithQueryParam("stream", "0")
            .WithQueryParam("query", "上个月的预算报告")
            .WithQueryParam("dirs", "[{\"uk\":100,\"path\":\"/apps/test\"}]")
            .WithQueryParam("category", "[4]").WithRequestBody("{}").Times(1);
    }

    [Fact]
    public async Task 派生内容在基础设施边界限制长度()
    {
        using var http = new HttpTest();
        http.RespondWithJson(new { error_no = 0, data = new[] { new { list = new[] { new { fsid = 1,
            path = "/apps/test/a.txt", filename = "a.txt", size = 1, isdir = 0, server_mtime = 1,
            category = 4, content = new string('文', 700) } } } } });

        var hit = Assert.Single(await CreateApi().SearchAsync("token", 100, new RemotePath("/apps/test"), "内容",
            null, 10, CancellationToken.None));

        Assert.Equal(500, hit.Content!.Length);
    }

    [Fact]
    public async Task ErrorNo二零零一三映射为权限并使探测条件关闭()
    {
        using var http = new HttpTest();
        http.RespondWithJson(new { error_no = 20013, error_msg = "no permission" });
        var apiException = await Assert.ThrowsAsync<BaiduApiException>(() => CreateApi().SearchAsync(
            "token", 100, new RemotePath("/apps/test"), "probe", null, 1, CancellationToken.None));
        Assert.Equal(BaiduErrorCategory.Permission, apiException.Category);

        var session = new TestSession();
        using var service = CreateService(session, new ThrowingSemanticApi(BaiduErrorCategory.Permission));
        Assert.Equal(SemanticSearchCapability.PermissionRequired, await service.ProbeAsync(CancellationToken.None));
        Assert.Equal(SemanticSearchCapability.PermissionRequired, service.Capability);
    }

    [Theory]
    [InlineData(BaiduErrorCategory.RateLimited, SemanticSearchCapability.QuotaLimited)]
    [InlineData(BaiduErrorCategory.Quota, SemanticSearchCapability.QuotaLimited)]
    [InlineData(BaiduErrorCategory.NotFound, SemanticSearchCapability.Unavailable)]
    public async Task 探测把限额和不可用映射为稳定能力状态(BaiduErrorCategory category, SemanticSearchCapability expected)
    {
        using var service = CreateService(new TestSession(), new ThrowingSemanticApi(category));
        Assert.Equal(expected, await service.ProbeAsync(CancellationToken.None));
    }

    [Fact]
    public async Task 成功空结果也证明能力可用且换号后缓存失效()
    {
        var session = new TestSession();
        var api = new FixedSemanticApi([]);
        using var service = CreateService(session, api);

        Assert.Equal(SemanticSearchCapability.Available, await service.ProbeAsync(CancellationToken.None));
        Assert.Equal(SemanticSearchCapability.Available, await service.ProbeAsync(CancellationToken.None));
        Assert.Equal(1, api.Calls);
        Assert.Empty(await service.SearchAsync("自然语言", null, 20, CancellationToken.None));

        session.ChangeGeneration(2);
        Assert.Equal(SemanticSearchCapability.Unknown, service.Capability);
        await Assert.ThrowsAsync<InvalidOperationException>(() => service.SearchAsync("自然语言", null, 20, CancellationToken.None));
    }

    [Fact]
    public async Task 语义搜索无权限不会污染普通关键词搜索()
    {
        var session = new TestSession();
        using var semantic = CreateService(session, new ThrowingSemanticApi(BaiduErrorCategory.Permission));
        using var keyword = new RemoteSearchService(session, new AccountRemotePathScope(session), new FixedKeywordApi(), new FixedClock());

        Assert.Equal(SemanticSearchCapability.PermissionRequired, await semantic.ProbeAsync(CancellationToken.None));
        var result = await keyword.SearchAsync(new RemotePath("/apps/test"), "报告", true, null, 1, 100, CancellationToken.None);

        Assert.Equal("report.pdf", Assert.Single(result.Items).Name);
    }

    [Fact]
    public async Task 语义结果越出RemoteRoot时拒绝进入会话()
    {
        var hit = new SemanticSearchHit(Item("/apps/other/leak.txt"), null, "content", null, null);
        using var service = CreateService(new TestSession(), new FixedSemanticApi([hit]));
        Assert.Equal(SemanticSearchCapability.Unknown, service.Capability);
        // 探测本身也会校验响应作用域，不能因为它是能力探测就放宽用户数据边界。
        await Assert.ThrowsAsync<ArgumentException>(() => service.ProbeAsync(CancellationToken.None));
    }

    private static BaiduSemanticSearchApi CreateApi() =>
        new(new BaiduFlurlClients(new FlurlClientCache(), BaiduHttpEndpoints.Production));

    private static SemanticSearchService CreateService(TestSession session, IBaiduSemanticSearchApi api) =>
        new(session, new AccountRemotePathScope(session), api, new FixedClock());

    private static RemoteItem Item(string path) => new(1, new RemotePath(path),
        path[(path.LastIndexOf('/') + 1)..], 10, false, DateTimeOffset.FromUnixTimeSeconds(1), null);

    private sealed class FixedSemanticApi(IReadOnlyList<SemanticSearchHit> results) : IBaiduSemanticSearchApi
    {
        public int Calls { get; private set; }
        public Task<IReadOnlyList<SemanticSearchHit>> SearchAsync(string accessToken, long userId, RemotePath root, string query,
            RemoteFileCategory? category, int limit, CancellationToken cancellationToken)
        {
            Calls++;
            return Task.FromResult(results);
        }
    }

    private sealed class ThrowingSemanticApi(BaiduErrorCategory category) : IBaiduSemanticSearchApi
    {
        public Task<IReadOnlyList<SemanticSearchHit>> SearchAsync(string accessToken, long userId, RemotePath root, string query,
            RemoteFileCategory? fileCategory, int limit, CancellationToken cancellationToken) =>
            Task.FromException<IReadOnlyList<SemanticSearchHit>>(new BaiduApiException(category, "安全错误"));
    }

    private sealed class FixedKeywordApi : IBaiduFileSearchApi
    {
        public Task<RemoteSearchPage> SearchAsync(string accessToken, RemotePath directory, string keyword, bool recursive,
            RemoteFileCategory? category, int page, int limit, CancellationToken cancellationToken) =>
            Task.FromResult(new RemoteSearchPage([Item("/apps/test/report.pdf")], page, limit, false));
        public Task<RemoteListAllPage> ListAllAsync(string accessToken, RemotePath root, long cursor, int limit,
            DateTimeOffset? createdAfter, DateTimeOffset? modifiedAfter, CancellationToken cancellationToken) => throw new NotSupportedException();
    }

    private sealed class TestSession : IBaiduAccountSession
    {
        public AccountSessionSnapshot Snapshot { get; private set; } = CreateSnapshot(1);
        public event EventHandler<AccountSessionSnapshot>? Changed;
        public void ChangeGeneration(long generation) { Snapshot = CreateSnapshot(generation); Changed?.Invoke(this, Snapshot); }
        public Task<T> ExecuteAsync<T>(Func<string, CancellationToken, Task<T>> operation, bool replayAllowed, CancellationToken cancellationToken) => operation("token", cancellationToken);
        public Task InitializeAsync(CancellationToken cancellationToken) => Task.CompletedTask;
        public Task TryRestoreAccountAsync(CancellationToken cancellationToken) => Task.CompletedTask;
        public Task ConfigureAsync(BaiduApplicationSettings settings, string secretKey, CredentialPersistenceMode mode, CancellationToken cancellationToken) => Task.CompletedTask;
        public Task AcceptTokensAsync(TokenSet tokens, CancellationToken cancellationToken) => Task.CompletedTask;
        public Task SignOutAsync(CancellationToken cancellationToken) => Task.CompletedTask;
        private static AccountSessionSnapshot CreateSnapshot(long generation) => new(AccountSessionState.Authenticated,
            new BaiduApplicationSettings("app", "/apps/test", true), new AccountSnapshot("100", "测试", 0, 100, 0, generation), null);
    }

    private sealed class FixedClock : IClock
    {
        public DateTimeOffset UtcNow => new(2026, 8, 30, 0, 0, 0, TimeSpan.Zero);
    }
}
