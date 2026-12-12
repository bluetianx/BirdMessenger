#nullable enable
using System;
using System.IO;
using System.Threading.Tasks;
using BirdMessenger.Events;

namespace BirdMessenger;

/// <summary>Specifies the HTTP resource, destination and optional resume checkpoint for a download.</summary>
public class TusDownloadRequestOption : TusRequestOptionBase
{
    /// <summary>The HTTP GET URL. A relative URL requires a base address on the HTTP client.</summary>
    public Uri FileLocation { get; set; } = null!;

    /// <summary>The writable stream owned by the caller. For a new download, a seekable stream must be empty.</summary>
    public Stream OutputStream { get; set; } = null!;

    /// <summary>The checkpoint for the original file prefix. Resume requires a seekable stream of exactly the saved length.</summary>
    public TusDownloadCheckpoint? ResumeFrom { get; set; }

    /// <summary>The maximum number of bytes read at once, from 1 through Int32.MaxValue. The default is 1 MiB.</summary>
    public uint DownloadBufferSize = 1 * 1024 * 1024;

    /// <summary>An optional callback awaited after each write. Flush the partial file before persisting a checkpoint.</summary>
    /// <remarks>For a known length, the client reports 100% after verifying the download. Requesting cancellation
    /// from that notification and returning normally leaves the download complete.</remarks>
    public Func<DownloadProgressEvent, Task>? OnProgressAsync { get; set; }

    /// <summary>An optional callback awaited once all bytes have been written and the final length has been checked.</summary>
    public Func<DownloadCompletedEvent, Task>? OnCompletedAsync { get; set; }

    /// <summary>An optional callback invoked before a transfer error propagates. Caller cancellation skips this callback.</summary>
    public Func<DownloadExceptionEvent, Task>? OnFailedAsync { get; set; }
}
