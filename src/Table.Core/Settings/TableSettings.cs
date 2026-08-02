namespace Table.Core.Settings;

/// <summary>The settings that live in the clear; the API key is in <see cref="CredentialStore"/> instead (client DESIGN §5).</summary>
public sealed record TableSettings
{
    public string HostUrl { get; init; } = string.Empty;

    /// <summary>Conformance rule 13: the explicit override that lets a plain <c>http://</c> host through.</summary>
    public bool AllowInsecureHttp { get; init; }

    /// <summary>Publish destination override; null means the real Downloads folder.</summary>
    public string? DownloadsDirectory { get; init; }

    /// <summary>Desktop app only: the window close button hides to the tray instead of exiting (client DESIGN §4).</summary>
    public bool CloseToTray { get; init; } = true;

    public bool IsConfigured => HostUrl.Length > 0;
}
