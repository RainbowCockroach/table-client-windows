using Table.Core.Api;

namespace Table.Cli.Commands;

/// <summary>`table ls` — the server listing, including <c>uploading</c> files with live progress (conformance rule 15).</summary>
internal static class ListCommand
{
    private const int NameWidth = 32;

    public static async Task<int> RunAsync(Args args, CancellationToken cancellationToken)
    {
        args.RequireNoPositional("ls");

        await using var session = Session.Open();
        var files = await session.Client.ListFilesAsync(cancellationToken);
        if (files.Count == 0)
        {
            Output.Line("The table is empty.");
            return ExitCode.Success;
        }

        var now = DateTimeOffset.UtcNow;
        Output.Line($"{"ID",-36}  {"NAME".PadRight(NameWidth)}  {"SIZE",10}  {"STATE",-16}  EXPIRES");
        foreach (var file in files)
        {
            Output.Line(
                $"{file.Id,-36}  {Format.Truncate(file.Name, NameWidth).PadRight(NameWidth)}  " +
                $"{Format.Bytes(file.Size),10}  {State(file),-16}  {Format.Countdown(file.ExpiresAt, now)}");
        }

        return ExitCode.Success;
    }

    private static string State(TableFile file) => file.State == TableFileState.Uploading
        ? $"uploading {Format.Percent(file.BytesReceived, file.Size)}"
        : "available";
}
