namespace Table.Cli.Commands;

/// <summary>`table pull &lt;selector&gt;... | --all` — download, verify, ack, publish (conformance rules 4–11, all inside the queue).</summary>
internal static class PullCommand
{
    public static async Task<int> RunAsync(Args args, CancellationToken cancellationToken)
    {
        await using var session = Session.Open();
        var files = await FileSelector.ResolveAsync(session, args, "pull", cancellationToken);
        if (files.Count == 0)
        {
            Output.Line("The table is empty.");
            return ExitCode.Success;
        }

        using var reporter = new TransferReporter(session.Queue());

        await session.RecoverAsync(cancellationToken);
        foreach (var file in files)
        {
            await session.Queue().EnqueueDownloadAsync(file, cancellationToken);
        }

        return await session.DrainAsync(reporter, cancellationToken);
    }
}
