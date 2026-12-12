namespace BirdMessenger.Events;

/// <summary>Reports cumulative upload progress in bytes.</summary>
public sealed class UploadProgressEvent:UploadEvent
{
    /// <summary>Initializes progress tracking for the upload.</summary>
    /// <param name="tusRequestOption">The options supplied for the upload.</param>
    /// <param name="totalSize">The total number of bytes in the file, or null when unknown.</param>
    public UploadProgressEvent(TusRequestOptionBase tusRequestOption,long? totalSize) : base(tusRequestOption)
    {
        TotalSize = totalSize;
    }

    /// <summary>The total number of bytes in the file, or null when unknown.</summary>
    public long? TotalSize { get; }

    /// <summary>The cumulative number of bytes sent. Query the server for the confirmed offset before resuming.</summary>
    public long UploadedSize { get; set; }
}