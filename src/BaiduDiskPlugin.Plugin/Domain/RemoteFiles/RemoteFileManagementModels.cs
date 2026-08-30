namespace BaiduDiskPlugin.Domain.RemoteFiles;

public enum RemoteFileOperation { Copy, Move, Rename, Delete }
public enum RemoteFileConflictPolicy { Fail, AutoRename, Overwrite }

public sealed record RemoteFileOperationRequest(
    RemoteFileOperation Operation,
    RemotePath Source,
    RemotePath? DestinationDirectory = null,
    string? NewName = null,
    RemoteFileConflictPolicy ConflictPolicy = RemoteFileConflictPolicy.Fail);

public sealed record RemoteFileOperationResult(RemotePath Source, RemotePath? ActualPath);
