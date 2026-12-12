#nullable enable
namespace BirdMessenger.Events;

/// <summary>Reports cumulative download progress in bytes.</summary>
public sealed class DownloadProgressEvent : DownloadEvent
{
    /// <summary>Initializes progress tracking for the download.</summary>
    /// <param name="tusRequestOption">The options supplied for the download.</param>
    /// <param name="totalSize">The total number of bytes in the file, or null when unknown.</param>
    public DownloadProgressEvent(TusRequestOptionBase tusRequestOption, long? totalSize) : base(tusRequestOption)
    {
        TotalSize = totalSize;
    }

    /// <summary>The total number of bytes in the file, or null when unknown.</summary>
    public long? TotalSize { get; }

    /// <summary>The bytes written so far, including the previously saved prefix.</summary>
    public long DownloadedSize { get; set; }

    /// <summary>A checkpoint for the current prefix, or null if resuming is unavailable. Save it with the matching file.</summary>
    public TusDownloadCheckpoint? Checkpoint { get; internal set; }
}
