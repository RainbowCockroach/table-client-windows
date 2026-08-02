namespace Table.Cli;

/// <summary>Console writes, with one transient status line the permanent lines have to clear first.</summary>
internal static class Output
{
    private static readonly Lock Gate = new();
    private static int _statusWidth;

    public static bool IsInteractive => !Console.IsOutputRedirected;

    public static void Line(string text = "")
    {
        lock (Gate)
        {
            ClearStatus();
            Console.Out.WriteLine(text);
        }
    }

    public static void Error(string text)
    {
        lock (Gate)
        {
            ClearStatus();
            Console.Error.WriteLine(text);
        }
    }

    /// <summary>Overwrites the previous status; a no-op when output is redirected, where a log is wanted instead.</summary>
    public static void Status(string text)
    {
        if (!IsInteractive)
        {
            return;
        }

        lock (Gate)
        {
            if (text.Length == 0)
            {
                ClearStatus();
                return;
            }

            var line = Format.Truncate(text, StatusWidth());
            Console.Out.Write('\r' + line.PadRight(_statusWidth));
            _statusWidth = line.Length;
        }
    }

    private static int StatusWidth()
    {
        try
        {
            return Math.Max(Console.WindowWidth - 1, 24);
        }
        catch (IOException)
        {
            return 80;
        }
    }

    private static void ClearStatus()
    {
        if (_statusWidth == 0)
        {
            return;
        }

        Console.Out.Write('\r' + new string(' ', _statusWidth) + '\r');
        _statusWidth = 0;
    }
}
