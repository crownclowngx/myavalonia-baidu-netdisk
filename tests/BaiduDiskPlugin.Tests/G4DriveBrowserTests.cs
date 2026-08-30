using Avalonia;
using Avalonia.Headless;
using BaiduDiskPlugin.Application.Authentication;
using BaiduDiskPlugin.Application.Common;
using BaiduDiskPlugin.Application.Ports;
using BaiduDiskPlugin.Domain.Accounts;
using BaiduDiskPlugin.Domain.RemoteFiles;
using BaiduDiskPlugin.Features.DriveBrowser;
using BaiduDiskPlugin.Features.Login;
using BaiduDiskPlugin.Application.Transfers;
using BaiduDiskPlugin.Application.RemoteFiles;
using BaiduDiskPlugin.Domain.Errors;
using MyAvaloniaManagement.PluginSdk;
using Xunit;

namespace BaiduDiskPlugin.Tests;

[Collection("Avalonia serial")]
public sealed class G4DriveBrowserTests
{
    [Fact]
    public async Task 未登录初始化不会访问网络并展示登录入口()
    {
        var api = new ControlledFileApi();
        using var document = CreateDocument(new FakeSession(authenticated: false), api);

        await document.InitializeAsync(new NewDocumentActivation("测试网盘"), CancellationToken.None);

        Assert.Equal(DriveBrowserState.AuthenticationRequired, document.State);
        Assert.Equal(0, api.CallCount);
        Assert.False(document.IsAuthenticated);
    }

    [Fact]
    public async Task 配置的RemoteRoot是首次加载与面包屑的唯一根节点()
    {
        var api = new PathRecordingFileApi();
        using var document = CreateDocument(new FakeSession(true, "/apps/test"), api);

        await document.InitializeAsync(new NewDocumentActivation("测试网盘"), CancellationToken.None);

        Assert.Equal("/apps/test", Assert.Single(api.Paths).Value);
        Assert.Equal("/apps/test", document.CurrentPath.Value);
        Assert.Equal("应用根目录", Assert.Single(document.Breadcrumbs).DisplayName);
        Assert.False(document.GoUpCommand.CanExecute(null));
    }

    [Fact]
    public async Task 导航在请求前拒绝RemoteRoot外路径()
    {
        var api = new PathRecordingFileApi();
        using var document = CreateDocument(new FakeSession(true, "/apps/test"), api);

        await Assert.ThrowsAsync<ArgumentException>(() => document.NavigateAsync(new RemotePath("/apps/testing")));

        Assert.Empty(api.Paths);
        Assert.Equal("/apps/test", document.CurrentPath.Value);
    }

    [Fact]
    public async Task 迟到响应不能覆盖较新的目录()
    {
        var api = new ControlledFileApi();
        using var document = CreateDocument(new FakeSession(authenticated: true), api);
        var oldLoad = document.NavigateAsync(new RemotePath("/old"));
        var oldCall = await api.TakeCallAsync();
        var newLoad = document.NavigateAsync(new RemotePath("/new"));
        var newCall = await api.TakeCallAsync();

        newCall.Complete(Page("/new", "new.txt"));
        await newLoad;
        oldCall.Complete(Page("/old", "old.txt"));
        await oldLoad;

        Assert.Equal("/new", document.CurrentPath.Value);
        Assert.Equal("new.txt", Assert.Single(document.Items).Name);
    }

    [Fact]
    public async Task 两个Document共享账号但路径和选择互不影响()
    {
        var session = new FakeSession(authenticated: true);
        var api = new ImmediateFileApi();
        using var first = CreateDocument(session, api);
        using var second = CreateDocument(session, api);

        await first.NavigateAsync(new RemotePath("/first"));
        await second.NavigateAsync(new RemotePath("/second"));
        first.SelectedItem = first.Items[0];

        Assert.Equal("/first", first.CurrentPath.Value);
        Assert.Equal("/second", second.CurrentPath.Value);
        Assert.NotNull(first.SelectedItem);
        Assert.Null(second.SelectedItem);
        session.SignOutForTest();
        Assert.False(first.IsAuthenticated);
        Assert.False(second.IsAuthenticated);
    }

    [Fact]
    public async Task 大目录投影保持完整且面包屑标准化()
    {
        var items = Enumerable.Range(0, 1000)
            .Select(index => Item($"/中文 空格/目录/file-{index}.bin", $"file-{index}.bin"))
            .ToArray();
        using var document = CreateDocument(new FakeSession(true), new FixedFileApi(new RemotePage(items, 0, 1000, false)));

        await document.NavigateAsync(new RemotePath("/中文 空格/目录"));

        Assert.Equal(1000, document.Items.Count);
        Assert.Equal(["根目录", "中文 空格", "目录"], document.Breadcrumbs.Select(value => value.DisplayName));
    }

    [Fact]
    public void Headless环境能够实例化真实View()
    {
        EnsureAvalonia();
        var view = new BaiduDriveView();
        Assert.NotNull(view);
    }

