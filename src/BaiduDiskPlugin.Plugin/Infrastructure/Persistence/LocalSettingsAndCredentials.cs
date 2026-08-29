using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using BaiduDiskPlugin.Application.Authentication;
using BaiduDiskPlugin.Domain.Accounts;

namespace BaiduDiskPlugin.Infrastructure.Persistence;

internal sealed class BaiduDiskDataPaths : IBaiduDiskDataPaths
{
    public BaiduDiskDataPaths()
        : this(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData))
    {
    }

    internal BaiduDiskDataPaths(string localApplicationData)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(localApplicationData);
        DataDirectory = Path.Combine(
            localApplicationData,
            "MyAvaloniaManagement",
            "Plugins",
            "myavalonia.plugin.baidu.netdisk");
    }

    public string DataDirectory { get; }
    public string SettingsFile => Path.Combine(DataDirectory, "settings.json");
    public string CredentialFile => Path.Combine(DataDirectory, "credentials.bin");
    public string TransferTasksFile => Path.Combine(DataDirectory, "transfers.json");
}

internal static class AtomicFile
{
    /// <summary>将内容写入同目录临时文件并强制落盘，再原子替换目标。</summary>
    /// <remarks>
    /// 临时文件与目标同目录可避免跨卷移动。异常时只删除本次生成的精确临时文件，
    /// 不扫描、不清理目录中的其他内容，防止误删用户数据。
    /// </remarks>
    public static async Task WriteAsync(string targetPath, ReadOnlyMemory<byte> bytes, CancellationToken cancellationToken)
    {
        var directory = Path.GetDirectoryName(targetPath) ?? throw new InvalidOperationException("目标文件缺少目录。");
        Directory.CreateDirectory(directory);
        var temporaryPath = targetPath + ".tmp-" + Guid.NewGuid().ToString("N");
        try
        {
            await using (var stream = new FileStream(
                temporaryPath,
                FileMode.CreateNew,
                FileAccess.Write,
                FileShare.None,
                4096,
                FileOptions.Asynchronous | FileOptions.WriteThrough))
            {
                await stream.WriteAsync(bytes, cancellationToken).ConfigureAwait(false);
                await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
                stream.Flush(flushToDisk: true);
            }

            File.Move(temporaryPath, targetPath, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporaryPath)) File.Delete(temporaryPath);
        }
    }

    public static string IsolateCorrupt(string path)
    {
        var isolated = path + ".corrupt-" + DateTimeOffset.UtcNow.ToString("yyyyMMddHHmmssfff", System.Globalization.CultureInfo.InvariantCulture);
        File.Move(path, isolated, overwrite: false);
        return isolated;
    }
}

internal sealed class JsonApplicationSettingsStore(IBaiduDiskDataPaths paths) : IBaiduApplicationSettingsStore
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    public async Task<BaiduApplicationSettings?> LoadAsync(CancellationToken cancellationToken)
    {
        if (!File.Exists(paths.SettingsFile)) return null;
        try
        {
            await using var stream = File.OpenRead(paths.SettingsFile);
            var envelope = await JsonSerializer.DeserializeAsync<SettingsEnvelope>(stream, JsonOptions, cancellationToken).ConfigureAwait(false);
            return envelope?.Version == 1 ? envelope.Settings : null;
        }
        catch (Exception exception) when (exception is JsonException or IOException or UnauthorizedAccessException)
        {
            AtomicFile.IsolateCorrupt(paths.SettingsFile);
            return null;
        }
    }

    public Task SaveAsync(BaiduApplicationSettings settings, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var bytes = JsonSerializer.SerializeToUtf8Bytes(new SettingsEnvelope(1, settings), JsonOptions);
        return AtomicFile.WriteAsync(paths.SettingsFile, bytes, cancellationToken);
    }

    public Task ClearAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (File.Exists(paths.SettingsFile)) File.Delete(paths.SettingsFile);
        return Task.CompletedTask;
    }

    private sealed record SettingsEnvelope(int Version, BaiduApplicationSettings Settings);
}

internal interface ICredentialProtector
{
    bool IsAvailable { get; }
    byte[] Protect(ReadOnlySpan<byte> plaintext);
    byte[] Unprotect(ReadOnlySpan<byte> protectedBytes);
}

internal sealed class CurrentUserDpapiCredentialProtector : ICredentialProtector
{
    private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("myavalonia.plugin.baidu.netdisk.credentials.v1");

    public bool IsAvailable => OperatingSystem.IsWindows();

    public byte[] Protect(ReadOnlySpan<byte> plaintext)
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("当前系统不支持 Windows CurrentUser DPAPI。");
        return ProtectedData.Protect(plaintext.ToArray(), Entropy, DataProtectionScope.CurrentUser);
    }

    public byte[] Unprotect(ReadOnlySpan<byte> protectedBytes)
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("当前系统不支持 Windows CurrentUser DPAPI。");
        return ProtectedData.Unprotect(protectedBytes.ToArray(), Entropy, DataProtectionScope.CurrentUser);
    }
}

internal sealed class BaiduCredentialStore(IBaiduDiskDataPaths paths, ICredentialProtector protector) : IBaiduCredentialStore
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private BaiduCredentialEnvelope? _sessionCredentials;

    public bool IsProtectedPersistenceAvailable => protector.IsAvailable;

    public async Task<BaiduCredentialEnvelope?> LoadAsync(CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_sessionCredentials is not null) return _sessionCredentials;
            if (!File.Exists(paths.CredentialFile)) return null;
            if (!protector.IsAvailable) return null;
            try
            {
                var protectedBytes = await File.ReadAllBytesAsync(paths.CredentialFile, cancellationToken).ConfigureAwait(false);
                var plaintext = protector.Unprotect(protectedBytes);
                try
                {
                    return JsonSerializer.Deserialize<BaiduCredentialEnvelope>(plaintext);
                }
                finally
                {
                    CryptographicOperations.ZeroMemory(plaintext);
                }
            }
            catch (Exception exception) when (exception is CryptographicException or JsonException or IOException)
            {
                AtomicFile.IsolateCorrupt(paths.CredentialFile);
                return null;
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task SaveAsync(BaiduCredentialEnvelope credentials, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(credentials);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (credentials.PersistenceMode == CredentialPersistenceMode.SessionOnly)
            {
                _sessionCredentials = credentials;
                if (File.Exists(paths.CredentialFile)) File.Delete(paths.CredentialFile);
                return;
            }

            if (!protector.IsAvailable)
            {
                throw new InvalidOperationException("受保护凭据存储不可用。");
            }

            var plaintext = JsonSerializer.SerializeToUtf8Bytes(credentials);
            try
            {
                var protectedBytes = protector.Protect(plaintext);
                await AtomicFile.WriteAsync(paths.CredentialFile, protectedBytes, cancellationToken).ConfigureAwait(false);
                CryptographicOperations.ZeroMemory(protectedBytes);
                _sessionCredentials = null;
            }
            finally
            {
                CryptographicOperations.ZeroMemory(plaintext);
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task ClearAsync(CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            _sessionCredentials = null;
            if (File.Exists(paths.CredentialFile)) File.Delete(paths.CredentialFile);
        }
        finally
        {
            _gate.Release();
        }
    }
}
