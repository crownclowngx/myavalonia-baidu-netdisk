using BaiduDiskPlugin.Application.Authentication;
using BaiduDiskPlugin.Domain.RemoteFiles;

namespace BaiduDiskPlugin.Application.RemoteFiles;

/// <summary>
/// 提供当前账号配置的远端路径边界。浏览、上传以及后续所有写操作都必须依赖同一边界，
/// 避免各功能自行解释 <c>RemoteRoot</c> 后产生不一致的越界行为。
/// </summary>
public interface IRemotePathScope
{
    RemotePath Root { get; }
    bool Contains(RemotePath path);
    void EnsureContains(RemotePath path);
}

/// <summary>从账号会话读取最新 RemoteRoot 的作用域实现。</summary>
internal sealed class AccountRemotePathScope(IBaiduAccountSession session) : IRemotePathScope
{
    public RemotePath Root
    {
        get
        {
            var configuredRoot = session.Snapshot.Settings?.RemoteRoot;
            if (string.IsNullOrWhiteSpace(configuredRoot))
                throw new InvalidOperationException("尚未配置百度网盘应用根目录。");

            try
            {
                return new RemotePath(configuredRoot);
            }
            catch (ArgumentException exception)
            {
                throw new InvalidOperationException("百度网盘应用根目录配置无效，请重新配置。", exception);
            }
        }
    }

    public bool Contains(RemotePath path)
    {
        ArgumentNullException.ThrowIfNull(path);
        var root = Root;
        return root == RemotePath.Root
            || path == root
            || path.Value.StartsWith(root.Value + "/", StringComparison.Ordinal);
    }

    public void EnsureContains(RemotePath path)
    {
        ArgumentNullException.ThrowIfNull(path);
        if (!Contains(path))
            throw new ArgumentException($"远端路径必须位于应用根目录 {Root.Value} 内。", nameof(path));
    }
}
