using System.Net.Http;
using BaiduDiskPlugin.Application.Common;
using BaiduDiskPlugin.Domain.Errors;
using BaiduDiskPlugin.Application.Ports;
using BaiduDiskPlugin.Domain.RemoteFiles;
using BaiduDiskPlugin.Infrastructure.Http;
using Flurl.Http.Configuration;
using Flurl.Http.Testing;
using Xunit;

namespace BaiduDiskPlugin.Tests;

public sealed class G1DomainAndHttpTests
{
    [Theory]
    [InlineData("/", "/")]
    [InlineData("//应用//中文 文件", "/应用/中文 文件")]
    public void 远端路径统一标准化(string input, string expected) =>
        Assert.Equal(expected, new RemotePath(input).Value);

    [Theory]
    [InlineData("relative")]
    [InlineData("/a/../b")]
    [InlineData("/a\\b")]
    public void 远端路径拒绝不安全输入(string input) =>
        Assert.Throws<ArgumentException>(() => new RemotePath(input));

    [Fact]
    public async Task 设备码请求固定方法参数并映射有效期()
    {
        using var http = new HttpTest();
        http.RespondWithJson(new
        {
            device_code = "device-secret",
            user_code = "user-secret",
            verification_url = "https://example.test/verify",
            qrcode_url = "https://example.test/qr",
            expires_in = 1800,
            interval = 5
        });
        var api = new BaiduOAuthApi(CreateClients(), new FixedClock());

        var result = await api.RequestDeviceCodeAsync("app-key", CancellationToken.None);

        Assert.Equal("device-secret", result.DeviceCode);
        Assert.Equal(TimeSpan.FromSeconds(5), result.PollInterval);
        http.ShouldHaveCalled("https://openapi.baidu.com/oauth/2.0/device/code*")
            .WithVerb(HttpMethod.Get)
            .WithQueryParam("client_id", "app-key")
            .WithQueryParam("response_type", "device_code")
            .WithQueryParam("scope", "basic,netdisk")
            .Times(1);
    }

    [Fact]
    public async Task 中文目录由请求库编码且列表正确映射()
    {
        using var http = new HttpTest();
        http.RespondWithJson(new
        {
            errno = 0,
            list = new[]
            {
                new
                {
                    fs_id = 42,
                    path = "/应用/中文 文件.txt",
                    server_filename = "中文 文件.txt",
                    size = 12,
                    isdir = 0,
                    server_mtime = 1_700_000_000,
                    md5 = "abc"
                }
            }
        });
        var api = new BaiduRemoteFileApi(CreateClients());

        var page = await api.ListAsync(
            "access-secret",
            new RemotePath("/应用/中文 空格"),
            20,
            10,
            RemoteSortField.Name,
            false,
            CancellationToken.None);

        Assert.Single(page.Items);
        Assert.Equal("中文 文件.txt", page.Items[0].Name);
        http.ShouldHaveCalled("https://pan.baidu.com/rest/2.0/xpan/file*")
            .WithVerb(HttpMethod.Get)
            .WithQueryParam("method", "list")
            .WithQueryParam("dir", "/应用/中文 空格")
            .WithQueryParam("start", "20")
            .WithQueryParam("limit", "10")
            .Times(1);
    }

    [Fact]
    public async Task 远端错误映射后不泄露Token和dlink()
    {
        using var http = new HttpTest();
        http.RespondWithJson(
            new { errno = -6, errmsg = "access_token=top-secret&dlink=https://secret" },
            status: 401);
        var api = new BaiduAccountApi(CreateClients());

        var exception = await Assert.ThrowsAsync<BaiduApiException>(() =>
            api.GetAccountAsync("top-secret", CancellationToken.None));

        Assert.Equal(BaiduErrorCategory.Authentication, exception.Category);
        Assert.DoesNotContain("top-secret", exception.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain("https://secret", exception.ToString(), StringComparison.Ordinal);
    }

    private static BaiduFlurlClients CreateClients() =>
        new(new FlurlClientCache(), BaiduHttpEndpoints.Production);

    private sealed class FixedClock : IClock
    {
        public DateTimeOffset UtcNow { get; } = new(2026, 8, 29, 0, 0, 0, TimeSpan.Zero);
    }
}
