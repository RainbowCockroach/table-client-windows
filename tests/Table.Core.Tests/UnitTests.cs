using Microsoft.Extensions.Time.Testing;
using Table.Core.Api;
using Table.Core.Crypto;
using Table.Core.Net;
using Table.Core.Settings;
using Table.Core.Transfer;

namespace Table.Core.Tests;

public sealed class HostUrlTests
{
    [Theory]
    [InlineData("https://files.example.com", "https://files.example.com/")]
    [InlineData("https://files.example.com/", "https://files.example.com/")]
    [InlineData("files.example.com", "https://files.example.com/")]
    [InlineData("  https://files.example.com  ", "https://files.example.com/")]
    public void ParseHostUrl_NormalizesToATrailingSlash(string input, string expected)
        => Assert.Equal(expected, TableClient.ParseHostUrl(input, allowInsecureHttp: false).ToString());

    [Fact]
    public void ParseHostUrl_RefusesPlainHttpUnlessOverridden()
    {
        // Conformance rule 13.
        Assert.Throws<ArgumentException>(() => TableClient.ParseHostUrl("http://127.0.0.1:8080", allowInsecureHttp: false));
        Assert.Equal("http://127.0.0.1:8080/", TableClient.ParseHostUrl("http://127.0.0.1:8080", allowInsecureHttp: true).ToString());
    }

    [Fact]
    public void ParseHostUrl_RejectsEmptyAndForeignSchemes()
    {
        Assert.Throws<ArgumentException>(() => TableClient.ParseHostUrl("   ", allowInsecureHttp: true));
        Assert.Throws<ArgumentException>(() => TableClient.ParseHostUrl("ftp://files.example.com", allowInsecureHttp: true));
    }
}

public sealed class Sha256HashTests
{
    [Fact]
    public async Task PrefixHash_MatchesTheHashOfThatManyBytes()
    {
        await using var work = new TestWorkspace();
        var path = work.CreateSourceFile("prefix.bin", 100_000);
        var bytes = await File.ReadAllBytesAsync(path, TestContext.Current.CancellationToken);

        var truncated = Path.Combine(work.SubDirectory("cut"), "cut.bin");
        await File.WriteAllBytesAsync(truncated, bytes.Take(40_000).ToArray(), TestContext.Current.CancellationToken);

        Assert.Equal(
            TestWorkspace.HashOf(truncated),
            await Sha256Hash.ComputeFilePrefixAsync(path, 40_000, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task ResumedDigest_OverAMissingPartialFile_IsTheEmptyPrefix()
    {
        await using var work = new TestWorkspace();
        using var hash = await Sha256Hash.CreateFromFilePrefixAsync(
            Path.Combine(work.Root, "nothing-here.part"),
            0,
            TestContext.Current.CancellationToken);

        Assert.Equal(
            "e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855",
            Sha256Hash.ToHex(hash.GetHashAndReset()));
    }
}

public sealed class LocalPathsTests
{
    [Fact]
    public async Task UniquePathIn_CountsUpUntilTheNameIsFree()
    {
        await using var work = new TestWorkspace();
        var directory = work.SubDirectory("publish");

        Assert.Equal(Path.Combine(directory, "report.pdf"), LocalPaths.UniquePathIn(directory, "report.pdf"));

        await File.WriteAllTextAsync(Path.Combine(directory, "report.pdf"), "1", TestContext.Current.CancellationToken);
        Assert.Equal(Path.Combine(directory, "report (2).pdf"), LocalPaths.UniquePathIn(directory, "report.pdf"));

        await File.WriteAllTextAsync(Path.Combine(directory, "report (2).pdf"), "2", TestContext.Current.CancellationToken);
        Assert.Equal(Path.Combine(directory, "report (3).pdf"), LocalPaths.UniquePathIn(directory, "report.pdf"));
    }

    [Theory]
    [InlineData("../../etc/passwd", "passwd")]
    [InlineData(@"C:\windows\system32\evil.dll", "evil.dll")]
    [InlineData("na:me?.txt", "na_me_.txt")]
    [InlineData("   ", "download")]
    public void SanitizeFileName_KeepsTheNameInsideTheTargetDirectory(string input, string expected)
        => Assert.Equal(expected, LocalPaths.SanitizeFileName(input));

    [Fact]
    public void Downloads_ResolvesToAnAbsolutePath()
        => Assert.True(Path.IsPathRooted(LocalPaths.Downloads()));

    [Fact]
    public async Task MigrateLegacyStateDirectory_MovesTheOldDirectoryOnceAndNeverOverwrites()
    {
        await using var work = new TestWorkspace();
        var legacy = work.SubDirectory("legacy");
        var current = Path.Combine(work.Root, "current");
        await File.WriteAllTextAsync(Path.Combine(legacy, "settings.json"), "{}");

        LocalPaths.MigrateLegacyStateDirectory(legacy, current);

        Assert.True(File.Exists(Path.Combine(current, "settings.json")));
        Assert.False(Directory.Exists(legacy));

        Directory.CreateDirectory(legacy);
        await File.WriteAllTextAsync(Path.Combine(legacy, "settings.json"), "stale");

        LocalPaths.MigrateLegacyStateDirectory(legacy, current);

        Assert.Equal("{}", await File.ReadAllTextAsync(Path.Combine(current, "settings.json")));
    }
}

public sealed class InactivityWatchdogTests
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(60);

    [Fact]
    public void Watchdog_DoesNotFireBeforeTheTimeout()
    {
        var clock = new FakeTimeProvider();
        using var watchdog = new InactivityWatchdog(Timeout, clock);

        clock.Advance(TimeSpan.FromSeconds(59));

        Assert.False(watchdog.TimedOut);
    }

    [Fact]
    public void Watchdog_FiresAfterTheTimeoutWithoutProgress()
    {
        var clock = new FakeTimeProvider();
        using var watchdog = new InactivityWatchdog(Timeout, clock);

        clock.Advance(Timeout);

        Assert.True(watchdog.Token.IsCancellationRequested);
    }

    [Fact]
    public void Watchdog_ProgressRestartsTheClock()
    {
        var clock = new FakeTimeProvider();
        using var watchdog = new InactivityWatchdog(Timeout, clock);

        for (var i = 0; i < 5; i++)
        {
            clock.Advance(TimeSpan.FromSeconds(50));
            watchdog.RecordProgress();
        }

        Assert.False(watchdog.TimedOut);

        clock.Advance(Timeout);
        Assert.True(watchdog.TimedOut);
    }
}

public sealed class SettingsStoreTests
{
    [Fact]
    public async Task Save_ThenLoad_RoundTripsEverySetting()
    {
        await using var work = new TestWorkspace();
        var store = new SettingsStore(work.StateDirectory);
        var settings = new TableSettings
        {
            HostUrl = "https://files.example.com/",
            AllowInsecureHttp = true,
            DownloadsDirectory = work.DownloadsDirectory,
        };

        store.Save(settings);

        Assert.Equal(settings, new SettingsStore(work.StateDirectory).Load());
    }

    [Fact]
    public async Task Load_WithoutAFileOrWithABrokenOne_ReadsAsDefaults()
    {
        await using var work = new TestWorkspace();
        var store = new SettingsStore(work.SubDirectory("fresh"));

        Assert.False(store.Load().IsConfigured);

        await File.WriteAllTextAsync(store.FilePath, "{ not json", TestContext.Current.CancellationToken);
        Assert.False(store.Load().IsConfigured);
    }
}

public sealed class CredentialStoreTests
{
    private static readonly string Target = $"table:test:{Guid.NewGuid():n}";

    [Fact]
    public void Write_ThenRead_ReturnsTheKeyAndDeleteRemovesIt()
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Skip("Windows Credential Manager is only available on Windows.");
        }

        var store = new CredentialStore(Target);
        try
        {
            store.Write("s3cret-key-äø");
            Assert.Equal("s3cret-key-äø", store.Read());

            Assert.True(store.Delete());
            Assert.Null(store.Read());
            Assert.False(store.Delete());
        }
        finally
        {
            store.Delete();
        }
    }
}

