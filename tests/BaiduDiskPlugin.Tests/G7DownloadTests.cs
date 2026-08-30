using System.Net.Http;
using System.Net;
using System.Net.Sockets;
using System.Text;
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
using BaiduDiskPlugin.Features.TransferCenter;
using Flurl.Http.Configuration;
using Flurl.Http.Testing;
using Xunit;

namespace BaiduDiskPlugin.Tests;

public sealed class G7DownloadTests
{
    [Fact]
    public async Task 流式下载校验后原子发布且不遗留Part()
    {
        using var directory = new TemporaryDirectory();
        var content = CreateContent(350_000);
        var target = Path.Combine(directory.Path, "中文 文件.bin");
        var api = new RecordingDownloadApi(content);
        var executor = new BaiduDownloadExecutor(new AuthenticatedSession(), api);

        await executor.ExecuteAsync(TaskFor(target, content), new CaptureProgress(), CancellationToken.None);

        Assert.Equal(content, await File.ReadAllBytesAsync(target));
        Assert.Empty(Directory.GetFiles(directory.Path, "*.part"));
        Assert.True(api.Stream!.MaximumRequestedBytes <= BaiduDownloadExecutor.BufferSize);
    }

    [Fact]
    public async Task 已有文件永不覆盖并自动使用编号名称()
    {
        using var directory = new TemporaryDirectory();
        var target = Path.Combine(directory.Path, "file.bin");
        await File.WriteAllTextAsync(target, "original");
        var content = CreateContent(32);
        var executor = new BaiduDownloadExecutor(new AuthenticatedSession(), new RecordingDownloadApi(content));

        await executor.ExecuteAsync(TaskFor(target, content), new CaptureProgress(), CancellationToken.None);

        Assert.Equal("original", await File.ReadAllTextAsync(target));
        Assert.Equal(content, await File.ReadAllBytesAsync(Path.Combine(directory.Path, "file (1).bin")));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task 长度或Md5错误均不发布最终文件(bool wrongLength)
    {
        using var directory = new TemporaryDirectory();
        var content = CreateContent(100);
        var target = Path.Combine(directory.Path, "bad.bin");
        var api = new RecordingDownloadApi(content)
        {
            MetadataSize = wrongLength ? 101 : content.Length,
            MetadataMd5 = wrongLength ? Md5(content) : "00000000000000000000000000000000"
        };
        var task = TaskFor(target, content) with
        {
            TotalBytes = api.MetadataSize,
            ExpectedMd5 = api.MetadataMd5
        };
        var executor = new BaiduDownloadExecutor(new AuthenticatedSession(), api);

        var exception = await Assert.ThrowsAsync<BaiduApiException>(() => executor.ExecuteAsync(task, new CaptureProgress(), CancellationToken.None));

        Assert.Equal(BaiduErrorCategory.Integrity, exception.Category);
        Assert.False(File.Exists(target));
        Assert.Empty(Directory.GetFiles(directory.Path, "*.part"));
    }

    [Fact]
    public async Task 服务端Md5不是标准十六进制时只执行长度硬校验()
    {
        using var directory = new TemporaryDirectory();
        var content = CreateContent(100);
        var target = Path.Combine(directory.Path, "invalid-server-md5.bin");
        var invalidMd5 = "b3ca495e4mb94a152b58cd69c4c5857b";
        var api = new RecordingDownloadApi(content) { MetadataMd5 = invalidMd5 };
        var task = TaskFor(target, content) with { ExpectedMd5 = invalidMd5 };
        var executor = new BaiduDownloadExecutor(new AuthenticatedSession(), api);

        await executor.ExecuteAsync(task, new CaptureProgress(), CancellationToken.None);

        Assert.Equal(content, await File.ReadAllBytesAsync(target));
        Assert.Empty(Directory.GetFiles(directory.Path, "*.part"));
    }

    [Fact]
    public async Task 取消会保留受任务命名的临时文件且不发布最终文件()
    {
        using var directory = new TemporaryDirectory();
        using var cancellation = new CancellationTokenSource();
        var content = CreateContent(300_000);
        var target = Path.Combine(directory.Path, "cancel.bin");
        var api = new RecordingDownloadApi(content) { CancelSource = cancellation };
        var executor = new BaiduDownloadExecutor(new AuthenticatedSession(), api);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => executor.ExecuteAsync(TaskFor(target, content), new CaptureProgress(), cancellation.Token));

        Assert.False(File.Exists(target));
        Assert.Single(Directory.GetFiles(directory.Path, "*.part"));
    }

