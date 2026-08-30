using BaiduDiskPlugin.Domain.RemoteFiles;

namespace BaiduDiskPlugin.Application.RemoteFiles;

/// <summary>
/// 提供当前产品约定的远端路径边界。浏览、搜索、上传以及文件管理统一依赖该接口，
/// 避免不同功能各自解释根目录后产生导航范围不一致。
/// </summary>
public interface IRemotePathScope
{
    RemotePath Root { get; }
    bool Contains(RemotePath path);
    void EnsureContains(RemotePath path);
}

/// <summary>以百度网盘真正的根目录 <c>/</c> 作为全部文件作用域。</summary>
/// <remarks>
/// 百度开放接口的目录参数使用绝对路径，<c>/</c> 代表用户网盘的“全部文件”。旧版本保存在设置中的
/// <c>/apps</c> 只作为历史序列化字段保留，不能再改变产品的浏览起点。这里不依赖账号设置，明确把
/// “使用哪个开放平台应用”与“用户从哪里开始浏览”分离，防止以后替换 AppKey 时再次缩小文件范围。
/// </remarks>
internal sealed class NetdiskRootPathScope : IRemotePathScope
{
    public RemotePath Root => RemotePath.Root;

    public bool Contains(RemotePath path)
    {
        ArgumentNullException.ThrowIfNull(path);
        // RemotePath 已保证路径是以 / 开头的规范绝对路径，因此全部合法实例都属于网盘根目录。
        return true;
    }

    public void EnsureContains(RemotePath path)
    {
        ArgumentNullException.ThrowIfNull(path);
        _ = Contains(path);
    }
}
