using System;
using BirdMessenger.Abstractions;

namespace BirdMessenger;

/// <summary>Describes a completed download. Dispose the response to release its HTTP messages.</summary>
public class TusDownloadResponse : TusResponseBase, IDisposable
{
    /// <summary>The cumulative number of bytes written, including the prefix from any resumed download.</summary>
    public long DownloadedSize { get; set; }

    /// <summary>The full file size in bytes, measured at completion when the server omitted the length.</summary>
    public long TotalSize { get; set; }

    /// <summary>Releases the HTTP request and response. The caller retains ownership of the output stream.</summary>
    public void Dispose()
    {
        OriginResponseMessage?.Dispose();
        OriginHttpRequestMessage?.Dispose();
    }
}
