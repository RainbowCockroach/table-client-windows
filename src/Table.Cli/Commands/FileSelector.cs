using Table.Core.Api;

namespace Table.Cli.Commands;

/// <summary>Turns command-line selectors — a file id, an id prefix, or a name — into listing entries.</summary>
internal static class FileSelector
{
    private const int MinimumPrefix = 4;

    public static async Task<IReadOnlyList<TableFile>> ResolveAsync(
        Session session,
        Args args,
        string command,
        CancellationToken cancellationToken)
    {
        var all = args.Flag("all");
        var hasSelectors = args.Positional.Count > 0;
        if (all == hasSelectors)
        {
            throw new UsageException($"Give '{command}' either file selectors or --all.");
        }

        var files = await session.Client.ListFilesAsync(cancellationToken);
        if (all)
        {
            return files;
        }

        var selected = new Dictionary<string, TableFile>(StringComparer.Ordinal);
        foreach (var selector in args.Positional)
        {
            var match = Match(files, selector);
            selected[match.Id] = match;
        }

        return selected.Values.ToArray();
    }

    private static TableFile Match(IReadOnlyList<TableFile> files, string selector)
    {
        var candidates = files
            .Where(f => f.Id.Equals(selector, StringComparison.OrdinalIgnoreCase))
            .ToArray();

        if (candidates.Length == 0)
        {
            candidates = files
                .Where(f => f.Name.Equals(selector, StringComparison.OrdinalIgnoreCase)
                    || (selector.Length >= MinimumPrefix && f.Id.StartsWith(selector, StringComparison.OrdinalIgnoreCase)))
                .ToArray();
        }

        return candidates.Length switch
        {
            1 => candidates[0],
            0 => throw new UsageException($"Nothing on the table matches '{selector}'. Run 'table ls'."),
            _ => throw new UsageException(
                $"'{selector}' matches {candidates.Length} files ({string.Join(", ", candidates.Select(c => c.Id))}); use a full id."),
        };
    }
}
