using System.Net.Http;
using System.Security.Cryptography;
using BaiduDiskPlugin.Application.Authentication;
using BaiduDiskPlugin.Application.Common;
using BaiduDiskPlugin.Application.Ports;
using BaiduDiskPlugin.Application.Transfers;
using BaiduDiskPlugin.Domain.Accounts;
using BaiduDiskPlugin.Domain.Errors;
using BaiduDiskPlugin.Domain.RemoteFiles;
using BaiduDiskPlugin.Domain.Transfers;
using BaiduDiskPlugin.Infrastructure.Http;
using BaiduDiskPlugin.Infrastructure.Transfers;
using Flurl.Http.Configuration;
using Flurl.Http.Testing;
using Avalonia.Controls;
using Avalonia.Platform.Storage;
using BaiduDiskPlugin.Constants;
using BaiduDiskPlugin.Features.DriveBrowser;
using BaiduDiskPlugin.Features.TransferCenter;
using BaiduDiskPlugin.Plugin;
using Microsoft.Extensions.DependencyInjection;
using MyAvaloniaManagement.PluginSdk;
using MyAvaloniaManagement.PluginSdk.UI;
using Xunit;

namespace BaiduDiskPlugin.Tests;

public sealed class G6UploadTests
{
    [Theory]
    [InlineData(0, 1)]
    [InlineData(17, 1)]
    [InlineData(BaiduUploadExecutor.PartSize + 3, 2)]
    public async Task 零字节单分片和多分片均按固定4MiB边界闭环(int length, int expectedParts)
    {
        using var file = TemporaryFile.Create(length);
        var api = new RecordingUploadApi();
        var changes = new RemoteDirectoryChangePublisher();
        RemoteDirectoryChanged? published = null;
        changes.Changed += (_, value) => published = value;
        var executor = new BaiduUploadExecutor(new AuthenticatedSession(), api, new EmptyRemoteApi(), changes);

        await executor.ExecuteAsync(TaskFor(file.Path, length), new CaptureProgress(), CancellationToken.None);

        Assert.Equal(expectedParts, api.BlockMd5.Count);
        Assert.Equal(Enumerable.Range(0, expectedParts), api.UploadedParts);
        Assert.All(api.UploadedContents, item => Assert.Equal(item.ExpectedMd5, Md5(item.Content)));
        Assert.Equal(1, api.CreateCount);
        Assert.All(api.ConflictPolicies, value => Assert.Equal(UploadConflictPolicy.AutoRename, value));
        Assert.Equal("/apps/test", published!.Directory.Value);
    }

    [Fact]
    public async Task 预创建只要求缺失分片且秒传不再上传或Create()
    {
        using var file = TemporaryFile.Create(BaiduUploadExecutor.PartSize + 5);
        var missing = new RecordingUploadApi { MissingParts = [1] };
        var executor = new BaiduUploadExecutor(new AuthenticatedSession(), missing, new EmptyRemoteApi(), new RemoteDirectoryChangePublisher());

        await executor.ExecuteAsync(TaskFor(file.Path, file.Length), new CaptureProgress(), CancellationToken.None);

        Assert.Equal([1], missing.UploadedParts);
        var rapid = new RecordingUploadApi { RapidUpload = true };
        executor = new BaiduUploadExecutor(new AuthenticatedSession(), rapid, new EmptyRemoteApi(), new RemoteDirectoryChangePublisher());
        await executor.ExecuteAsync(TaskFor(file.Path, file.Length), new CaptureProgress(), CancellationToken.None);
        Assert.Empty(rapid.UploadedParts);
        Assert.Equal(0, rapid.CreateCount);
    }

