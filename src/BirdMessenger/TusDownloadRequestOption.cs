#nullable enable
using System;
using System.IO;
using System.Threading.Tasks;
using BirdMessenger.Events;

namespace BirdMessenger;

public class TusDownloadRequestOption : TusRequestOptionBase
{
    /// <summary>URL of a file that can be retrieved via HTTP GET.</summary>
    public Uri FileLocation { get; set; } = null!;

    /// <summary>Caller-owned writable stream. A seekable stream must be empty for a fresh download.</summary>
    public Stream OutputStream { get; set; } = null!;

    /// <summary>To resume, reopen the original partial file and supply its matching checkpoint.</summary>
    public TusDownloadCheckpoint? ResumeFrom { get; set; }

    /// <summary>Maximum number of bytes to read at once. Defaults to 1 MiB.</summary>
    public uint DownloadBufferSize = 1 * 1024 * 1024;

    /// <summary>Invoked after a successful write. Save the checkpoint with the matching output bytes.</summary>
    public Func<DownloadProgressEvent, Task>? OnProgressAsync { get; set; }

    public Func<DownloadCompletedEvent, Task>? OnCompletedAsync { get; set; }

    /// <summary>Notifies transfer errors before they propagate. Caller cancellation skips this callback.</summary>
    public Func<DownloadExceptionEvent, Task>? OnFailedAsync { get; set; }
}
