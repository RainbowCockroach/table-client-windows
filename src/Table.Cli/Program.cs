using System.ComponentModel;
using System.Net;
using Table.Cli;
using Table.Core.Api;
using Table.Core.Transfer;

LocalPaths.MigrateLegacyStateDirectory();

using var interrupt = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) =>
{
    e.Cancel = true;
    interrupt.Cancel();
};

try
{
    return await CommandLine.RunAsync(args, interrupt.Token);
}
catch (UsageException e)
{
    Output.Error(e.Message);
    return ExitCode.Usage;
}
catch (TableApiException e) when (e.Status == HttpStatusCode.Unauthorized)
{
    Output.Error($"The server rejected the API key. Run 'table config key', or check {Config.KeyVariable}.");
    return ExitCode.Failure;
}
catch (OperationCanceledException) when (interrupt.IsCancellationRequested)
{
    // Partial transfers keep their sidecars; 'table resume' picks them up (conformance rule 14).
    Output.Error("Interrupted.");
    return ExitCode.Failure;
}
catch (Exception e) when (e is TableApiException or HttpRequestException or TimeoutException
    or IOException or UnauthorizedAccessException or ArgumentException
    or Win32Exception or PlatformNotSupportedException)
{
    Output.Error(Format.Message(e));
    return ExitCode.Failure;
}