    [Fact]
    public async Task 本地文件在预创建后变化会立即失败且不上传分片()
    {
        using var file = TemporaryFile.Create(16);
        var api = new RecordingUploadApi { AfterPrecreate = () => File.AppendAllText(file.Path, "changed") };
        var executor = new BaiduUploadExecutor(new AuthenticatedSession(), api, new EmptyRemoteApi(), new RemoteDirectoryChangePublisher());

        var exception = await Assert.ThrowsAsync<BaiduApiException>(() =>
            executor.ExecuteAsync(TaskFor(file.Path, 16), new CaptureProgress(), CancellationToken.None));

        Assert.Equal(BaiduErrorCategory.LocalIo, exception.Category);
        Assert.Empty(api.UploadedParts);
    }

    [Fact]
    public async Task Create响应未知时只核对目录且不会盲目重放Create()
    {
        using var file = TemporaryFile.Create(19);
        var api = new RecordingUploadApi { CreateFailure = new BaiduApiException(BaiduErrorCategory.TransientNetwork, "响应丢失") };
        var destination = new RemotePath("/apps/test/" + Path.GetFileName(file.Path));
        var remote = new FixedRemoteApi(new RemoteItem(42, destination, destination.Value.Split('/').Last(), 19, false, DateTimeOffset.UtcNow, Md5(await File.ReadAllBytesAsync(file.Path))));
        var executor = new BaiduUploadExecutor(new AuthenticatedSession(), api, remote, new RemoteDirectoryChangePublisher());

        await executor.ExecuteAsync(TaskFor(file.Path, 19), new CaptureProgress(), CancellationToken.None);

        Assert.Equal(1, api.CreateCount);
        Assert.Equal(1, remote.CallCount);
    }

    [Fact]
    public async Task Create未知且目录核对失败时保留原错误并且只调用一次Create()
    {
        using var file = TemporaryFile.Create(19);
        var api = new RecordingUploadApi { CreateFailure = new BaiduApiException(BaiduErrorCategory.TransientNetwork, "响应丢失") };
        var executor = new BaiduUploadExecutor(new AuthenticatedSession(), api, new EmptyRemoteApi(), new RemoteDirectoryChangePublisher());

        await Assert.ThrowsAsync<BaiduApiException>(() => executor.ExecuteAsync(TaskFor(file.Path, 19), new CaptureProgress(), CancellationToken.None));

        Assert.Equal(1, api.CreateCount);
    }

    [Fact]
    public async Task 自动重命名返回同目录新路径时按真实创建结果成功()
    {
        using var file = TemporaryFile.Create(9);
        var api = new RecordingUploadApi { CreatedPath = new RemotePath("/apps/test/中文 文件(1).bin") };
        var executor = new BaiduUploadExecutor(new AuthenticatedSession(), api, new EmptyRemoteApi(), new RemoteDirectoryChangePublisher());

        await executor.ExecuteAsync(TaskFor(file.Path, file.Length), new CaptureProgress(), CancellationToken.None);

        Assert.Equal(1, api.CreateCount);
        Assert.All(api.ConflictPolicies, value => Assert.Equal(UploadConflictPolicy.AutoRename, value));
    }

    [Fact]
    public async Task Multipart分片显式携带ContentLength和稳定上传参数()
    {
        using var http = new HttpTest();
        http.RespondWithJson(new { errno = 0, md5 = "abc" });
        var api = new BaiduUploadApi(new BaiduFlurlClients(new FlurlClientCache(), BaiduHttpEndpoints.Production));
        await using var content = new MemoryStream([1, 2, 3]);

        var result = await api.UploadSliceAsync("token", new UploadRoute(new Uri("https://d.pcs.baidu.com")),
            new RemotePath("/apps/test/中文 文件.bin"), "upload-id", 7, content, 3, CancellationToken.None);

        Assert.Equal("abc", result.Md5);
        http.ShouldHaveCalled("https://d.pcs.baidu.com/rest/2.0/pcs/superfile2*")
            .WithVerb(HttpMethod.Post)
            .WithQueryParam("method", "upload")
            .WithQueryParam("uploadid", "upload-id")
            .WithQueryParam("partseq", "7")
            .Times(1);
        Assert.NotNull(http.CallLog.Single().Request.Content!.Headers.ContentLength);
    }

