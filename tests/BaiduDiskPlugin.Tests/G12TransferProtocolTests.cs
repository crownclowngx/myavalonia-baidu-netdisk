using System.Net;
using System.Net.Http;
using BaiduDiskPlugin.Application.Common;
using BaiduDiskPlugin.Application.Transfers;
using BaiduDiskPlugin.Domain.Accounts;
using BaiduDiskPlugin.Domain.Errors;
using BaiduDiskPlugin.Domain.RemoteFiles;
using BaiduDiskPlugin.Infrastructure.Http;
using Flurl.Http.Configuration;
using Flurl.Http.Testing;
using Xunit;

namespace BaiduDiskPlugin.Tests;

public sealed class G12TransferProtocolTests
{
    [Theory]
    [InlineData(0, 4, 4)]
    [InlineData(1, 16, 10)]
    [InlineData(2, 32, 20)]
    [InlineData(99, 4, 4)]
    public void 上传计划按会员等级保守冻结分片和上限(int vipType, int expectedPartMiB, int expectedMaxGiB)
    {
        var account = new AccountSnapshot("account", "测试", vipType, 1, 0, 1);

        var plan = new UploadPlanFactory().Create(account, 1);

        Assert.Equal(expectedPartMiB * 1024 * 1024, plan.PartSize);
        Assert.Equal(expectedMaxGiB * 1024L * 1024 * 1024, plan.MaximumFileSize);
        Assert.Equal(1024, plan.MaximumParts);
    }

    [Fact]
    public void 普通账号超出4GiB时在读取文件前拒绝()
    {
        var account = new AccountSnapshot("account", "测试", 0, 1, 0, 1);

        var exception = Assert.Throws<InvalidOperationException>(() =>
            new UploadPlanFactory().Create(account, 4L * 1024 * 1024 * 1024 + 1));

        Assert.Contains("4 GiB", exception.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("https://d.pcs.baidu.com", true)]
    [InlineData("https://upload.pcs.baidu.com", true)]
    [InlineData("http://d.pcs.baidu.com", false)]
    [InlineData("https://pcs.baidu.com.evil.test", false)]
    public async Task LocateUpload只接受官方Https主机(string server, bool accepted)
    {
        using var http = new HttpTest();
        http.RespondWithJson(new { errno = 0, servers = new[] { server } });
        var api = CreateUploadApi();

        if (accepted)
        {
            var route = await api.LocateUploadAsync("token", new RemotePath("/apps/test/file.bin"), "upload-id", CancellationToken.None);
            Assert.Equal(server, route.Server.AbsoluteUri.TrimEnd('/'));
        }
        else
        {
            var exception = await Assert.ThrowsAsync<BaiduApiException>(() =>
                api.LocateUploadAsync("token", new RemotePath("/apps/test/file.bin"), "upload-id", CancellationToken.None));
            Assert.Equal(BaiduErrorCategory.Permission, exception.Category);
        }
    }

    [Fact]
    public async Task Range下载只在206与匹配ContentRange时允许追加()
    {
        using var http = new HttpTest();
        http.RespondWith("tail", (int)HttpStatusCode.PartialContent, new { Content_Range = "bytes 3-6/7" });
        var api = new BaiduDownloadApi(new BaiduFlurlClients(new FlurlClientCache(), BaiduHttpEndpoints.Production));

        var opened = await api.OpenReadAsync("token", new Uri("https://download.test/file"), 3, CancellationToken.None);
        await using var content = opened.Content;
        using var reader = new StreamReader(content);

        Assert.Equal("tail", await reader.ReadToEndAsync());
        Assert.True(opened.IsPartial);
        Assert.Equal(3, opened.StartOffset);
        http.ShouldHaveCalled("https://download.test/file*")
            .WithHeader("Range", "bytes=3-")
            .WithVerb(HttpMethod.Get)
            .Times(1);
    }

    [Fact]
    public async Task Range请求收到200时明确回退为从零开始()
    {
        using var http = new HttpTest();
        http.RespondWith("whole");
        var api = new BaiduDownloadApi(new BaiduFlurlClients(new FlurlClientCache(), BaiduHttpEndpoints.Production));

        var opened = await api.OpenReadAsync("token", new Uri("https://download.test/file"), 3, CancellationToken.None);
        await opened.Content.DisposeAsync();

        Assert.False(opened.IsPartial);
        Assert.Equal(0, opened.StartOffset);
    }

    private static BaiduUploadApi CreateUploadApi() =>
        new(new BaiduFlurlClients(new FlurlClientCache(), BaiduHttpEndpoints.Production));
}
