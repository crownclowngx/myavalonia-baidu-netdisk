namespace BaiduDiskPlugin.Application.Common;

public interface IUiDispatcher
{
    bool CheckAccess();
    void Post(Action action);
}
