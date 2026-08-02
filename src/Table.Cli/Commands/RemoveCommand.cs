namespace Table.Cli.Commands;

internal static class RemoveCommand
{
    public static async Task<int> RunAsync(Args args, CancellationToken cancellationToken)
    {
        await using var session = Session.Open();
        var files = await FileSelector.ResolveAsync(session, args, "rm", cancellationToken);

        foreach (var file in files)
        {
            await session.Client.DeleteFileAsync(file.Id, cancellationToken);
            Output.Line($"removed  {file.Name}");
        }

        if (files.Count == 0)
        {
            Output.Line("The table is empty.");
        }

        return ExitCode.Success;
    }
}