    [Fact]
    public async Task 提交服务冻结账号代际与文件事实并生成Queued任务()
    {
        using var file = TemporaryFile.Create(23);
        var coordinator = new CaptureCoordinator();
        var service = new UploadSubmissionService(new AuthenticatedSession(), coordinator, new FixedClock());

        var id = await service.SubmitAsync(file.Path, new RemotePath("/apps/test/目录"), CancellationToken.None);

        var task = Assert.Single(coordinator.Snapshot);
        Assert.Equal(id, task.Id);
        Assert.Equal(TransferTaskStatus.Queued, task.Status);
        Assert.Equal(7, task.AccountGeneration);
        Assert.Equal(23, task.TotalBytes);
        Assert.EndsWith("/中文 文件.bin", task.Target, StringComparison.Ordinal);
    }

    [Fact]
    public async Task 账号代际变化时旧上传任务在访问文件前失败关闭()
    {
        using var file = TemporaryFile.Create(1);
        var api = new RecordingUploadApi();
        var executor = new BaiduUploadExecutor(new AuthenticatedSession(), api, new EmptyRemoteApi(), new RemoteDirectoryChangePublisher());
        var task = TaskFor(file.Path, 1) with { AccountGeneration = 6 };

        var exception = await Assert.ThrowsAsync<BaiduApiException>(() => executor.ExecuteAsync(task, new CaptureProgress(), CancellationToken.None));

        Assert.Equal(BaiduErrorCategory.Authentication, exception.Category);
        Assert.Empty(api.BlockMd5);
    }

