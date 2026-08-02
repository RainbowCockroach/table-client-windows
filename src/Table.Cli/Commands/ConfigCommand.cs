using System.Text;
using Table.Core.Api;
using Table.Core.Settings;
using Table.Core.Transfer;

namespace Table.Cli.Commands;

/// <summary>`table config` — the host in <c>settings.json</c>, the key in Credential Manager (client DESIGN §5).</summary>
internal static class ConfigCommand
{
    public static Task<int> RunAsync(IReadOnlyList<string> tokens, CancellationToken cancellationToken)
    {
        var named = tokens.Count > 0 && !tokens[0].StartsWith("--", StringComparison.Ordinal);
        var subcommand = named ? tokens[0] : "show";
        var rest = named ? tokens.Skip(1).ToArray() : tokens;

        return subcommand switch
        {
            "show" => Task.FromResult(Show(Args.Parse(rest, [], []))),
            "set" => Task.FromResult(Set(Args.Parse(rest, ["host", "key", "downloads"], ["allow-http", "require-https", "system-downloads"]))),
            "key" => Task.FromResult(SetKeyInteractively(Args.Parse(rest, [], []))),
            "forget" => Task.FromResult(Forget(Args.Parse(rest, [], []))),
            "test" => TestAsync(Args.Parse(rest, [], []), cancellationToken),
            _ => throw new UsageException($"Unknown config subcommand '{subcommand}'. Try: show, set, key, test, forget."),
        };
    }

    private static int Show(Args args)
    {
        args.RequireNoPositional("config show");

        var settings = Config.Effective();
        Output.Line($"host          {(settings.IsConfigured ? settings.HostUrl : "(not set)")}{EnvironmentNote(Config.UrlVariable)}");
        Output.Line($"api key       {KeyState()}");
        Output.Line($"http allowed  {settings.AllowInsecureHttp}");
        Output.Line($"downloads     {settings.DownloadsDirectory ?? LocalPaths.Downloads() + "  (system)"}");
        Output.Line($"settings      {Config.Store.FilePath}");
        return ExitCode.Success;
    }

    private static int Set(Args args)
    {
        args.RequireNoPositional("config set");

        var settings = Config.Store.Load();
        var changed = false;

        if (args.Value("host") is { } host)
        {
            // Fail here rather than at the first transfer: this is where the user can still fix the typo.
            settings = settings with { HostUrl = TableClient.ParseHostUrl(host, allowInsecureHttp: true).ToString() };
            changed = true;
        }

        if (args.Flag("allow-http") && args.Flag("require-https"))
        {
            throw new UsageException("--allow-http and --require-https contradict each other.");
        }

        if (args.Flag("allow-http") || args.Flag("require-https"))
        {
            settings = settings with { AllowInsecureHttp = args.Flag("allow-http") };
            changed = true;
        }

        if (args.Value("downloads") is not null && args.Flag("system-downloads"))
        {
            throw new UsageException("--downloads and --system-downloads contradict each other.");
        }

        if (args.Value("downloads") is { } downloads)
        {
            settings = settings with { DownloadsDirectory = Path.GetFullPath(downloads) };
            changed = true;
        }
        else if (args.Flag("system-downloads"))
        {
            settings = settings with { DownloadsDirectory = null };
            changed = true;
        }

        if (args.Value("key") is { } key)
        {
            StoreKey(key == "-" ? ReadLineOrThrow() : key);
            changed = true;
        }

        if (!changed)
        {
            throw new UsageException("Nothing to set. Options: --host, --key, --allow-http, --require-https, --downloads, --system-downloads.");
        }

        Config.Store.Save(settings);
        return Show(args);
    }

    private static int SetKeyInteractively(Args args)
    {
        args.RequireNoPositional("config key");

        Console.Out.Write("API key: ");
        var key = Console.IsInputRedirected ? ReadLineOrThrow() : ReadMasked();
        StoreKey(key);
        Output.Line($"Stored in Credential Manager as '{CredentialStore.DefaultTarget}'.");
        return ExitCode.Success;
    }

    private static int Forget(Args args)
    {
        args.RequireNoPositional("config forget");

        Output.Line(Config.Credentials.Delete()
            ? $"Deleted the '{CredentialStore.DefaultTarget}' credential."
            : "No stored API key to delete.");
        return ExitCode.Success;
    }

    private static async Task<int> TestAsync(Args args, CancellationToken cancellationToken)
    {
        args.RequireNoPositional("config test");

        await using var session = Session.Open();
        var files = await session.Client.ListFilesAsync(cancellationToken);
        Output.Line($"ok - {session.Client.BaseAddress} has {files.Count} file(s).");
        return ExitCode.Success;
    }

    private static void StoreKey(string key)
    {
        if (key.Trim().Length == 0)
        {
            throw new UsageException("The API key is empty.");
        }

        Config.Credentials.Write(key.Trim());
    }

    private static string KeyState()
    {
        if (Config.KeyFromEnvironment() is not null)
        {
            return $"set (from {Config.KeyVariable})";
        }

        return Config.Credentials.Read() is null
            ? "(not set)"
            : $"stored (Credential Manager: {CredentialStore.DefaultTarget})";
    }

    private static string EnvironmentNote(string variable) =>
        Environment.GetEnvironmentVariable(variable) is { Length: > 0 } ? $"  (from {variable})" : string.Empty;

    private static string ReadLineOrThrow() =>
        Console.In.ReadLine() ?? throw new UsageException("No API key on standard input.");

    private static string ReadMasked()
    {
        var key = new StringBuilder();
        while (true)
        {
            var pressed = Console.ReadKey(intercept: true);
            switch (pressed.Key)
            {
                case ConsoleKey.Enter:
                    Console.Out.WriteLine();
                    return key.ToString();
                case ConsoleKey.Backspace when key.Length > 0:
                    key.Length--;
                    break;
                default:
                    if (!char.IsControl(pressed.KeyChar))
                    {
                        key.Append(pressed.KeyChar);
                    }

                    break;
            }
        }
    }
}