    [Fact]
    public async Task 显式重试会重新获取dlink而不会复用上次链接()
    {
        using var directory = new TemporaryDirectory();
        var content = CreateContent(20);
        var target = Path.Combine(directory.Path, "retry.bin");
        var api = new RecordingDownloadApi(content) { FailFirstOpen = true };
        var executor = new BaiduDownloadExecutor(new AuthenticatedSession(), api);
        var task = TaskFor(target, content);

        await Assert.ThrowsAsync<HttpRequestException>(() => executor.ExecuteAsync(task, new CaptureProgress(), CancellationToken.None));
        await executor.ExecuteAsync(task, new CaptureProgress(), CancellationToken.None);

        Assert.Equal(2, api.MetadataCount);
        Assert.Equal(2, api.OpenCount);
        Assert.Equal(content, await File.ReadAllBytesAsync(target));
        Assert.DoesNotContain("download-secret", System.Text.Json.JsonSerializer.Serialize(task), StringComparison.Ordinal);
    }

    [Fact]
    public async Task 可信Part在显式重试时从已有长度继续并完成全文件校验()
    {
        using var directory = new TemporaryDirectory();
        var content = CreateContent(300_000);
        var target = Path.Combine(directory.Path, "resume.bin");
        var task = TaskFor(target, content);
        var part = Path.Combine(directory.Path, $".{Path.GetFileName(target)}.{task.Id:N}.part");
        await File.WriteAllBytesAsync(part, content[..100_000]);
        var api = new RecordingDownloadApi(content);
        var executor = new BaiduDownloadExecutor(new AuthenticatedSession(), api);

        await executor.ExecuteAsync(task, new CaptureProgress(), CancellationToken.None);

        Assert.Equal([100_000L], api.RequestedOffsets);
        Assert.Equal(content, await File.ReadAllBytesAsync(target));
        Assert.False(File.Exists(part));
    }

    [Fact]
    public async Task 下载适配器固定UserAgent并只在请求期注入Token()
    {
        using var http = new HttpTest();
        http.RespondWith("payload");
        var api = new BaiduDownloadApi(new BaiduFlurlClients(new FlurlClientCache(), BaiduHttpEndpoints.Production));

        var opened = await api.OpenReadAsync("access-secret", new Uri("https://download.test/file?dlink=one-time"), 0, CancellationToken.None);
        await using var stream = opened.Content;
        using var reader = new StreamReader(stream);
        Assert.Equal("payload", await reader.ReadToEndAsync());
        http.ShouldHaveCalled("https://download.test/file*")
            .WithVerb(HttpMethod.Get)
            .WithHeader("User-Agent", "pan.baidu.com")
            .WithQueryParam("access_token", "access-secret")
            .Times(1);
    }

    [Fact]
    public async Task Filemetas不含文件名时仍映射一次性dlink且固定查询参数()
    {
        using var http = new HttpTest();
        http.RespondWithJson(new
        {
            errno = 0,
            // 真实服务并不保证 filemetas 返回 server_filename。名称已经在目录列表和任务提交阶段冻结，
            // 下载适配器只应要求 fs_id、size 与 dlink 等下载链必要字段。
            list = new[] { new { fs_id = 42, size = 9, md5 = "0123456789abcdef0123456789abcdef", dlink = "https://download.test/one-time" } }
        });
        var api = new BaiduDownloadApi(new BaiduFlurlClients(new FlurlClientCache(), BaiduHttpEndpoints.Production));

        var metadata = await api.GetMetadataAsync("access-secret", 42, CancellationToken.None);

        Assert.Equal(42, metadata.FileSystemId);
        Assert.Equal(9, metadata.Size);
        Assert.Equal("0123456789abcdef0123456789abcdef", metadata.Md5);
        Assert.Equal("https://download.test/one-time", metadata.DownloadUri.AbsoluteUri);
        http.ShouldHaveCalled("https://pan.baidu.com/rest/2.0/xpan/multimedia*")
            .WithQueryParam("method", "filemetas")
            .WithQueryParam("fsids", "[42]")
            .WithQueryParam("dlink", "1")
            .Times(1);
    }

