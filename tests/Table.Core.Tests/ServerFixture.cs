using Table.Core.Api;

namespace Table.Core.Tests;

/// <summary>Locates the dev <c>table-server</c> the conformance tests run against; absent, every test that needs it skips.</summary>
public sealed class ServerFixture : IAsyncLifetime
{
    public string Url { get; private set; } = string.Empty;

    public string ApiKey { get; private set; } = string.Empty;

    public bool FaultsEnabled { get; private set; }

    public string? SkipReason { get; private set; }

    public bool Available => SkipReason is null;

    public string FaultSkipReason => Available
        ? "Set TABLE_TEST_FAULTS=1 and run the dev server with fault injection enabled."
        : SkipReason!;

    public async ValueTask InitializeAsync()
    {
        Url = Environment.GetEnvironmentVariable("TABLE_URL") ?? string.Empty;
        ApiKey = Environment.GetEnvironmentVariable("TABLE_API_KEY") ?? string.Empty;
        FaultsEnabled = Environment.GetEnvironmentVariable("TABLE_TEST_FAULTS") == "1";

        if (Url.Length == 0 || ApiKey.Length == 0)
        {
            SkipReason = "No server: set TABLE_URL and TABLE_API_KEY (see table-server/CLAUDE.md for the dev-server command).";
            return;
        }

        using var client = CreateClient();
        try
        {
            await client.ListFilesAsync(TestContext.Current.CancellationToken);
        }
        catch (Exception e) when (e is HttpRequestException or TimeoutException or TableApiException)
        {
            SkipReason = $"No server reachable at {Url}: {e.Message}";
        }
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    public TableClient CreateClient(HttpMessageHandler? handler = null, TimeSpan? idleTimeout = null) => new(
        new TableClientOptions
        {
            HostUrl = Url,
            ApiKey = ApiKey,
            AllowInsecureHttp = true,
            RequestTimeout = TimeSpan.FromSeconds(20),
            TransferIdleTimeout = idleTimeout ?? TimeSpan.FromSeconds(30),
        },
        handler);
}

[CollectionDefinition(Name)]
public sealed class ServerCollection : ICollectionFixture<ServerFixture>
{
    public const string Name = "table-server";
}
