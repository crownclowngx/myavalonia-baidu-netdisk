using BaiduDiskPlugin.Domain.RemoteFiles;

namespace BaiduDiskPlugin.Application.Transfers;

public interface ILocalSaveFilePicker
{
    Task<string?> PickSavePathAsync(string suggestedFileName, CancellationToken cancellationToken);
}

public interface ILocalDirectoryLauncher
{
    Task OpenContainingDirectoryAsync(string filePath, CancellationToken cancellationToken);
}

public interface IDownloadSubmissionService
{
    Task<Guid> SubmitAsync(RemoteItem remoteFile, string localPath, CancellationToken cancellationToken);
}
