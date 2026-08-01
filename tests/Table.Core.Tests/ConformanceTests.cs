using System.Net;
using Table.Core.Api;
using Table.Core.Crypto;
using Table.Core.Transfer;

namespace Table.Core.Tests;

/// <summary>The server's conformance scenarios re-run through the real client code (client DESIGN §8).</summary>
[Collection(ServerCollection.Name)]
public sealed class ConformanceTests
{
    private const int FileSize = 3 << 20;

    private readonly ServerFixture _server;

    public ConformanceTests(ServerFixture server)
    {
        _server = server;
        Assert.SkipUnless(server.Available, server.SkipReason ?? string.Empty);
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Roundtrip_UploadDownloadAck_LeavesNothingOnTheServer()
    {
        await using var work = new TestWorkspace();
        var client = work.Track(_server.CreateClient());
        var source = work.CreateSourceFile("roundtrip.bin", FileSize);
        var expected = TestWorkspace.HashOf(source);

        var upload = await UploadAndWaitAsync(work, client, source);
        Assert.Equal(TransferState.Done, upload.State);
        Assert.Equal(expected, upload.Sha256);

        var listed = await FindAsync(client, upload.FileId!);
        Assert.Equal(TableFileState.Available, listed.State);
        Assert.Equal(new FileInfo(source).Length, listed.Size);

        var download = await DownloadAndWaitAsync(work, client, listed);
        Assert.Equal(TransferState.Done, download.State);
        Assert.NotNull(download.PublishedPath);
        Assert.Equal(expected, TestWorkspace.HashOf(download.PublishedPath!));

        // Conformance rules 8–9: the ack is what deletes the file.
        var remaining = await client.ListFilesAsync(Ct);
        Assert.DoesNotContain(remaining, f => f.Id == upload.FileId);
    }

    [Fact]
    public async Task Publish_RenamesRatherThanOverwritingAnExistingDownload()
    {
        await using var work = new TestWorkspace();
        var client = work.Track(_server.CreateClient());
        var source = work.CreateSourceFile("collision.bin", 4096);
        var squatter = Path.Combine(work.DownloadsDirectory, "collision.bin");
        await File.WriteAllTextAsync(squatter, "existing file", Ct);

        var upload = await UploadAndWaitAsync(work, client, source);
        var download = await DownloadAndWaitAsync(work, client, await FindAsync(client, upload.FileId!));

        Assert.Equal(Path.Combine(work.DownloadsDirectory, "collision (2).bin"), download.PublishedPath);
        Assert.Equal("existing file", await File.ReadAllTextAsync(squatter, Ct));
    }

    [Fact]
    public async Task UploadResume_ContinuesFromTheServersCommittedOffset()
    {
        await using var work = new TestWorkspace();
        var client = work.Track(_server.CreateClient());
        var source = work.CreateSourceFile("resume.bin", FileSize);
        var bytes = await File.ReadAllBytesAsync(source, Ct);
        var sha = TestWorkspace.HashOf(source);

        var id = await client.CreateUploadAsync("resume.bin", bytes.Length, sha, Ct);
        var half = bytes.Length / 2;
        await using (var firstHalf = new MemoryStream(bytes, 0, half))
        {
            var partial = await client.AppendUploadAsync(id, 0, firstHalf, half, Ct);
            Assert.False(partial.Finalized);
            Assert.Equal(half, partial.Offset);
        }

        Assert.Equal(half, await client.GetUploadOffsetAsync(id, Ct));

        await using var rest = new MemoryStream(bytes, half, bytes.Length - half);
        var finalized = await client.AppendUploadAsync(id, half, rest, bytes.Length - half, Ct);
        Assert.True(finalized.Finalized);
        Assert.Equal(sha, finalized.File!.Sha256);
        Assert.Equal(TableFileState.Available, finalized.File.State);

        await client.DeleteFileAsync(id, Ct);
    }

    [Fact]
    public async Task UploadWithWrongDeclaredHash_IsRejectedAtFinalize()
    {
        await using var work = new TestWorkspace();
        var client = work.Track(_server.CreateClient());
        var bytes = new byte[8192];
        Random.Shared.NextBytes(bytes);
        var lie = new string('a', 64);

        var id = await client.CreateUploadAsync("mismatch.bin", bytes.Length, lie, Ct);
        await using var body = new MemoryStream(bytes);
        var failure = await Assert.ThrowsAsync<TableApiException>(
            () => client.AppendUploadAsync(id, 0, body, bytes.Length, Ct));

        Assert.Equal(HttpStatusCode.UnprocessableContent, failure.Status);

        // Conformance rule 3: the server destroyed the session, so the id is unknown from here on.
        var gone = await Assert.ThrowsAsync<TableApiException>(() => client.GetUploadOffsetAsync(id, Ct));
        Assert.Equal(HttpStatusCode.NotFound, gone.Status);
    }

    [Fact]
    public async Task RangeRequest_ReturnsTheTailAndTheWholeFileChecksum()
    {
        await using var work = new TestWorkspace();
        var client = work.Track(_server.CreateClient());
        var source = work.CreateSourceFile("range.bin", FileSize);
        var expected = TestWorkspace.HashOf(source);
        var upload = await UploadAndWaitAsync(work, client, source);

        var half = (int)(upload.Size / 2);
        using var download = await client.OpenDownloadAsync(upload.FileId!, half, Ct);
        Assert.Equal(half, download.RangeStart);
        Assert.Equal(upload.Size, download.TotalSize);
        Assert.Equal(expected, download.Sha256);

        using var tail = new MemoryStream();
        await download.Content.CopyToAsync(tail, Ct);
        Assert.Equal(upload.Size - half, tail.Length);

        var reassembled = Path.Combine(work.SubDirectory("reassembled"), "range.bin");
        var head = await File.ReadAllBytesAsync(source, Ct);
        await File.WriteAllBytesAsync(reassembled, [.. head.Take(half), .. tail.ToArray()], Ct);
        Assert.Equal(expected, TestWorkspace.HashOf(reassembled));

        await client.DeleteFileAsync(upload.FileId!, Ct);
    }

    [Fact]
    public async Task Ack_WrongHashKeepsTheFile_CorrectHashDeletesIt_SecondAckIsSuccess()
    {
        await using var work = new TestWorkspace();
        var client = work.Track(_server.CreateClient());
        var source = work.CreateSourceFile("ack.bin", 64 * 1024);
        var upload = await UploadAndWaitAsync(work, client, source);
        var id = upload.FileId!;

        Assert.Equal(AckResult.HashMismatch, await client.AckAsync(id, new string('b', 64), Ct));
        Assert.Equal(TableFileState.Available, (await FindAsync(client, id)).State);

        Assert.Equal(AckResult.Deleted, await client.AckAsync(id, upload.Sha256!, Ct));

        // Conformance rule 9: a second ack finds the file gone, which is the desired end state.
        Assert.Equal(AckResult.AlreadyGone, await client.AckAsync(id, upload.Sha256!, Ct));
    }

    [Fact]
    public async Task LiveRelay_DownloadStartedDuringUploadCompletesAndAcks()
    {
        await using var work = new TestWorkspace();
        var client = work.Track(_server.CreateClient());
        var source = work.CreateSourceFile("relay.bin", FileSize);
        var bytes = await File.ReadAllBytesAsync(source, Ct);
        var expected = TestWorkspace.HashOf(source);

        var id = await client.CreateUploadAsync("relay.bin", bytes.Length, expected, Ct);
        var half = bytes.Length / 2;
        await using (var firstHalf = new MemoryStream(bytes, 0, half))
        {
            await client.AppendUploadAsync(id, 0, firstHalf, half, Ct);
        }

        var uploading = await FindAsync(client, id);
        Assert.Equal(TableFileState.Uploading, uploading.State);
        Assert.Equal(half, uploading.BytesReceived);
        Assert.Null(uploading.ExpiresAt);

        var queue = work.CreateQueue(client);
        var item = await queue.EnqueueDownloadAsync(uploading, Ct);

        await using (var rest = new MemoryStream(bytes, half, bytes.Length - half))
        {
            await client.AppendUploadAsync(id, half, rest, bytes.Length - half, Ct);
        }

        await WaitForIdleAsync(queue);
        Assert.Equal(TransferState.Done, item.State);
        Assert.Equal(expected, TestWorkspace.HashOf(item.PublishedPath!));
    }

    [Fact]
    public async Task Recover_ResumesATransferLeftBehindByAPreviousRun()
    {
        await using var work = new TestWorkspace();
        var client = work.Track(_server.CreateClient());
        var source = work.CreateSourceFile("recovered.bin", 128 * 1024);
        var expected = TestWorkspace.HashOf(source);

        await using (var abandoned = new TransferQueue(client, work.DefaultOptions()))
        {
            await abandoned.EnqueueUploadAsync(source, Ct);
        }

        var queue = work.CreateQueue(client);
        var recovered = await queue.RecoverAsync(Ct);
        var item = Assert.Single(recovered);

        await WaitForIdleAsync(queue);
        Assert.Equal(TransferState.Done, item.State);
        Assert.Equal(expected, (await FindAsync(client, item.FileId!)).Sha256);

        await client.DeleteFileAsync(item.FileId!, Ct);
    }

    [Fact]
    public async Task WrongApiKey_Fails401()
    {
        using var client = new TableClient(new TableClientOptions
        {
            HostUrl = _server.Url,
            ApiKey = "not-the-key",
            AllowInsecureHttp = true,
        });

        var failure = await Assert.ThrowsAsync<TableApiException>(() => client.ListFilesAsync(Ct));
        Assert.Equal(HttpStatusCode.Unauthorized, failure.Status);
    }

    [Fact]
    public async Task DownloadedTempFile_IsHashedFromItsPartialPrefixOnResume()
    {
        await using var work = new TestWorkspace();
        var source = work.CreateSourceFile("prefix.bin", 512 * 1024);
        var bytes = await File.ReadAllBytesAsync(source, Ct);

        var partial = Path.Combine(work.SubDirectory("partial"), "prefix.part");
        await File.WriteAllBytesAsync(partial, bytes.Take(200_000).ToArray(), Ct);

        using var resumed = await Sha256Hash.CreateFromFilePrefixAsync(partial, 200_000, Ct);
        resumed.AppendData(bytes, 200_000, bytes.Length - 200_000);

        Assert.Equal(TestWorkspace.HashOf(source), Sha256Hash.ToHex(resumed.GetHashAndReset()));
    }

    internal static async Task<TransferItem> UploadAndWaitAsync(TestWorkspace work, TableClient client, string source)
    {
        var queue = work.CreateQueue(client);
        var item = await queue.EnqueueUploadAsync(source, Ct);
        await WaitForIdleAsync(queue);
        Assert.Equal(TransferState.Done, item.State);
        return item;
    }

    internal static async Task<TransferItem> DownloadAndWaitAsync(TestWorkspace work, TableClient client, TableFile file)
    {
        var queue = work.CreateQueue(client);
        var item = await queue.EnqueueDownloadAsync(file, Ct);
        await WaitForIdleAsync(queue);
        return item;
    }

    internal static async Task<TableFile> FindAsync(TableClient client, string id)
    {
        var files = await client.ListFilesAsync(Ct);
        var file = files.FirstOrDefault(f => f.Id == id);
        Assert.NotNull(file);
        return file;
    }

    internal static Task WaitForIdleAsync(TransferQueue queue) =>
        queue.WhenIdle().WaitAsync(TimeSpan.FromMinutes(2), Ct);
}
