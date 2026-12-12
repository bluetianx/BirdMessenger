using System;
using BirdMessenger.Abstractions;

namespace BirdMessenger;

/// <summary>Dispose the HTTP messages after use. The output stream belongs to the caller.</summary>
public class TusDownloadResponse : TusResponseBase, IDisposable
{
    public long DownloadedSize { get; set; }
    public long TotalSize { get; set; }

    public void Dispose()
    {
        OriginResponseMessage?.Dispose();
        OriginHttpRequestMessage?.Dispose();
    }
}
