using BaiduDiskPlugin.Application.Authentication;

namespace BaiduDiskPlugin.Standalone;

/// <summary>把 Standalone 的临时状态限制在系统临时目录，避免预览程序读写正式插件的用户数据。</summary>
internal sealed class StandaloneDataPaths : IBaiduDiskDataPaths
{
    public string DataDirectory { get; } = Path.Combine(Path.GetTempPath(), "BaiduDiskPlugin-Standalone", Environment.ProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture));
    public string SettingsFile => Path.Combine(DataDirectory, "settings.json");
    public string CredentialFile => Path.Combine(DataDirectory, "credentials.dat");
    public string TransferTasksFile => Path.Combine(DataDirectory, "transfers.json");
}