public sealed class TransferQueueTests
{
    [Fact]
    public async Task Retry_RunsAFailedTransferAgainWithAFreshAttemptCount()
    {
        await using var work = new TestWorkspace();
        var queue = work.CreateQueue(work.Track(UnreachableClient()), new TransferOptions
        {
            StateDirectory = work.StateDirectory,
            DownloadsDirectory = work.DownloadsDirectory,
            MaxAttempts = 1,
            RetryBaseDelay = TimeSpan.FromMilliseconds(10),
        });

        var item = await queue.EnqueueUploadAsync(
            work.CreateSourceFile("retry.bin", 4096),
            TestContext.Current.CancellationToken);
        await queue.WhenIdle().WaitAsync(TimeSpan.FromSeconds(60), TestContext.Current.CancellationToken);
        Assert.Equal(TransferState.FailedRetryable, item.State);

        Assert.True(await queue.RetryAsync(item, TestContext.Current.CancellationToken));
        await queue.WhenIdle().WaitAsync(TimeSpan.FromSeconds(60), TestContext.Current.CancellationToken);

        Assert.Equal(TransferState.FailedRetryable, item.State);
        Assert.Equal(1, item.Attempt);
    }

    private static TableClient UnreachableClient() => new(new TableClientOptions
    {
        HostUrl = "https://files.invalid",
        ApiKey = "unused",
        RequestTimeout = TimeSpan.FromSeconds(5),
    });
}

public sealed class TransferStoreTests
{
    [Fact]
    public async Task Scan_RebuildsWhatTheSidecarsRecorded()
    {
        await using var work = new TestWorkspace();
        var store = new TransferStore(work.StateDirectory);
        var item = new TableFile
        {
            Id = "5b9f4f56-0f7d-4f8f-9d8d-0f2a3f2f7a11",
            Name = "recovered.bin",
            Size = 4096,
            Sha256 = new string('a', 64),
            State = TableFileState.Available,
            BytesReceived = 4096,
        };

        await using (var queue = new TransferQueue(work.Track(NoServerClient()), work.DefaultOptions()))
        {
            await queue.EnqueueDownloadAsync(item, TestContext.Current.CancellationToken);
        }

        var recovered = Assert.Single(store.Scan());
        Assert.Equal(TransferDirection.Download, recovered.Direction);
        Assert.Equal(item.Id, recovered.FileId);
        Assert.Equal(item.Name, recovered.Name);
        Assert.Equal(item.Size, recovered.Size);
        Assert.Equal(item.Sha256, recovered.Sha256);

        store.Discard(recovered);
        Assert.Empty(store.Scan());
    }

    [Fact]
    public async Task Scan_IgnoresAnUnreadableSidecar()
    {
        await using var work = new TestWorkspace();
        var store = new TransferStore(work.StateDirectory);
        await File.WriteAllTextAsync(
            Path.Combine(store.TmpDirectory, "broken.json"),
            "{ not json",
            TestContext.Current.CancellationToken);

        Assert.Empty(store.Scan());
    }

    private static TableClient NoServerClient() => new(new TableClientOptions
    {
        HostUrl = "https://files.invalid",
        ApiKey = "unused",
    });
}