    [Fact]
    public async Task 上传完成只刷新路径匹配的Document()
    {
        var changes = new RemoteDirectoryChangePublisher();
        var api = new CountingFileApi();
        using var document = CreateDocument(new FakeSession(true), api, changes);
        await document.NavigateAsync(new RemotePath("/watched"));

        changes.Publish(new RemoteDirectoryChanged(new RemotePath("/other"), Guid.NewGuid()));
        Assert.Equal(1, api.CallCount);
        changes.Publish(new RemoteDirectoryChanged(new RemotePath("/watched"), Guid.NewGuid()));
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(2));
        while (api.CallCount < 2) await Task.Delay(10, timeout.Token);

        Assert.Equal(2, api.CallCount);
    }

    [Fact]
    public async Task 文件管理入口通过内联确认提交用户意图()
    {
        var commands = new RecordingFileCommands();
        using var document = CreateDocument(new FakeSession(true), new ScenarioFileApi(), fileCommands: commands);
        await document.NavigateAsync(RemotePath.Root);
        document.SelectedItem = document.Items.First(item => !item.Model.IsDirectory);

        document.RequestRenameCommand.Execute(null);
        document.FileOperationValue = "renamed.bin";
        await document.ConfirmFileOperationCommand.ExecuteAsync(null);

        Assert.Equal("/file.bin", commands.Source!.Value);
        Assert.Equal("renamed.bin", commands.Value);
        Assert.False(document.IsFileOperationPending);
    }

    [Fact]
    public async Task 分类视图复用列表且选择变化异步加载详情()
    {
        var metadata = new RecordingMetadataQueries();
        using var document = CreateDocument(new FakeSession(true), new ImmediateFileApi(), metadataQueries: metadata);

        await document.ShowCategoryCommand.ExecuteAsync(RemoteFileCategory.Image);
        document.SelectedItem = Assert.Single(document.Items);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(2));
        while (!document.HasSelectedDetails) await Task.Delay(10, timeout.Token);

        Assert.Equal(RemoteFileCategory.Image, document.ActiveCategory);
        Assert.Equal("图片", document.ActiveViewText);
        Assert.Equal("https://thumb.test/image.jpg", document.SelectedThumbnailUrl);
    }

    [Fact]
    public async Task 快速切换选择时迟到详情不能覆盖当前项目()
    {
        var metadata = new ControlledMetadataQueries();
        using var document = CreateDocument(new FakeSession(true), new ScenarioFileApi(), metadataQueries: metadata);
        await document.NavigateAsync(RemotePath.Root);
        document.SelectedItem = document.Items[0];
        var first = await metadata.TakeAsync();
        document.SelectedItem = document.Items[1];
        var second = await metadata.TakeAsync();

        second.Complete(DetailsFor(second.Item));
        first.Complete(DetailsFor(first.Item));
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(2));
        while (document.SelectedDetails?.FileSystemId != second.Item.FileSystemId) await Task.Delay(10, timeout.Token);

        Assert.Equal(second.Item.FileSystemId, document.SelectedDetails!.FileSystemId);
    }

    [Fact]
    public async Task 连续搜索只展示最后一次关键字结果()
    {
        var searches = new ControlledSearchQueries();
        using var document = CreateDocument(new FakeSession(true, "/apps/test"), new ImmediateFileApi(), searchQueries: searches);
        document.SearchKeyword = "旧关键字";
        var firstExecution = document.SearchCommand.ExecuteAsync(null);
        var first = await searches.TakeAsync();

        document.SearchKeyword = "新关键字";
        var secondExecution = document.SearchCommand.ExecuteAsync(null);
        var second = await searches.TakeAsync();
        second.Complete("new.txt");
        await secondExecution;
        first.Complete("old.txt");
        await firstExecution;

        Assert.Equal("new.txt", Assert.Single(document.Items).Name);
        Assert.Equal(DriveContentMode.KeywordSearch, document.ContentMode);
    }

    [Fact]
    public async Task 语义入口仅在探测可用后启用并展示限长摘要()
    {
        var hitItem = Item("/apps/test/report.pdf", "report.pdf");
        var semantic = new FixedSemanticSearchService(new SemanticSearchHit(hitItem, RemoteFileCategory.Document, "命中内容", "安全摘要", null));
        using var document = CreateDocument(new FakeSession(true, "/apps/test"), new ImmediateFileApi(), semanticSearch: semantic);

        Assert.False(document.IsSemanticSearchAvailable);
        await document.ProbeSemanticCapabilityCommand.ExecuteAsync(null);
        Assert.True(document.IsSemanticSearchAvailable);
        document.SemanticQuery = "预算报告";
        await document.SemanticSearchCommand.ExecuteAsync(null);
        document.SelectedItem = Assert.Single(document.Items);

        Assert.Equal(DriveContentMode.SemanticSearch, document.ContentMode);
        Assert.Equal("安全摘要", document.SelectedSemanticSummary);
    }

    [Fact]
    public async Task V2组合状态的派生文案和命令条件保持一致()
    {
        var searches = new ControlledSearchQueries();
        var semanticHit = new SemanticSearchHit(Item("/apps/test/report.pdf", "report.pdf"), RemoteFileCategory.Document, "内容", null, null);
        using var document = CreateDocument(new FakeSession(true, "/apps/test"),
            new FixedFileApi(new RemotePage([Item("/apps/test/file.bin", "file.bin")], 0, 100, false)),
            fileCommands: new RecordingFileCommands(), searchQueries: searches, semanticSearch: new FixedSemanticSearchService(semanticHit));
        await document.NavigateAsync(new RemotePath("/apps/test"));

        var directory = new RemoteItemRowViewModel(new RemoteItem(9, new RemotePath("/apps/test/folder"), "folder", 0, true, DateTimeOffset.UtcNow, null));
        var file = new RemoteItemRowViewModel(Item("/apps/test/file.bin", "file.bin"));
        Assert.Equal("文件夹", directory.TypeText);
        Assert.Equal("—", directory.SizeText);
        Assert.Equal("文件", file.TypeText);
        Assert.NotEqual("—", file.SizeText);

        document.SelectedItem = document.Items.First();
        Assert.True(document.CanManageSelected);
        foreach (var operation in Enum.GetValues<DriveFileOperation>())
        {
            document.PendingFileOperation = operation;
            _ = document.FileOperationTitle;
            _ = document.FileOperationHint;
        }

        document.State = DriveBrowserState.Loading;
        Assert.True(document.IsRefreshing);
        Assert.False(document.IsBlockingLoading);
        Assert.False(document.CanUpload);
        document.State = DriveBrowserState.Faulted;
        Assert.False(document.ShowBlockingFault);
        document.OperationNotice = "错误";
        document.OperationNoticeKind = DriveNoticeKind.Error;
        Assert.True(document.IsOperationNoticeError);
        document.OperationNoticeKind = DriveNoticeKind.Information;
        Assert.False(document.IsOperationNoticeError);

        foreach (var mode in Enum.GetValues<DriveContentMode>())
        {
            document.ContentMode = mode;
            Assert.False(string.IsNullOrWhiteSpace(document.ActiveViewText));
            Assert.False(string.IsNullOrWhiteSpace(document.EmptyStateTitle));
            Assert.False(string.IsNullOrWhiteSpace(document.FaultStateTitle));
        }

        document.SortField = RemoteSortField.Name;
        document.SortDescending = false;
        Assert.Equal("名称", document.SortText);
        Assert.Equal(" ↑", document.NameSortIndicator);
        document.SortDescending = true;
        Assert.Equal(" ↓", document.NameSortIndicator);
        document.SortField = RemoteSortField.Size;
        Assert.Equal("大小", document.SortText);
        Assert.Equal(" ↓", document.SizeSortIndicator);
        document.SortField = RemoteSortField.Time;
        Assert.Equal("修改时间", document.SortText);
        Assert.Equal(" ↓", document.TimeSortIndicator);

        document.SelectedDetails = new RemoteFileDetails(1, new RemotePath("/apps/test/image.png"), "image.png", 1, false,
            DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, null, RemoteFileCategory.Image, 800, 600, 90, new Uri("https://thumb.test/a.png"));
        Assert.Contains("800×600", document.DetailsSummary, StringComparison.Ordinal);
        Assert.Contains("1:30", document.DetailsSummary, StringComparison.Ordinal);
        Assert.True(document.HasSelectedThumbnail);

        document.SearchKeyword = "报告";
        document.SelectedSearchCategoryOption = BaiduDriveDocument.DefaultSearchCategoryOptions.Single(option => option.Category == RemoteFileCategory.Document);
        Assert.Equal(RemoteFileCategory.Document, document.SearchCategory);
        document.SelectedSearchCategoryOption = null;
        Assert.Null(document.SearchCategory);

        document.Account = null;
        Assert.Equal("未登录", document.AccountDisplayName);
        Assert.Equal("登录后显示容量", document.QuotaText);
        Assert.Equal(0, document.QuotaPercent);
        Assert.Equal(string.Empty, document.AccountAvatarText);
        Assert.Equal(string.Empty, document.QuotaExpiryText);
        document.Account = new AccountSnapshot("100", "带头像账号", 1, 100, 50, 2,
            new Uri("https://avatar.test/a.png"), 50, true);
        Assert.Equal("带头像账号", document.AccountDisplayName);
        Assert.Equal(50, document.QuotaPercent);
        Assert.Equal("头像信息可用", document.AccountAvatarText);
        Assert.Equal("含限时容量", document.QuotaExpiryText);

        document.SelectedDetails = null;
        Assert.Equal(string.Empty, document.DetailsSummary);
        Assert.False(document.HasSelectedThumbnail);
        document.SelectedItem = null;
        Assert.Equal("未选择项目", document.SelectionText);
        Assert.Equal("下载", document.PrimaryActionText);
    }

    [Fact]
    public async Task 浏览命令覆盖目录分页排序空态与错误态()
    {
        var api = new ScenarioFileApi();
        using var document = CreateDocument(new FakeSession(true), api);
        await document.NavigateAsync(RemotePath.Root);
        Assert.Equal(DriveBrowserState.Ready, document.State);
        Assert.True(document.HasNextPage);

        document.CycleSortCommand.Execute(null);
        Assert.Equal(RemoteSortField.Time, document.SortField);
        document.CycleSortCommand.Execute(null);
        Assert.Equal(RemoteSortField.Size, document.SortField);
        document.CycleSortCommand.Execute(null);
        Assert.Equal(RemoteSortField.Name, document.SortField);
        document.ToggleSortDirectionCommand.Execute(null);
        Assert.True(document.SortDescending);

        document.SelectedItem = document.Items.Single(item => item.Model.IsDirectory);
        await document.OpenSelectedCommand.ExecuteAsync(null);
        Assert.Equal("/folder", document.CurrentPath.Value);
        await document.GoUpCommand.ExecuteAsync(null);
        Assert.Equal("/", document.CurrentPath.Value);
        await document.NextPageCommand.ExecuteAsync(null);
        Assert.True(document.Start > 0);
        await document.PreviousPageCommand.ExecuteAsync(null);
        Assert.Equal(0, document.Start);

        await document.NavigateAsync(new RemotePath("/empty"));
        Assert.True(document.IsEmpty);
        await document.NavigateAsync(new RemotePath("/failure"));
        Assert.True(document.IsFaulted);
        Assert.Contains("安全错误", document.StatusMessage, StringComparison.Ordinal);
    }

    [Fact]
    public async Task 后台完成的目录加载只通过UiDispatcher更新绑定状态()
    {
        var api = new ControlledFileApi();
        var dispatcher = new QueuedDispatcher();
        using var document = CreateDocument(new FakeSession(true), api, dispatcher: dispatcher);

        // 模拟登录弹窗结束后延续在线程池的历史故障路径。网络调用可以在后台发生，但 Loading、
        // 集合投影和命令通知在 Dispatcher 排队前都不允许直接修改。
        var loading = Task.Run(() => document.NavigateAsync(new RemotePath("/after-login")));
        var call = await api.TakeCallAsync();

        Assert.Equal(DriveBrowserState.Idle, document.State);
        Assert.True(dispatcher.PendingCount > 0);
        dispatcher.Drain();
        Assert.Equal(DriveBrowserState.Loading, document.State);

        call.Complete(Page("/after-login", "item.bin"));
        await loading;
        Assert.Equal(DriveBrowserState.Loading, document.State);
        dispatcher.Drain();

        Assert.Equal(DriveBrowserState.Ready, document.State);
        Assert.Equal("item.bin", Assert.Single(document.Items).Name);
    }

    [Fact]
    public async Task 账号认证事件在Ui投影完成后自动刷新目录()
    {
        var session = new FakeSession(false);
        var api = new ControlledFileApi();
        var dispatcher = new QueuedDispatcher();
        using var document = CreateDocument(session, api, dispatcher: dispatcher);

        Assert.True(document.IsAuthenticationRequired);
        session.SignInForTest();

        // 发布线程只允许排队；在 UI 消费账号快照之前，Document 仍保持原来的未登录投影。
        Assert.False(document.IsAuthenticated);
        dispatcher.Drain();
        Assert.True(document.IsAuthenticated);
        Assert.Equal(DriveBrowserState.Loading, document.State);

        var call = await api.TakeCallAsync();
        call.Complete(Page("/", "after-login.bin"));
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(2));
        while (dispatcher.PendingCount == 0) await Task.Delay(10, timeout.Token);
        dispatcher.Drain();

        Assert.Equal(DriveBrowserState.Ready, document.State);
        Assert.Equal("after-login.bin", Assert.Single(document.Items).Name);
    }

    [Fact]
    public async Task 表头排序会使用默认方向从第一页重新请求()
    {
        var api = new SortRecordingFileApi();
        using var document = CreateDocument(new FakeSession(true), api);
        await document.InitializeAsync(new NewDocumentActivation("测试"), CancellationToken.None);
        await document.NextPageCommand.ExecuteAsync(null);

        await document.SortCommand.ExecuteAsync(RemoteSortField.Time);

        var call = api.Calls[^1];
        Assert.Equal(RemoteSortField.Time, call.Sort);
        Assert.True(call.Descending);
        Assert.Equal(0, call.Start);
        Assert.Equal(" ↓", document.TimeSortIndicator);
    }

    [Fact]
    public async Task 失败导航不污染后退历史且后退恢复上一个成功目录()
    {
        using var document = CreateDocument(new FakeSession(true), new HistoryFileApi());
        await document.InitializeAsync(new NewDocumentActivation("测试"), CancellationToken.None);
        await document.NavigateAsync(new RemotePath("/one"));
        await document.NavigateAsync(new RemotePath("/two"));
        await document.NavigateAsync(new RemotePath("/failure"));

        Assert.True(document.IsFaulted);
        await document.GoBackCommand.ExecuteAsync(null);

        Assert.Equal("/one", document.CurrentPath.Value);
        Assert.True(document.CanGoBack);
    }

    [Fact]
    public async Task 上传通知不覆盖当前页面状态且可独立关闭()
    {
        var picker = new FixedFilePicker("C:\\tests\\upload.bin");
        using var document = CreateDocument(new FakeSession(true), new ImmediateFileApi(), picker: picker);
        await document.InitializeAsync(new NewDocumentActivation("测试"), CancellationToken.None);

        await document.UploadCommand.ExecuteAsync(null);

        Assert.Equal(DriveBrowserState.Ready, document.State);
        Assert.True(document.HasOperationNotice);
        Assert.Contains("上传队列", document.OperationNotice, StringComparison.Ordinal);
        document.DismissNoticeCommand.Execute(null);
        Assert.False(document.HasOperationNotice);
    }

    [Fact]
    public async Task 激活文件提交下载且复制路径使用窄剪贴板端口()
    {
        var download = new RecordingDownloadSubmission();
        var clipboard = new RecordingClipboard();
        using var document = CreateDocument(new FakeSession(true), new ImmediateFileApi(),
            savePicker: new FixedSaveFilePicker("C:\\tests\\download.bin"), download: download, clipboard: clipboard);
        await document.InitializeAsync(new NewDocumentActivation("测试"), CancellationToken.None);
        document.SelectedItem = Assert.Single(document.Items);

        Assert.True(document.CanDownload);
        Assert.Equal("下载", document.PrimaryActionText);
        await document.ActivateSelectedCommand.ExecuteAsync(null);
        Assert.NotNull(download.File);
        Assert.Equal(DriveBrowserState.Ready, document.State);
        Assert.Contains("下载队列", document.OperationNotice, StringComparison.Ordinal);

        await document.CopySelectedPathCommand.ExecuteAsync(null);
        Assert.Equal(document.SelectedItem!.Model.Path.Value, clipboard.Value);
        Assert.Equal("网盘路径已复制。", document.OperationNotice);
    }

    [Fact]
    public async Task 文件夹激活与账号容量排序投影均可读()
    {
        using var document = CreateDocument(new FakeSession(true), new ScenarioFileApi());
        await document.InitializeAsync(new NewDocumentActivation("测试"), CancellationToken.None);
        document.SelectedItem = document.Items.Single(item => item.Model.IsDirectory);

        Assert.Equal("打开文件夹", document.PrimaryActionText);
        Assert.Equal("测试账号", document.AccountDisplayName);
        Assert.Contains("B", document.QuotaText, StringComparison.Ordinal);
        Assert.InRange(document.QuotaPercent, 0, 100);
        await document.ActivateSelectedCommand.ExecuteAsync(null);
        Assert.Equal("/folder", document.CurrentPath.Value);
    }

    private static readonly object AvaloniaGate = new();
    private static bool _avaloniaInitialized;

    private static void EnsureAvalonia()
    {
        lock (AvaloniaGate)
        {
            if (_avaloniaInitialized) return;
            if (Avalonia.Application.Current is null)
                AppBuilder.Configure<TestApplication>()
                    .UseHeadless(new AvaloniaHeadlessPlatformOptions())
                    .SetupWithoutStarting();
            _avaloniaInitialized = true;
        }
    }

    private static BaiduDriveDocument CreateDocument(
        FakeSession session,
        IBaiduRemoteFileApi api,
        IRemoteDirectoryChangePublisher? changes = null,
        IUiDispatcher? dispatcher = null,
        ILocalFilePicker? picker = null,
        ILocalSaveFilePicker? savePicker = null,
        IDownloadSubmissionService? download = null,
        IClipboardService? clipboard = null,
        IRemoteFileCommandService? fileCommands = null,
        IRemoteMetadataQueryService? metadataQueries = null,
        IRemoteSearchService? searchQueries = null,
        ISemanticSearchService? semanticSearch = null) =>
        new(session, api, new FakeLoginDialog(), dispatcher ?? new ImmediateDispatcher(), new FakeLifetime(),
            picker ?? new EmptyFilePicker(), new NoopUploadSubmission(), changes ?? new RemoteDirectoryChangePublisher(),
            savePicker ?? new EmptySaveFilePicker(), download ?? new NoopDownloadSubmission(), clipboard,
            fileCommands: fileCommands, metadataQueries: metadataQueries, searchQueries: searchQueries, semanticSearch: semanticSearch);

    private static RemotePage Page(string path, string name) => new([Item($"{path}/{name}", name)], 0, 100, false);

    private static RemoteItem Item(string path, string name) => new(
        name.GetHashCode(StringComparison.Ordinal),
        new RemotePath(path),
        name,
        10,
        false,
        new DateTimeOffset(2026, 8, 29, 0, 0, 0, TimeSpan.Zero),
        "abc");

    private sealed class TestApplication : Avalonia.Application;

    private sealed class ImmediateDispatcher : IUiDispatcher
    {
        public bool CheckAccess() => true;
        public void Post(Action action) => action();
    }

    private sealed class QueuedDispatcher : IUiDispatcher
    {
        private readonly System.Collections.Concurrent.ConcurrentQueue<Action> _actions = new();

        public int PendingCount => _actions.Count;
        public bool CheckAccess() => false;
        public void Post(Action action) => _actions.Enqueue(action);

        public void Drain()
        {
            while (_actions.TryDequeue(out var action)) action();
        }
    }

    private sealed class FakeLifetime : IDocumentLifetime
    {
        public CancellationToken ClosingToken => CancellationToken.None;
        public bool IsClosing => false;
    }

    private sealed class FakeLoginDialog : ILoginDialogService
    {
        public Task<bool> ShowAsync(CancellationToken cancellationToken) => Task.FromResult(false);
    }

    private sealed class EmptyFilePicker : ILocalFilePicker
    {
        public Task<string?> PickSingleFileAsync(CancellationToken cancellationToken) => Task.FromResult<string?>(null);
    }

    private sealed class FixedFilePicker(string path) : ILocalFilePicker
    {
        public Task<string?> PickSingleFileAsync(CancellationToken cancellationToken) => Task.FromResult<string?>(path);
    }

    private sealed class NoopUploadSubmission : IUploadSubmissionService
    {
        public Task<Guid> SubmitAsync(string localPath, RemotePath remoteDirectory, CancellationToken cancellationToken) => Task.FromResult(Guid.NewGuid());
    }

    private sealed class EmptySaveFilePicker : ILocalSaveFilePicker
    {
        public Task<string?> PickSavePathAsync(string suggestedFileName, CancellationToken cancellationToken) => Task.FromResult<string?>(null);
    }

    private sealed class FixedSaveFilePicker(string path) : ILocalSaveFilePicker
    {
        public Task<string?> PickSavePathAsync(string suggestedFileName, CancellationToken cancellationToken) => Task.FromResult<string?>(path);
    }

    private sealed class NoopDownloadSubmission : IDownloadSubmissionService
    {
        public Task<Guid> SubmitAsync(RemoteItem remoteFile, string localPath, CancellationToken cancellationToken) => Task.FromResult(Guid.NewGuid());
    }

    private sealed class RecordingDownloadSubmission : IDownloadSubmissionService
    {
        public RemoteItem? File;
        public Task<Guid> SubmitAsync(RemoteItem remoteFile, string localPath, CancellationToken cancellationToken)
        {
            File = remoteFile;
            return Task.FromResult(Guid.NewGuid());
        }
    }

    private sealed class RecordingClipboard : IClipboardService
    {
        public string? Value;
        public Task<bool> TryCopyAsync(string text, CancellationToken cancellationToken) { Value = text; return Task.FromResult(true); }
    }

    private sealed class RecordingFileCommands : IRemoteFileCommandService
    {
        public RemotePath? Source;
        public string? Value;
        public Task<RemoteItem> CreateDirectoryAsync(RemotePath parent, string name, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<RemoteFileOperationResult> RenameAsync(RemotePath source, string newName, CancellationToken cancellationToken)
        {
            Source = source; Value = newName;
            return Task.FromResult(new RemoteFileOperationResult(source, source.Parent!.Combine(newName)));
        }
        public Task<RemoteFileOperationResult> CopyAsync(RemotePath source, RemotePath destination, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<RemoteFileOperationResult> MoveAsync(RemotePath source, RemotePath destination, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task DeleteAsync(RemotePath source, CancellationToken cancellationToken) => throw new NotSupportedException();
    }

    private sealed class RecordingMetadataQueries : IRemoteMetadataQueryService
    {
        private static readonly RemoteItem Image = Item("/image.jpg", "image.jpg");
        public Task<RemoteFileDetails> GetDetailsAsync(RemoteItem item, CancellationToken cancellationToken) => Task.FromResult(
            new RemoteFileDetails(item.FileSystemId, item.Path, item.Name, item.Size, false, DateTimeOffset.UtcNow,
                DateTimeOffset.UtcNow, item.Md5, RemoteFileCategory.Image, 800, 600, null, new Uri("https://thumb.test/image.jpg")));
        public Task<RemotePage> ListCategoryAsync(RemoteFileCategory category, string? extension, int start, int limit, CancellationToken cancellationToken) =>
            Task.FromResult(new RemotePage([Image], start, limit, false));
        public Task<RemoteCategoryCounts> GetCategoryCountsAsync(CancellationToken cancellationToken) =>
            Task.FromResult(new RemoteCategoryCounts(new Dictionary<RemoteFileCategory, long> { [RemoteFileCategory.Image] = 1 }));
    }

    private sealed class ControlledMetadataQueries : IRemoteMetadataQueryService
    {
        private readonly System.Threading.Channels.Channel<DetailsCall> _calls = System.Threading.Channels.Channel.CreateUnbounded<DetailsCall>();
        public Task<RemoteFileDetails> GetDetailsAsync(RemoteItem item, CancellationToken cancellationToken)
        {
            var call = new DetailsCall(item);
            _calls.Writer.TryWrite(call);
            return call.Task;
        }
        public ValueTask<DetailsCall> TakeAsync() => _calls.Reader.ReadAsync();
        public Task<RemotePage> ListCategoryAsync(RemoteFileCategory category, string? extension, int start, int limit, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<RemoteCategoryCounts> GetCategoryCountsAsync(CancellationToken cancellationToken) => throw new NotSupportedException();
    }

    private sealed class ControlledSearchQueries : IRemoteSearchService
    {
        private readonly System.Threading.Channels.Channel<SearchCall> _calls = System.Threading.Channels.Channel.CreateUnbounded<SearchCall>();
        public RemoteSessionIndexSnapshot? CurrentIndex => null;

        public Task<RemoteSearchPage> SearchAsync(RemotePath directory, string keyword, bool recursive, RemoteFileCategory? category,
            int page, int limit, CancellationToken cancellationToken)
        {
            var call = new SearchCall(directory, keyword, page, limit);
            _calls.Writer.TryWrite(call);
            return call.Task;
        }

        public ValueTask<SearchCall> TakeAsync() => _calls.Reader.ReadAsync();
        public Task<RemoteSessionIndexSnapshot> BuildNextIndexPageAsync(int limit, DateTimeOffset? createdAfter, DateTimeOffset? modifiedAfter, CancellationToken cancellationToken) => throw new NotSupportedException();
        public IReadOnlyList<RemoteItem> SearchIndex(string keyword) => [];
        public void InvalidateIndex() { }
    }

    private sealed class SearchCall(RemotePath directory, string keyword, int page, int limit)
    {
        private readonly TaskCompletionSource<RemoteSearchPage> _completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public RemotePath Directory { get; } = directory;
        public string Keyword { get; } = keyword;
        public Task<RemoteSearchPage> Task => _completion.Task;
        public void Complete(string name) => _completion.TrySetResult(new RemoteSearchPage(
            [Item($"/apps/test/{name}", name)], page, limit, false));
    }

    private sealed class FixedSemanticSearchService(SemanticSearchHit hit) : ISemanticSearchService
    {
        public SemanticSearchCapability Capability { get; private set; }
        public Task<SemanticSearchCapability> ProbeAsync(CancellationToken cancellationToken)
        {
            Capability = SemanticSearchCapability.Available;
            return Task.FromResult(Capability);
        }
        public Task<IReadOnlyList<SemanticSearchHit>> SearchAsync(string query, RemoteFileCategory? category, int limit, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<SemanticSearchHit>>([hit]);
    }

    private sealed class DetailsCall(RemoteItem item)
    {
        private readonly TaskCompletionSource<RemoteFileDetails> _completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public RemoteItem Item { get; } = item;
        public Task<RemoteFileDetails> Task => _completion.Task;
        public void Complete(RemoteFileDetails details) => _completion.TrySetResult(details);
    }

    private static RemoteFileDetails DetailsFor(RemoteItem item) => new(item.FileSystemId, item.Path, item.Name, item.Size,
        item.IsDirectory, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, item.Md5, null, null, null, null, null);

    private sealed class FakeSession(bool authenticated, string remoteRoot = "/") : IBaiduAccountSession
    {
        private AccountSessionSnapshot _snapshot = authenticated
            ? AuthenticatedSnapshot(remoteRoot)
            : new AccountSessionSnapshot(AccountSessionState.SignedOut, new BaiduApplicationSettings("app", remoteRoot, true), null, null);
        public AccountSessionSnapshot Snapshot => _snapshot;
        public event EventHandler<AccountSessionSnapshot>? Changed;
        public Task InitializeAsync(CancellationToken cancellationToken) => Task.CompletedTask;
        public Task TryRestoreAccountAsync(CancellationToken cancellationToken) => Task.CompletedTask;
        public Task ConfigureAsync(BaiduApplicationSettings settings, string secretKey, CredentialPersistenceMode mode, CancellationToken cancellationToken) => Task.CompletedTask;
        public Task AcceptTokensAsync(TokenSet tokens, CancellationToken cancellationToken) => Task.CompletedTask;
        public Task<T> ExecuteAsync<T>(Func<string, CancellationToken, Task<T>> operation, bool replayAllowed, CancellationToken cancellationToken) => operation("token", cancellationToken);
        public Task SignOutAsync(CancellationToken cancellationToken) { SignOutForTest(); return Task.CompletedTask; }
        public void SignOutForTest()
        {
            _snapshot = _snapshot with { State = AccountSessionState.SignedOut, Account = null };
            Changed?.Invoke(this, _snapshot);
        }
        public void SignInForTest()
        {
            _snapshot = AuthenticatedSnapshot(remoteRoot);
            Changed?.Invoke(this, _snapshot);
        }
        private static AccountSessionSnapshot AuthenticatedSnapshot(string configuredRoot) => new(
            AccountSessionState.Authenticated,
            new BaiduApplicationSettings("app", configuredRoot, true),
            new AccountSnapshot("100", "测试账号", 1, 1000, 200, 1),
            null);
    }

    private sealed class ControlledFileApi : IBaiduRemoteFileApi
    {
        private readonly System.Threading.Channels.Channel<Call> _calls = System.Threading.Channels.Channel.CreateUnbounded<Call>();
        public int CallCount;
        public Task<RemotePage> ListAsync(string accessToken, RemotePath path, int start, int limit, RemoteSortField sort, bool descending, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref CallCount);
            var call = new Call();
            _calls.Writer.TryWrite(call);
            return call.Task;
        }
        public ValueTask<Call> TakeCallAsync() => _calls.Reader.ReadAsync();
        public sealed class Call
        {
            private readonly TaskCompletionSource<RemotePage> _completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
            public Task<RemotePage> Task => _completion.Task;
            public void Complete(RemotePage page) => _completion.TrySetResult(page);
        }
    }

    private sealed class ImmediateFileApi : IBaiduRemoteFileApi
    {
        public Task<RemotePage> ListAsync(string accessToken, RemotePath path, int start, int limit, RemoteSortField sort, bool descending, CancellationToken cancellationToken) =>
            Task.FromResult(Page(path.Value, path.Value.Trim('/').NullIfEmpty("root") + ".txt"));
    }

    private sealed class FixedFileApi(RemotePage page) : IBaiduRemoteFileApi
    {
        public Task<RemotePage> ListAsync(string accessToken, RemotePath path, int start, int limit, RemoteSortField sort, bool descending, CancellationToken cancellationToken) => Task.FromResult(page);
    }

    private sealed class CountingFileApi : IBaiduRemoteFileApi
    {
        public int CallCount;
        public Task<RemotePage> ListAsync(string accessToken, RemotePath path, int start, int limit, RemoteSortField sort, bool descending, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref CallCount);
            return Task.FromResult(Page(path.Value, "item.bin"));
        }
    }

    private sealed class PathRecordingFileApi : IBaiduRemoteFileApi
    {
        public List<RemotePath> Paths { get; } = [];

        public Task<RemotePage> ListAsync(string accessToken, RemotePath path, int start, int limit, RemoteSortField sort, bool descending, CancellationToken cancellationToken)
        {
            Paths.Add(path);
            return Task.FromResult(new RemotePage([], start, limit, false));
        }
    }

    private sealed class SortRecordingFileApi : IBaiduRemoteFileApi
    {
        public List<(RemoteSortField Sort, bool Descending, int Start)> Calls { get; } = [];
        public Task<RemotePage> ListAsync(string accessToken, RemotePath path, int start, int limit, RemoteSortField sort, bool descending, CancellationToken cancellationToken)
        {
            Calls.Add((sort, descending, start));
            return Task.FromResult(new RemotePage([Item("/file.bin", "file.bin")], start, limit, start == 0));
        }
    }

    private sealed class HistoryFileApi : IBaiduRemoteFileApi
    {
        public Task<RemotePage> ListAsync(string accessToken, RemotePath path, int start, int limit, RemoteSortField sort, bool descending, CancellationToken cancellationToken)
        {
            if (path.Value == "/failure") throw new BaiduApiException(BaiduErrorCategory.TransientNetwork, "安全错误");
            return Task.FromResult(Page(path.Value, path.Value.Trim('/').NullIfEmpty("root") + ".bin"));
        }
    }

    private sealed class ScenarioFileApi : IBaiduRemoteFileApi
    {
        public Task<RemotePage> ListAsync(string accessToken, RemotePath path, int start, int limit, RemoteSortField sort, bool descending, CancellationToken cancellationToken)
        {
            if (path.Value == "/failure") throw new BaiduApiException(BaiduErrorCategory.TransientNetwork, "安全错误");
            if (path.Value == "/empty") return Task.FromResult(new RemotePage([], start, limit, false));
            if (path.Value == "/folder") return Task.FromResult(new RemotePage([Item("/folder/inside.bin", "inside.bin")], start, limit, false));
            var directory = new RemoteItem(100, new RemotePath("/folder"), "folder", 0, true, DateTimeOffset.UtcNow, null);
            return Task.FromResult(new RemotePage([directory, Item("/file.bin", "file.bin")], start, limit, start == 0));
        }
    }
}

[CollectionDefinition("Avalonia serial", DisableParallelization = true)]
public sealed class AvaloniaSerialCollection;
