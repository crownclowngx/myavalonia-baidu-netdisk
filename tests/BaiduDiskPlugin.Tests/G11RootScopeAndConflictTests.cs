using System.Net.Http;
using BaiduDiskPlugin.Application.Authentication;
using BaiduDiskPlugin.Application.Common;
using BaiduDiskPlugin.Application.RemoteFiles;
using BaiduDiskPlugin.Application.Transfers;
using BaiduDiskPlugin.Domain.Accounts;
using BaiduDiskPlugin.Domain.RemoteFiles;
using BaiduDiskPlugin.Domain.Transfers;
using BaiduDiskPlugin.Infrastructure.Http;
using Flurl.Http.Configuration;
using Flurl.Http.Testing;
using Xunit;

namespace BaiduDiskPlugin.Tests;

public sealed class G11RootScopeAndConflictTests
{
    [Theory]
    [InlineData("/apps/test")]
    [InlineData("/apps/test/目录")]
    [InlineData("/工作资料")]
    [InlineData("/apps")]
    [InlineData("/")]
    public void 网盘根目录包含所有规范绝对路径(string candidate)
    {
        var scope = new NetdiskRootPathScope();

        Assert.True(scope.Contains(new RemotePath(candidate)));
    }

    [Fact]
    public async Task 上传提交不再被旧Apps配置限制()
    {
        var coordinator = new CaptureCoordinator();
        var service = new UploadSubmissionService(
            new AuthenticatedSession("/apps/test"), coordinator, new FixedClock());
        var localPath = Path.GetTempFileName();

        try
        {
            await service.SubmitAsync(localPath, new RemotePath("/工作资料"), CancellationToken.None);
        }
        finally
        {
            File.Delete(localPath);
        }

        Assert.Equal("/工作资料/" + Path.GetFileName(localPath), Assert.Single(coordinator.Tasks).Target);
    }

    [Theory]
    [InlineData(UploadConflictPolicy.AutoRename, "rtype=1")]
    [InlineData(UploadConflictPolicy.Overwrite, "rtype=3")]
    public async Task HTTP适配器集中映射上传冲突策略(UploadConflictPolicy policy, string expectedFormValue)
    {
        using var http = new HttpTest();
        http.RespondWithJson(new { errno = 0, uploadid = "upload-id", block_list = new[] { 0 }, return_type = 1 });
        http.RespondWithJson(new { errno = 0, fs_id = 42, path = "/apps/test/file.bin", size = 3, md5 = "abc" });
        var api = new BaiduUploadApi(new BaiduFlurlClients(new FlurlClientCache(), BaiduHttpEndpoints.Production));
        var path = new RemotePath("/apps/test/file.bin");

        await api.PrecreateAsync("token", path, 3, ["abc"], policy, CancellationToken.None);
        await api.CreateAsync("token", path, 3, "upload-id", ["abc"], policy, CancellationToken.None);

        http.ShouldHaveCalled("https://pan.baidu.com/rest/2.0/xpan/file*")
            .WithVerb(HttpMethod.Post)
            .WithRequestBody($"*{expectedFormValue}*")
            .Times(2);
    }

    private sealed class AuthenticatedSession(string remoteRoot) : IBaiduAccountSession
    {
        public AccountSessionSnapshot Snapshot { get; } = new(
            AccountSessionState.Authenticated,
            new BaiduApplicationSettings("app", remoteRoot, true),
            new AccountSnapshot("account", "测试", 0, 100, 0, 7),
            null);

        public event EventHandler<AccountSessionSnapshot>? Changed { add { } remove { } }
        public Task InitializeAsync(CancellationToken cancellationToken) => Task.CompletedTask;
        public Task TryRestoreAccountAsync(CancellationToken cancellationToken) => Task.CompletedTask;
        public Task ConfigureAsync(BaiduApplicationSettings settings, string secretKey, CredentialPersistenceMode mode, CancellationToken cancellationToken) => Task.CompletedTask;
        public Task AcceptTokensAsync(TokenSet tokens, CancellationToken cancellationToken) => Task.CompletedTask;
        public Task<T> ExecuteAsync<T>(Func<string, CancellationToken, Task<T>> operation, bool replayAllowed, CancellationToken cancellationToken) => operation("token", cancellationToken);
        public Task SignOutAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    }

    private sealed class CaptureCoordinator : IBaiduTransferCoordinator
    {
        public List<TransferTaskRecord> Tasks { get; } = [];
        public IReadOnlyList<TransferTaskRecord> Snapshot => Tasks;
        public event EventHandler<IReadOnlyList<TransferTaskRecord>>? Changed { add { } remove { } }
        public Task StartAsync(CancellationToken cancellationToken) => Task.CompletedTask;
        public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
        public Task SubmitAsync(TransferTaskRecord task, CancellationToken cancellationToken) { Tasks.Add(task); return Task.CompletedTask; }
        public Task CancelAsync(Guid taskId, CancellationToken cancellationToken) => Task.CompletedTask;
        public Task RetryAsync(Guid taskId, CancellationToken cancellationToken) => Task.CompletedTask;
        public Task RemoveTerminalAsync(Guid taskId, CancellationToken cancellationToken) => Task.CompletedTask;
        public Task<TransferBatchResult> ClearTerminalAsync(TransferHistoryScope scope, CancellationToken cancellationToken) => Task.FromResult(new TransferBatchResult(0, 0, 0, 0));
        public Task<TransferBatchResult> CancelAllAsync(CancellationToken cancellationToken) => Task.FromResult(new TransferBatchResult(0, 0, 0, 0));
        public Task<TransferBatchResult> RetryAllAsync(CancellationToken cancellationToken) => Task.FromResult(new TransferBatchResult(0, 0, 0, 0));
    }

    private sealed class FixedClock : IClock
    {
        public DateTimeOffset UtcNow => new(2026, 8, 30, 0, 0, 0, TimeSpan.Zero);
    }
}
