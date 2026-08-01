namespace Table.Core.Tests;

/// <summary>Arms the server's test-only <c>X-Test-Drop-After</c> (root DESIGN §2) on the first matching request, then gets out of the way.</summary>
internal sealed class DropAfterHandler : DelegatingHandler
{
    private readonly HttpMethod _method;
    private readonly string _pathPrefix;
    private readonly long _dropAfter;
    private int _armed = 1;

    public DropAfterHandler(HttpMethod method, string pathPrefix, long dropAfter)
        : base(new SocketsHttpHandler())
    {
        _method = method;
        _pathPrefix = pathPrefix;
        _dropAfter = dropAfter;
    }

    public List<string> MatchingRequests { get; } = [];

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        if (Matches(request))
        {
            lock (MatchingRequests)
            {
                MatchingRequests.Add(Describe(request));
            }

            if (Interlocked.Exchange(ref _armed, 0) == 1)
            {
                request.Headers.TryAddWithoutValidation("X-Test-Drop-After", _dropAfter.ToString());
            }
        }

        return base.SendAsync(request, cancellationToken);
    }

    private bool Matches(HttpRequestMessage request)
    {
        var path = request.RequestUri?.AbsolutePath ?? string.Empty;
        return request.Method == _method && path.StartsWith(_pathPrefix, StringComparison.Ordinal) && path.Length > _pathPrefix.Length;
    }

    private static string Describe(HttpRequestMessage request)
    {
        var range = request.Headers.Range?.ToString();
        var offset = request.Headers.TryGetValues("Upload-Offset", out var values) ? values.FirstOrDefault() : null;
        return $"{request.Method} {request.RequestUri?.AbsolutePath} range={range ?? "-"} offset={offset ?? "-"}";
    }
}
