using System.Net;

namespace Table.Core.Api;

/// <summary>A server response the caller did not ask for: any status the operation does not model as a result.</summary>
public sealed class TableApiException : Exception
{
    public TableApiException(HttpStatusCode status, string message, long? uploadOffset = null)
        : base(message)
    {
        Status = status;
        UploadOffset = uploadOffset;
    }

    public HttpStatusCode Status { get; }

    /// <summary>The server's committed offset, when it sent one (409 on <c>PATCH</c>).</summary>
    public long? UploadOffset { get; }

    /// <summary>Whether retrying the same request could plausibly succeed; permanent failures need a different request.</summary>
    public bool IsRetryable => Status is HttpStatusCode.RequestTimeout
        or HttpStatusCode.TooManyRequests
        or HttpStatusCode.RequestedRangeNotSatisfiable
        or >= HttpStatusCode.InternalServerError;
}
