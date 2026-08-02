using Table.Core.Settings;

namespace Table.Cli;

/// <summary>Where the CLI's host and key come from: the environment first, the stored settings otherwise.</summary>
internal static class Config
{
    public const string UrlVariable = "TABLE_URL";
    public const string KeyVariable = "TABLE_API_KEY";

    public static SettingsStore Store { get; } = new();

    public static CredentialStore Credentials { get; } = new();

    /// <summary>The stored settings with <c>TABLE_URL</c> applied on top, so a dev server needs no config edit.</summary>
    public static TableSettings Effective()
    {
        var settings = Store.Load();
        var url = Environment.GetEnvironmentVariable(UrlVariable);
        return string.IsNullOrWhiteSpace(url) ? settings : settings with { HostUrl = url.Trim() };
    }

    public static string? ApiKey() => KeyFromEnvironment() ?? Credentials.Read();

    public static string? KeyFromEnvironment()
    {
        var key = Environment.GetEnvironmentVariable(KeyVariable);
        return string.IsNullOrWhiteSpace(key) ? null : key;
    }
}
