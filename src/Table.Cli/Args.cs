namespace Table.Cli;

/// <summary>Command-line tokens for one command: named options declared up front, everything else positional.</summary>
internal sealed class Args
{
    private readonly Dictionary<string, string> _values = new(StringComparer.Ordinal);
    private readonly HashSet<string> _flags = new(StringComparer.Ordinal);
    private readonly List<string> _positional = [];

    private Args()
    {
    }

    public IReadOnlyList<string> Positional => _positional;

    /// <summary>Unknown or malformed options fail here rather than being silently ignored.</summary>
    public static Args Parse(IReadOnlyList<string> tokens, string[] valueOptions, string[] flags)
    {
        var args = new Args();

        for (var i = 0; i < tokens.Count; i++)
        {
            var token = tokens[i];
            if (!token.StartsWith("--", StringComparison.Ordinal))
            {
                args._positional.Add(token);
                continue;
            }

            var name = token[2..];
            string? inline = null;
            var equals = name.IndexOf('=');
            if (equals >= 0)
            {
                inline = name[(equals + 1)..];
                name = name[..equals];
            }

            if (flags.Contains(name))
            {
                if (inline is not null)
                {
                    throw new UsageException($"--{name} takes no value.");
                }

                args._flags.Add(name);
                continue;
            }

            if (!valueOptions.Contains(name))
            {
                throw new UsageException($"Unknown option --{name}.");
            }

            if (inline is null)
            {
                if (i + 1 >= tokens.Count)
                {
                    throw new UsageException($"--{name} needs a value.");
                }

                inline = tokens[++i];
            }

            args._values[name] = inline;
        }

        return args;
    }

    public bool Flag(string name) => _flags.Contains(name);

    public string? Value(string name) => _values.TryGetValue(name, out var value) ? value : null;

    public void RequireNoPositional(string command)
    {
        if (_positional.Count > 0)
        {
            throw new UsageException($"'{command}' takes no arguments; got '{_positional[0]}'.");
        }
    }
}

/// <summary>A mistake in how the command was invoked; reported without a stack trace and with exit code 2.</summary>
internal sealed class UsageException(string message) : Exception(message);
