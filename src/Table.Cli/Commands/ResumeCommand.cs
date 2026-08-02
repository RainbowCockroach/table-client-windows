namespace Table.Cli.Commands;

/// <summary>`table resume` — run whatever a previous process left in the sidecars, and nothing else.</summary>
internal static class ResumeCommand
{
    public static async Task<int> RunAsync(Args args, CancellationToken cancellationToken)
    {
        args.RequireNoPositional("resume");

        await using var session = Session.Open();
        using var reporter = new TransferReporter(session.Queue());

        var recovered = await session.Queue().RecoverAsync(cancellationToken);
        if (recovered.Count == 0)
        {
            Output.Line("Nothing to resume.");
            return ExitCode.Success;
        }

        Output.Line($"resuming {recovered.Count} transfer(s)");
        return await session.DrainAsync(reporter, cancellationToken);
    }
}
