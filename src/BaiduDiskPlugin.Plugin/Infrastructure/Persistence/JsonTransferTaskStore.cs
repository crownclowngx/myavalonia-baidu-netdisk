using System.Text.Json;
using BaiduDiskPlugin.Application.Authentication;
using BaiduDiskPlugin.Application.Transfers;
using BaiduDiskPlugin.Domain.Transfers;

namespace BaiduDiskPlugin.Infrastructure.Persistence;

internal sealed class JsonTransferTaskStore(IBaiduDiskDataPaths paths) : ITransferTaskStore
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web) { WriteIndented = true };
    private readonly SemaphoreSlim _gate = new(1, 1);

    public async Task<IReadOnlyList<TransferTaskRecord>> LoadAsync(CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (!File.Exists(paths.TransferTasksFile)) return [];
            try
            {
                await using var stream = File.OpenRead(paths.TransferTasksFile);
                var envelope = await JsonSerializer.DeserializeAsync<TaskEnvelope>(stream, Options, cancellationToken).ConfigureAwait(false);
                return envelope?.Version == 1 ? envelope.Tasks : [];
            }
            catch (Exception exception) when (exception is JsonException or IOException or UnauthorizedAccessException)
            {
                AtomicFile.IsolateCorrupt(paths.TransferTasksFile);
                return [];
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task SaveAsync(IReadOnlyCollection<TransferTaskRecord> tasks, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(tasks);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var ordered = tasks.OrderBy(task => task.CreatedAt).ToArray();
            var bytes = JsonSerializer.SerializeToUtf8Bytes(new TaskEnvelope(1, ordered), Options);
            await AtomicFile.WriteAsync(paths.TransferTasksFile, bytes, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    private sealed record TaskEnvelope(int Version, IReadOnlyList<TransferTaskRecord> Tasks);
}
