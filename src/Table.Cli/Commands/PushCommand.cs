namespace Table.Cli.Commands;

internal static class PushCommand
{
    public static async Task<int> RunAsync(Args args, CancellationToken cancellationToken)
    {
        if (args.Positional.Count == 0)
        {
            throw new UsageException("Usage: table push <path>...");
        }

        var sources = Expand(args.Positional);

        await using var session = Session.Open();
        using var reporter = new TransferReporter(session.Queue());

        await session.RecoverAsync(cancellationToken);
        foreach (var source in sources)
        {
            await session.Queue().EnqueueUploadAsync(source, cancellationToken);
        }

        return await session.DrainAsync(reporter, cancellationToken);
    }

    /// <summary>PowerShell hands wildcards to a native command unexpanded, so the CLI expands them itself.</summary>
    private static IReadOnlyList<string> Expand(IReadOnlyList<string> patterns)
    {
        var paths = new List<string>();
        foreach (var pattern in patterns)
        {
            if (pattern.Contains('*') || pattern.Contains('?'))
            {
                paths.AddRange(Glob(pattern));
                continue;
            }

            paths.Add(Verified(pattern));
        }

        return paths;
    }

    private static IEnumerable<string> Glob(string pattern)
    {
        var directory = Path.GetDirectoryName(pattern) ?? string.Empty;
        var matches = Directory
            .EnumerateFiles(directory.Length == 0 ? "." : directory, Path.GetFileName(pattern))
            .ToArray();

        return matches.Length > 0
            ? matches
            : throw new UsageException($"No file matches '{pattern}'.");
    }

    private static string Verified(string path)
    {
        if (Directory.Exists(path))
        {
            throw new UsageException($"'{path}' is a directory; the table takes single files.");
        }

        if (!File.Exists(path))
        {
            throw new UsageException($"No such file: '{path}'.");
        }

        return path;
    }
}
