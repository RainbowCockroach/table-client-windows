using System.Text.Json;
using System.Text.Json.Serialization;
using Table.Core.Transfer;

namespace Table.Core.Settings;

/// <summary><c>settings.json</c> under <c>%USERPROFILE%\.table</c> (client DESIGN §5).</summary>
public sealed class SettingsStore
{
    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public SettingsStore(string? stateDirectory = null)
    {
        StateDirectory = stateDirectory ?? LocalPaths.DefaultStateDirectory;
        FilePath = Path.Combine(StateDirectory, "settings.json");
    }

    public string StateDirectory { get; }

    public string FilePath { get; }

    /// <summary>A missing or unreadable file reads as defaults — settings are never load-bearing enough to block startup.</summary>
    public TableSettings Load()
    {
        try
        {
            return JsonSerializer.Deserialize<TableSettings>(File.ReadAllText(FilePath), Json) ?? new TableSettings();
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException)
        {
            return new TableSettings();
        }
    }

    public void Save(TableSettings settings)
    {
        Directory.CreateDirectory(StateDirectory);
        var scratch = FilePath + ".new";
        File.WriteAllText(scratch, JsonSerializer.Serialize(settings, Json));
        File.Move(scratch, FilePath, overwrite: true);
    }
}
