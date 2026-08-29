using BaiduDiskPlugin.Constants;
using Xunit;

namespace BaiduDiskPlugin.Tests;

public sealed class BaselineTests
{
    [Fact]
    public void 稳定身份属于插件命名空间()
    {
        Assert.StartsWith(PluginIds.Plugin.Value, PluginIds.DriveBrowserDocument.Value);
        Assert.StartsWith(PluginIds.Plugin.Value, PluginIds.TransferCenterTool.Value);
    }
}
