using System.Text.Json;
using Table.Core.Api;

namespace Table.Core.Transfer;

/// <summary>Durable transfer state: a sidecar JSON beside each temp file, recovered by directory scan (client DESIGN §3 — no database).</summary>
public sealed class TransferStore
{
    private const string TempExtension = ".part";
    private const string SidecarExtension = ".json";

    public TransferStore(string stateDirectory)
    {
        TmpDirectory = Path.Combine(stateDirectory, "tmp");
        Directory.CreateDirectory(TmpDirectory);
    }

    public string TmpDirectory { get; }

    public string TempPathFor(string transferId) => Path.Combine(TmpDirectory, transferId + TempExtension);

    public void Save(TransferItem item)
    {
        var sidecar = new TransferSidecar(
            item.Id,
            item.Direction,
            item.Name,
            item.Size,
            item.Sha256,
            item.FileId,
            item.SourcePath);

        var path = SidecarPathFor(item.Id);
        var scratch = path + ".new";
        File.WriteAllText(scratch, JsonSerializer.Serialize(sidecar, TableJson.Options));
        File.Move(scratch, path, overwrite: true);
    }

    /// <summary>Drops the durable state of a transfer that no longer needs resuming; the temp file goes with it unless it was published.</summary>
    public void Discard(TransferItem item)
    {
        TryDelete(SidecarPathFor(item.Id));
        TryDelete(item.TempPath);
    }

    /// <summary>Rebuilds the queue after a crash or a restart — the only recovery mechanism (client DESIGN §3).</summary>
    public IReadOnlyList<TransferItem> Scan()
    {
        var recovered = new List<TransferItem>();
        foreach (var path in Directory.EnumerateFiles(TmpDirectory, "*" + SidecarExtension))
        {
            TransferSidecar? sidecar;
            try
            {
                sidecar = JsonSerializer.Deserialize<TransferSidecar>(File.ReadAllText(path), TableJson.Options);
            }
            catch (Exception e) when (e is JsonException or IOException)
            {
                continue;
            }

            if (sidecar is null || sidecar.Id.Length == 0)
            {
                continue;
            }

            recovered.Add(new TransferItem(sidecar.Id, sidecar.Direction, sidecar.Name, sidecar.Size, TempPathFor(sidecar.Id))
            {
                Sha256 = sidecar.Sha256,
                FileId = sidecar.FileId,
                SourcePath = sidecar.SourcePath,
            });
        }

        return recovered;
    }

    private string SidecarPathFor(string transferId) => Path.Combine(TmpDirectory, transferId + SidecarExtension);

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    private sealed record TransferSidecar(
        string Id,
        TransferDirection Direction,
        string Name,
        long Size,
        string? Sha256,
        string? FileId,
        string? SourcePath);
}
