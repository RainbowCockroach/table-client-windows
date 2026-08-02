using Table.Cli.Commands;

namespace Table.Cli;

internal static class ExitCode
{
    public const int Success = 0;
    public const int Failure = 1;
    public const int Usage = 2;
}

internal static class CommandLine
{
    private const string Help = """
        table - ephemeral personal file drop (Windows console client)

        Usage:
          table ls                          list what is on the table
          table push <path>...              upload files (wildcards allowed)
          table pull <selector>... | --all  download, verify, ack, then publish to Downloads
          table rm <selector>... | --all    delete without downloading
          table resume                      finish transfers a previous run left behind
          table config [show]               show the current configuration
          table config set --host <url> [--key <key>|-] [--allow-http|--require-https]
                          [--downloads <dir>|--system-downloads]
          table config key                  read the API key from the terminal, unechoed
          table config test                 check the host and key against the server
          table config forget               delete the stored API key

        A selector is a file id, an unambiguous id prefix, or a file name.

        TABLE_URL and TABLE_API_KEY override the stored configuration when set.
        """;

    public static async Task<int> RunAsync(string[] argv, CancellationToken cancellationToken)
    {
        if (argv.Length == 0)
        {
            Output.Line(Help);
            return ExitCode.Usage;
        }

        var command = argv[0];
        var rest = argv[1..];

        switch (command)
        {
            case "help" or "--help" or "-h":
                Output.Line(Help);
                return ExitCode.Success;
            case "ls" or "list":
                return await ListCommand.RunAsync(Args.Parse(rest, [], []), cancellationToken);
            case "push" or "up":
                return await PushCommand.RunAsync(Args.Parse(rest, [], []), cancellationToken);
            case "pull" or "down":
                return await PullCommand.RunAsync(Args.Parse(rest, [], ["all"]), cancellationToken);
            case "rm" or "delete":
                return await RemoveCommand.RunAsync(Args.Parse(rest, [], ["all"]), cancellationToken);
            case "resume":
                return await ResumeCommand.RunAsync(Args.Parse(rest, [], []), cancellationToken);
            case "config":
                return await ConfigCommand.RunAsync(rest, cancellationToken);
            default:
                throw new UsageException($"Unknown command '{command}'. Run 'table help'.");
        }
    }
}
