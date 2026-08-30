using BaiduDiskPlugin.Application.Common;
using BaiduDiskPlugin.Application.Ports;
using BaiduDiskPlugin.Application.RemoteFiles;
using BaiduDiskPlugin.Domain.Errors;
using BaiduDiskPlugin.Domain.RemoteFiles;
using BaiduDiskPlugin.Features.DriveBrowser;
using BaiduDiskPlugin.Infrastructure.Http;
using BaiduDiskPlugin.Plugin;
using Flurl.Http.Configuration;
using Flurl.Http.Testing;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace BaiduDiskPlugin.Tests;

public sealed class G18V2ExperimentalIntegrationTests
{
    [Theory]
    [InlineData(20011, BaiduErrorCategory.Quota)]
    [InlineData(20012, BaiduErrorCategory.RateLimited)]
    [InlineData(20013, BaiduErrorCategory.Permission)]
    public void 企业配额错误在统一解析器中保持稳定分类(int code, BaiduErrorCategory expected)
    {
        var exception = Assert.Throws<BaiduApiException>(() => BaiduApiErrorParser.ThrowIfError(code, null));
        Assert.Equal(expected, exception.Category);
    }

    [Fact]
    public void V2窄端口均由正式组合根提供()
    {
        var services = new ServiceCollection().AddBaiduDiskPluginServices();
        using var provider = services.BuildServiceProvider();

        Assert.NotNull(provider.GetRequiredService<IBaiduFileManagementApi>());
        Assert.NotNull(provider.GetRequiredService<IBaiduFileMetadataApi>());
        Assert.NotNull(provider.GetRequiredService<IBaiduFileSearchApi>());
        Assert.NotNull(provider.GetRequiredService<IBaiduSemanticSearchApi>());
        Assert.NotNull(provider.GetRequiredService<IRemoteFileCommandService>());
        Assert.NotNull(provider.GetRequiredService<IRemoteMetadataQueryService>());
        Assert.NotNull(provider.GetRequiredService<IRemoteSearchService>());
        Assert.NotNull(provider.GetRequiredService<ISemanticSearchService>());
    }

    [Fact]
    public void 搜索分类选项使用中文且覆盖全部领域分类()
    {
        var options = BaiduDriveDocument.DefaultSearchCategoryOptions;

        Assert.Equal(Enum.GetValues<RemoteFileCategory>(), options.Where(option => option.Category is not null).Select(option => option.Category!.Value));
        Assert.All(options, option => Assert.False(string.IsNullOrWhiteSpace(option.DisplayName)));
    }

    [Fact]
    public void 付费专项能力没有遗留生产端口或半成品入口()
    {
        var exportedNames = typeof(IBaiduRemoteFileApi).Assembly.ExportedTypes.Select(type => type.Name).ToArray();
        string[] forbidden = ["Share", "Recent", "Playlist", "CloudExtract", "Transcription", "Aiflow", "DeviceManagement", "NasService"];

        foreach (var fragment in forbidden)
            Assert.DoesNotContain(exportedNames, name => name.Contains(fragment, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Listall拒绝不前进的服务端游标()
    {
        using var http = new HttpTest();
        http.RespondWithJson(new { errno = 0, cursor = 9, has_more = 1, list = Array.Empty<object>() });
        var api = new BaiduFileSearchApi(new BaiduFlurlClients(new FlurlClientCache(), BaiduHttpEndpoints.Production));

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => api.ListAllAsync(
            "token", new RemotePath("/apps/test"), 9, 100, null, null, CancellationToken.None));

        Assert.Contains("游标", exception.Message, StringComparison.Ordinal);
    }
}
