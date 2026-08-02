using Table.Core.Api;

namespace Table.App.ViewModels;

/// <summary>One row of the server listing, including <c>uploading</c> files with live progress (conformance rule 15).</summary>
public sealed class RemoteFileViewModel : ObservableObject
{
    private DateTimeOffset _now;

    public RemoteFileViewModel(TableFile file, DateTimeOffset now)
    {
        File = file;
        _now = now;
    }

    public TableFile File { get; private set; }

    public string Id => File.Id;

    public string Name => File.Name;

    public bool IsUploading => File.State == TableFileState.Uploading;

    public double Progress => File.Size <= 0 ? 100 : File.BytesReceived * 100.0 / File.Size;

    public string Detail => IsUploading
        ? $"{Display.Bytes(File.BytesReceived)} of {Display.Bytes(File.Size)} · uploading {Display.Percent(File.BytesReceived, File.Size)}"
        : $"{Display.Bytes(File.Size)} · {Display.Countdown(File.ExpiresAt, _now)}";

    public void Update(TableFile file, DateTimeOffset now)
    {
        File = file;
        _now = now;
        Raise(string.Empty);
    }
}
