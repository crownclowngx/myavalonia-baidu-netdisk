using System.Net.Http;
using BaiduDiskPlugin.Domain.RemoteFiles;
using BaiduDiskPlugin.Infrastructure.Http;
using Flurl.Http.Configuration;
using Flurl.Http.Testing;
using Xunit;

namespace BaiduDiskPlugin.Tests;

public sealed class G14MetadataAndCategoryTests
{
    [Fact]
    public async Task 文件详情请求缩略图扩展但绝不请求Dlink()
    {
        using var http = new HttpTest();
        http.RespondWithJson(new
        {
            errno = 0,
            list = new[] { new { fs_id = 42, path = "/apps/test/image.jpg", server_filename = "image.jpg", size = 9,
                isdir = 0, server_ctime = 1, server_mtime = 2, md5 = "abc", category = 3, width = 800, height = 600,
                thumbs = new { url3 = "https://thumb.test/image.jpg" } } }
        });
        var api = CreateApi();

        var detail = Assert.Single(await api.GetDetailsAsync("token", [42], CancellationToken.None));

        Assert.Equal(RemoteFileCategory.Image, detail.Category);
        Assert.Equal(800, detail.Width);
        Assert.Equal("https://thumb.test/image.jpg", detail.ThumbnailUri!.AbsoluteUri);
        http.ShouldHaveCalled("https://pan.baidu.com/rest/2.0/xpan/multimedia*")
            .WithQueryParam("method", "filemetas").WithQueryParam("thumb", "1")
            .WithQueryParam("extra", "1").WithQueryParam("dlink", "0").Times(1);
    }

    [Fact]
    public async Task 分类列表固定RemoteRoot递归范围并映射轻量行()
    {
        using var http = new HttpTest();
        http.RespondWithJson(new { errno = 0, list = new[] { new { fs_id = 7, path = "/apps/test/a.pdf",
            server_filename = "a.pdf", size = 10, isdir = 0, server_mtime = 2, md5 = "abc" } } });
        var api = CreateApi();

        var page = await api.ListCategoryAsync("token", new RemotePath("/apps/test"), RemoteFileCategory.Document, "pdf", 0, 20, CancellationToken.None);

        Assert.Equal("a.pdf", Assert.Single(page.Items).Name);
        http.ShouldHaveCalled("https://pan.baidu.com/rest/2.0/xpan/multimedia*")
            .WithQueryParam("method", "categorylist").WithQueryParam("category", "4")
            .WithQueryParam("parent_path", "/apps/test").WithQueryParam("recursion", "1").WithQueryParam("ext", "pdf").Times(1);
    }

    [Fact]
    public async Task 分类计数映射已知类别并为缺失类别保留零值()
    {
        using var http = new HttpTest();
        http.RespondWithJson(new { errno = 0, info = new[] { new { category = 3, count = 12 } } });
        var counts = await CreateApi().GetCategoryCountsAsync("token", new RemotePath("/apps/test"), CancellationToken.None);

        Assert.Equal(12, counts.Values[RemoteFileCategory.Image]);
        Assert.Equal(0, counts.Values[RemoteFileCategory.Video]);
    }

    [Fact]
    public async Task 账号接口映射可选头像且不影响原字段()
    {
        using var http = new HttpTest();
        http.RespondWithJson(new { errno = 0, uk = 100, baidu_name = "测试", vip_type = 2, avatar_url = "https://avatar.test/a.png" });
        var api = new BaiduAccountApi(new BaiduFlurlClients(new FlurlClientCache(), BaiduHttpEndpoints.Production));

        var account = await api.GetAccountAsync("token", CancellationToken.None);

        Assert.Equal(2, account.VipType);
        Assert.Equal("https://avatar.test/a.png", account.AvatarUri!.AbsoluteUri);
    }

    [Fact]
    public async Task 容量接口映射Free并只暴露是否存在到期容量()
    {
        using var http = new HttpTest();
        http.RespondWithJson(new { errno = 0, total = 1000, used = 200, free = 800, expire = new[] { new { size = 10, time = 20 } } });
        var api = new BaiduAccountApi(new BaiduFlurlClients(new FlurlClientCache(), BaiduHttpEndpoints.Production));

        var quota = await api.GetQuotaAsync("token", CancellationToken.None);

        Assert.Equal(800, quota.FreeBytes);
        Assert.True(quota.HasExpiringQuota);
    }

    private static BaiduFileMetadataApi CreateApi() =>
        new(new BaiduFlurlClients(new FlurlClientCache(), BaiduHttpEndpoints.Production));
}