    [Fact]
    public void 真实模块组合能够解析DocumentTool和上传执行器()
    {
        var registration = new TestRegistration();
        new BaiduDiskPluginModule().Configure(registration);
        registration.Services.AddSingleton<IPluginWindowInteraction, FakeWindowInteraction>();
        registration.Services.AddScoped<IDocumentLifetime, FakeDocumentLifetime>();
        using var provider = registration.Services.BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });
        using var scope = provider.CreateScope();

        Assert.NotNull(scope.ServiceProvider.GetRequiredService<BaiduDriveDocument>());
        Assert.NotNull(provider.GetRequiredService<TransferCenterToolViewModel>());
        Assert.Contains(provider.GetServices<ITransferTaskExecutor>(), value => value is BaiduUploadExecutor);
        Assert.Contains(registration.Tools, value => value.ToolTypeId == PluginIds.TransferCenterTool && value.CloseBehavior == ToolCloseBehavior.Hide);
    }

    private static TransferTaskRecord TaskFor(string path, long length)
    {
        var name = Path.GetFileName(path);
        var now = new DateTimeOffset(2026, 8, 29, 0, 0, 0, TimeSpan.Zero);
        return new TransferTaskRecord(Guid.NewGuid(), TransferDirection.Upload, "account", 7, name, path,
            "/apps/test/" + name, null, length, null, TransferTaskStatus.Running, 0, 0, 0, now, now, null, null);
    }

    private static string Md5(byte[] content) => Convert.ToHexString(MD5.HashData(content)).ToLowerInvariant();

    private sealed class RecordingUploadApi : IBaiduUploadApi
    {
        public IReadOnlyList<int>? MissingParts { get; init; }
        public bool RapidUpload { get; init; }
        public Action? AfterPrecreate { get; init; }
        public Exception? CreateFailure { get; init; }
        public RemotePath? CreatedPath { get; init; }
        public IReadOnlyList<string> BlockMd5 { get; private set; } = [];
        public List<int> UploadedParts { get; } = [];
        public List<(byte[] Content, string ExpectedMd5)> UploadedContents { get; } = [];
        public List<UploadConflictPolicy> ConflictPolicies { get; } = [];
        public int CreateCount;

        public Task<UploadRoute> LocateUploadAsync(string accessToken, RemotePath path, string uploadId, CancellationToken cancellationToken) =>
            Task.FromResult(new UploadRoute(new Uri("https://d.pcs.baidu.com")));

        public Task<UploadPrecreateResult> PrecreateAsync(string accessToken, RemotePath path, long size, IReadOnlyList<string> blockMd5, UploadConflictPolicy conflictPolicy, CancellationToken cancellationToken)
        {
            ConflictPolicies.Add(conflictPolicy);
            BlockMd5 = blockMd5;
            AfterPrecreate?.Invoke();
            return Task.FromResult(new UploadPrecreateResult("upload-id", MissingParts ?? Enumerable.Range(0, blockMd5.Count).ToArray(), RapidUpload));
        }

        public async Task<UploadSliceResult> UploadSliceAsync(string accessToken, UploadRoute route, RemotePath path, string uploadId, int partIndex, Stream content, long contentLength, CancellationToken cancellationToken)
        {
            using var memory = new MemoryStream();
            await content.CopyToAsync(memory, cancellationToken);
            Assert.Equal(contentLength, memory.Length);
            UploadedParts.Add(partIndex);
            UploadedContents.Add((memory.ToArray(), BlockMd5[partIndex]));
            return new UploadSliceResult(BlockMd5[partIndex]);
        }

        public Task<UploadedFile> CreateAsync(string accessToken, RemotePath path, long size, string uploadId, IReadOnlyList<string> blockMd5, UploadConflictPolicy conflictPolicy, CancellationToken cancellationToken)
        {
            ConflictPolicies.Add(conflictPolicy);
            CreateCount++;
            return CreateFailure is null
                ? Task.FromResult(new UploadedFile(42, CreatedPath ?? path, size, blockMd5.Count == 1 ? blockMd5[0] : null))
                : Task.FromException<UploadedFile>(CreateFailure);
        }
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

    private sealed class EmptyRemoteApi : IBaiduRemoteFileApi
    {
        public Task<RemotePage> ListAsync(string accessToken, RemotePath path, int start, int limit, RemoteSortField sort, bool descending, CancellationToken cancellationToken) =>
            Task.FromResult(new RemotePage([], start, limit, false));
    }

    private sealed class FixedRemoteApi(RemoteItem item) : IBaiduRemoteFileApi
    {
        public int CallCount;
        public Task<RemotePage> ListAsync(string accessToken, RemotePath path, int start, int limit, RemoteSortField sort, bool descending, CancellationToken cancellationToken)
        {
            CallCount++;
            return Task.FromResult(new RemotePage([item], start, limit, false));
        }
    }

    private sealed class CaptureProgress : IProgress<TransferProgress>
    {
        public void Report(TransferProgress value) { }
    }

    private sealed class FixedClock : IClock
    {
        public DateTimeOffset UtcNow => new(2026, 8, 29, 0, 0, 0, TimeSpan.Zero);
    }

    private sealed class CaptureCoordinator : IBaiduTransferCoordinator
    {
        private readonly List<TransferTaskRecord> _tasks = [];
        public IReadOnlyList<TransferTaskRecord> Snapshot => _tasks;
        public event EventHandler<IReadOnlyList<TransferTaskRecord>>? Changed { add { } remove { } }
        public Task StartAsync(CancellationToken cancellationToken) => Task.CompletedTask;
        public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
        public Task SubmitAsync(TransferTaskRecord task, CancellationToken cancellationToken) { _tasks.Add(task); return Task.CompletedTask; }
        public Task CancelAsync(Guid taskId, CancellationToken cancellationToken) => Task.CompletedTask;
        public Task RetryAsync(Guid taskId, CancellationToken cancellationToken) => Task.CompletedTask;
        public Task RemoveTerminalAsync(Guid taskId, CancellationToken cancellationToken) => Task.CompletedTask;
        public Task<TransferBatchResult> ClearTerminalAsync(TransferHistoryScope scope, CancellationToken cancellationToken) => Task.FromResult(new TransferBatchResult(0, 0, 0, 0));
        public Task<TransferBatchResult> CancelAllAsync(CancellationToken cancellationToken) => Task.FromResult(new TransferBatchResult(0, 0, 0, 0));
        public Task<TransferBatchResult> RetryAllAsync(CancellationToken cancellationToken) => Task.FromResult(new TransferBatchResult(0, 0, 0, 0));
    }

    private sealed class TemporaryFile : IDisposable
    {
        private TemporaryFile(string path, long length) { Path = path; Length = length; }
        public string Path { get; }
        public long Length { get; }
        public static TemporaryFile Create(int length)
        {
            var directory = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "BaiduDiskPlugin.G6", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            var path = System.IO.Path.Combine(directory, "中文 文件.bin");
            using var stream = File.Create(path);
            stream.SetLength(length);
            if (length > 0) { stream.Position = 0; stream.WriteByte(0x2A); }
            return new TemporaryFile(path, length);
        }
        public void Dispose() => Directory.Delete(System.IO.Path.GetDirectoryName(Path)!, recursive: true);
    }

    private sealed class TestRegistration : IPluginRegistration, IPluginIconRegistration
    {
        // V6.1：预览/测试只保留本次组合的纯图标数据；不使用 Host 的全局注册表或缓存。
        // 对重复名称和非法名称直接报错，避免预览吞掉正式 Host 会拒绝的声明。
        private readonly Dictionary<string, VectorIconDefinition> _previewIcons = new(StringComparer.Ordinal);
        public string AddIcon(string localName, VectorIconDefinition definition)
        {
            ArgumentNullException.ThrowIfNull(definition);
            if (localName is null || !System.Text.RegularExpressions.Regex.IsMatch(localName, @"\A[a-z][a-z0-9]*(?:-[a-z0-9]+)*\z"))
                throw new ArgumentException("图标名称必须使用小写字母、数字及单个连字符分段。", nameof(localName));
            var reference = $"plugin:{PluginId.Value}/{localName}";
            _previewIcons.Add(reference, definition);
            return reference;
        }


        public PluginId PluginId => PluginIds.Plugin;
        public IServiceCollection Services { get; } = new ServiceCollection();
        public List<ToolDescriptor> Tools { get; } = [];
        public void UseLifecycle<TLifecycle>() where TLifecycle : class, IPluginLifecycle => Services.AddSingleton<TLifecycle>();
        public void AddDocument<TDocument, TView>(DocumentDescriptor descriptor) where TDocument : class, IPluginDocument where TView : Control, new()
        { Services.AddScoped<TDocument>(); Services.AddTransient<TView>(); }
        public void AddPersistableDocument<TDocument, TView>(DocumentDescriptor descriptor) where TDocument : class, IPersistablePluginDocument where TView : Control, new()
        { Services.AddScoped<TDocument>(); Services.AddTransient<TView>(); }
        public void AddTool<TTool, TView>(ToolDescriptor descriptor) where TTool : class where TView : Control, new()
        { Tools.Add(descriptor); Services.AddSingleton<TTool>(); Services.AddTransient<TView>(); }
    }

    private sealed class FakeWindowInteraction : IPluginWindowInteraction
    {
        public Task<IReadOnlyList<string>> PickOpenFilesAsync(FilePickerOpenOptions options, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<string>>([]);
        public Task<string?> PickSaveFileAsync(FilePickerSaveOptions options, CancellationToken cancellationToken) => Task.FromResult<string?>(null);
        public Task<bool> TrySetClipboardTextAsync(string text, CancellationToken cancellationToken) => Task.FromResult(false);
    }

    private sealed class FakeDocumentLifetime : IDocumentLifetime
    {
        public CancellationToken ClosingToken => CancellationToken.None;
        public bool IsClosing => false;
    }
}
