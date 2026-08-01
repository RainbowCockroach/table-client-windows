using Table.Core.Transfer;

namespace Table.Core.Tests;

/// <summary>Deterministic mid-transfer drops via the server's <c>X-Test-Drop-After</c>; the client must resume, never restart.</summary>
[Collection(ServerCollection.Name)]
public sealed class FaultTests
{
    private const int FileSize = 4 << 20;
    private const int DropAfter = 1 << 20;

    private readonly ServerFixture _server;

    public FaultTests(ServerFixture server)
    {
        _server = server;
        Assert.SkipUnless(server.Available && server.FaultsEnabled, server.FaultSkipReason);
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task UploadDroppedMidBody_ResumesFromTheCommittedOffset()
    {
        await using var work = new TestWorkspace();
        using var faults = new DropAfterHandler(HttpMethod.Patch, "/uploads/", DropAfter);
        var client = work.Track(_server.CreateClient(faults));
        var source = work.CreateSourceFile("upload-drop.bin", FileSize);
        var expected = TestWorkspace.HashOf(source);

        var queue = work.CreateQueue(client);
        var item = await queue.EnqueueUploadAsync(source, Ct);
        await ConformanceTests.WaitForIdleAsync(queue);

        Assert.Equal(TransferState.Done, item.State);
        Assert.Equal(expected, (await ConformanceTests.FindAsync(client, item.FileId!)).Sha256);

        var patches = faults.MatchingRequests;
        Assert.Equal(2, patches.Count);
        Assert.Contains("offset=0", patches[0]);
        Assert.Contains($"offset={DropAfter}", patches[1]);

        await client.DeleteFileAsync(item.FileId!, Ct);
    }

    [Fact]
    public async Task DownloadDroppedMidBody_ResumesWithRangeAndStillVerifies()
    {
        await using var work = new TestWorkspace();
        var uploader = work.Track(_server.CreateClient());
        var source = work.CreateSourceFile("download-drop.bin", FileSize);
        var expected = TestWorkspace.HashOf(source);
        var upload = await ConformanceTests.UploadAndWaitAsync(work, uploader, source);

        using var faults = new DropAfterHandler(HttpMethod.Get, "/files/", DropAfter);
        var client = work.Track(_server.CreateClient(faults));
        var queue = work.CreateQueue(client);
        var item = await queue.EnqueueDownloadAsync(await ConformanceTests.FindAsync(uploader, upload.FileId!), Ct);
        await ConformanceTests.WaitForIdleAsync(queue);

        Assert.Equal(TransferState.Done, item.State);
        Assert.Equal(expected, TestWorkspace.HashOf(item.PublishedPath!));

        var gets = faults.MatchingRequests;
        Assert.Equal(2, gets.Count);
        Assert.Contains("range=-", gets[0]);
        Assert.Contains($"range=bytes={DropAfter}-", gets[1]);

        var remaining = await uploader.ListFilesAsync(Ct);
        Assert.DoesNotContain(remaining, f => f.Id == upload.FileId);
    }
}