    [Fact]
    public async Task 下载错误异常不保留dlink或AccessToken()
    {
        using var http = new HttpTest();
        http.RespondWith("access_token=access-secret&dlink=https://download-secret", 403);
        var api = new BaiduDownloadApi(new BaiduFlurlClients(new FlurlClientCache(), BaiduHttpEndpoints.Production));

        var exception = await Assert.ThrowsAsync<BaiduApiException>(() =>
            api.OpenReadAsync("access-secret", new Uri("https://download.test/download-secret"), 0, CancellationToken.None));

        Assert.DoesNotContain("access-secret", exception.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain("download-secret", exception.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Loopback重定向仍以流方式读取最终响应()
    {
        await using var server = new RedirectLoopbackServer("redirect-payload");
        var api = new BaiduDownloadApi(new BaiduFlurlClients(new FlurlClientCache(), BaiduHttpEndpoints.Production));

        var opened = await api.OpenReadAsync("access-secret", server.StartUri, 0, CancellationToken.None);
        await using var stream = opened.Content;
        using var reader = new StreamReader(stream);
        Assert.Equal("redirect-payload", await reader.ReadToEndAsync());
        await server.Completion.WaitAsync(TimeSpan.FromSeconds(2));

        Assert.Equal(2, server.RequestLines.Count);
        Assert.Contains("access_token=access-secret", server.RequestLines[0], StringComparison.Ordinal);
        Assert.Contains("/payload", server.RequestLines[1], StringComparison.Ordinal);
        Assert.Contains("access_token=access-secret", server.RequestLines[1], StringComparison.Ordinal);
        Assert.Equal(["pan.baidu.com", "pan.baidu.com"], server.UserAgents);
    }

    [Fact]
    public async Task 下载提交冻结远端事实与用户选择的最终路径()
    {
        using var directory = new TemporaryDirectory();
        var coordinator = new CaptureCoordinator();
        var service = new DownloadSubmissionService(new AuthenticatedSession(), coordinator, new FixedClock());
        var remote = new RemoteItem(42, new RemotePath("/apps/test/file.bin"), "file.bin", 9, false,
            FixedClock.Value, "0123456789abcdef0123456789abcdef");
        var target = Path.Combine(directory.Path, "save.bin");

        var id = await service.SubmitAsync(remote, target, CancellationToken.None);

        var task = Assert.Single(coordinator.Snapshot);
        Assert.Equal(id, task.Id);
        Assert.Equal(42, task.RemoteFileSystemId);
        Assert.Equal(Path.GetFullPath(target), task.Target);
        Assert.Equal("0123456789abcdef0123456789abcdef", task.ExpectedMd5);
    }

    [Fact]
    public async Task 下载提交不会持久化格式无效的Md5()
    {
        using var directory = new TemporaryDirectory();
        var coordinator = new CaptureCoordinator();
        var service = new DownloadSubmissionService(new AuthenticatedSession(), coordinator, new FixedClock());
        var remote = new RemoteItem(42, new RemotePath("/apps/test/file.bin"), "file.bin", 9, false,
            FixedClock.Value, "b3ca495e4mb94a152b58cd69c4c5857b");

        await service.SubmitAsync(remote, Path.Combine(directory.Path, "save.bin"), CancellationToken.None);

        Assert.Null(Assert.Single(coordinator.Snapshot).ExpectedMd5);
    }

    [Fact]
    public async Task 已完成下载任务可以从Tool打开所在目录()
    {
        using var directory = new TemporaryDirectory();
        var target = Path.Combine(directory.Path, "done.bin");
        var task = TaskFor(target, []) with { Status = TransferTaskStatus.Completed };
        var launcher = new CaptureDirectoryLauncher();
        var coordinator = new CaptureCoordinator([task]);
        using var tool = new TransferCenterToolViewModel(coordinator, new ImmediateDispatcher(), launcher, new ErrorPresentationService());
        tool.ShowCompletedCommand.Execute(null);
        var row = Assert.Single(tool.Items);

        await row.OpenDirectoryCommand.ExecuteAsync(null);

        Assert.True(row.CanOpenDirectory);
        Assert.Equal(target, launcher.OpenedPath);
    }

    private static TransferTaskRecord TaskFor(string target, byte[] content)
    {
        var now = FixedClock.Value;
        return new TransferTaskRecord(Guid.NewGuid(), TransferDirection.Download, "account", 7, Path.GetFileName(target),
            "/apps/test/file.bin", target, 42, content.Length, Md5(content), TransferTaskStatus.Running,
            0, 0, 0, now, now, null, null);
    }

    private static byte[] CreateContent(int length)
    {
        var result = new byte[length];
        for (var index = 0; index < result.Length; index++) result[index] = (byte)(index % 251);
        return result;
    }

    private static string Md5(byte[] content) => Convert.ToHexString(MD5.HashData(content)).ToLowerInvariant();

    private sealed class RecordingDownloadApi(byte[] content) : IBaiduDownloadApi
    {
        public long MetadataSize { get; init; } = content.Length;
        public string? MetadataMd5 { get; init; } = Md5(content);
        public CancellationTokenSource? CancelSource { get; init; }
        public bool FailFirstOpen { get; init; }
        public int MetadataCount;
        public int OpenCount;
        public List<long> RequestedOffsets { get; } = [];
        public TrackingMemoryStream? Stream;
        public Task<DownloadMetadata> GetMetadataAsync(string accessToken, long fileSystemId, CancellationToken cancellationToken)
        {
            var call = Interlocked.Increment(ref MetadataCount);
            return Task.FromResult(new DownloadMetadata(fileSystemId, MetadataSize, MetadataMd5,
                new Uri($"https://download.test/download-secret-{call}")));
        }
        public Task<DownloadOpenResult> OpenReadAsync(string accessToken, Uri downloadUri, long startOffset, CancellationToken cancellationToken)
        {
            var call = Interlocked.Increment(ref OpenCount);
            RequestedOffsets.Add(startOffset);
            if (FailFirstOpen && call == 1) throw new HttpRequestException("链接已过期。");
            var remaining = content[(int)Math.Min(startOffset, content.Length)..];
            Stream = CancelSource is null ? new TrackingMemoryStream(remaining) : new CancelAfterFirstReadStream(remaining, CancelSource);
            return Task.FromResult(new DownloadOpenResult(Stream, startOffset, startOffset > 0));
        }
    }

    private class TrackingMemoryStream(byte[] content) : MemoryStream(content, writable: false)
    {
        public int MaximumRequestedBytes;
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            MaximumRequestedBytes = Math.Max(MaximumRequestedBytes, buffer.Length);
            return base.ReadAsync(buffer, cancellationToken);
        }
    }

    private sealed class CancelAfterFirstReadStream(byte[] content, CancellationTokenSource cancellation) : TrackingMemoryStream(content)
    {
        private bool _first = true;
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            var read = await base.ReadAsync(buffer, cancellationToken);
            if (_first) { _first = false; cancellation.Cancel(); }
            return read;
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

    private sealed class CaptureProgress : IProgress<TransferProgress>
    {
        public void Report(TransferProgress value) { }
    }

    private sealed class FixedClock : IClock
    {
        public static DateTimeOffset Value { get; } = new(2026, 8, 29, 0, 0, 0, TimeSpan.Zero);
        public DateTimeOffset UtcNow => Value;
    }

    private sealed class CaptureCoordinator : IBaiduTransferCoordinator
    {
        private readonly List<TransferTaskRecord> _tasks;
        public CaptureCoordinator(IEnumerable<TransferTaskRecord>? tasks = null) => _tasks = tasks?.ToList() ?? [];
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

    private sealed class ImmediateDispatcher : IUiDispatcher
    {
        public bool CheckAccess() => true;
        public void Post(Action action) => action();
    }

    private sealed class CaptureDirectoryLauncher : ILocalDirectoryLauncher
    {
        public string? OpenedPath;
        public Task OpenContainingDirectoryAsync(string filePath, CancellationToken cancellationToken)
        {
            OpenedPath = filePath;
            return Task.CompletedTask;
        }
    }

    private sealed class TemporaryDirectory : IDisposable
    {
        public TemporaryDirectory()
        {
            Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "BaiduDiskPlugin.G7", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Path);
        }
        public string Path { get; }
        public void Dispose() => Directory.Delete(Path, recursive: true);
    }

    private sealed class RedirectLoopbackServer : IAsyncDisposable
    {
        private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
        private readonly string _payload;
        public RedirectLoopbackServer(string payload)
        {
            _payload = payload;
            _listener.Start();
            var endpoint = (IPEndPoint)_listener.LocalEndpoint;
            StartUri = new Uri($"http://127.0.0.1:{endpoint.Port}/start?dlink=one-time");
            Completion = RunAsync(endpoint.Port);
        }
        public Uri StartUri { get; }
        public Task Completion { get; }
        public List<string> RequestLines { get; } = [];
        public List<string> UserAgents { get; } = [];

        private async Task RunAsync(int port)
        {
            for (var index = 0; index < 2; index++)
            {
                using var client = await _listener.AcceptTcpClientAsync();
                await using var stream = client.GetStream();
                using var reader = new StreamReader(stream, Encoding.ASCII, leaveOpen: true);
                RequestLines.Add(await reader.ReadLineAsync() ?? string.Empty);
                string? line;
                string? userAgent = null;
                while (!string.IsNullOrEmpty(line = await reader.ReadLineAsync()))
                {
                    if (line.StartsWith("User-Agent:", StringComparison.OrdinalIgnoreCase))
                        userAgent = line["User-Agent:".Length..].Trim();
                }
                UserAgents.Add(userAgent ?? string.Empty);
                byte[] body;
                string header;
                if (index == 0)
                {
                    body = [];
                    header = $"HTTP/1.1 302 Found\r\nLocation: http://127.0.0.1:{port}/payload\r\nContent-Length: 0\r\nConnection: close\r\n\r\n";
                }
                else
                {
                    body = Encoding.UTF8.GetBytes(_payload);
                    header = $"HTTP/1.1 200 OK\r\nContent-Length: {body.Length}\r\nConnection: close\r\n\r\n";
                }
                await stream.WriteAsync(Encoding.ASCII.GetBytes(header));
                if (body.Length > 0) await stream.WriteAsync(body);
                await stream.FlushAsync();
            }
        }

        public async ValueTask DisposeAsync()
        {
            _listener.Stop();
            try { await Completion.ConfigureAwait(false); }
            catch (SocketException) { }
        }
    }
}
