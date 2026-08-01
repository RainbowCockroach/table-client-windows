using System.Security.Cryptography;
using Table.Core.Api;
using Table.Core.Transfer;

namespace Table.Core.Tests;

/// <summary>A throwaway directory tree plus the client and queue wired to it.</summary>
internal sealed class TestWorkspace : IAsyncDisposable
{
    private readonly List<IDisposable> _disposables = [];
    private readonly List<TransferQueue> _queues = [];

    public TestWorkspace()
    {
        Root = Path.Combine(Path.GetTempPath(), "table-client-tests", Guid.NewGuid().ToString("n"));
        Directory.CreateDirectory(Root);
        StateDirectory = SubDirectory("state");
        DownloadsDirectory = SubDirectory("downloads");
    }

    public string Root { get; }

    public string StateDirectory { get; }

    public string DownloadsDirectory { get; }

    public string SubDirectory(string name)
    {
        var path = Path.Combine(Root, name);
        Directory.CreateDirectory(path);
        return path;
    }

    public string CreateSourceFile(string name, int size, int seed = 1)
    {
        var path = Path.Combine(SubDirectory("source"), name);
        var bytes = new byte[size];
        new Random(seed).NextBytes(bytes);
        File.WriteAllBytes(path, bytes);
        return path;
    }

    public static string HashOf(string path)
    {
        using var stream = File.OpenRead(path);
        return Convert.ToHexStringLower(SHA256.HashData(stream));
    }

    public TransferQueue CreateQueue(TableClient client, TransferOptions? options = null)
    {
        var queue = new TransferQueue(client, options ?? DefaultOptions());
        queue.Start();
        _queues.Add(queue);
        return queue;
    }

    public TransferOptions DefaultOptions() => new()
    {
        StateDirectory = StateDirectory,
        DownloadsDirectory = DownloadsDirectory,
        RetryBaseDelay = TimeSpan.FromMilliseconds(200),
        RetryMaxDelay = TimeSpan.FromSeconds(2),
    };

    public T Track<T>(T disposable) where T : IDisposable
    {
        _disposables.Add(disposable);
        return disposable;
    }

    public async ValueTask DisposeAsync()
    {
        foreach (var queue in _queues)
        {
            await queue.DisposeAsync();
        }

        foreach (var disposable in _disposables)
        {
            disposable.Dispose();
        }

        try
        {
            Directory.Delete(Root, recursive: true);
        }
        catch (IOException)
        {
        }
    }
}
