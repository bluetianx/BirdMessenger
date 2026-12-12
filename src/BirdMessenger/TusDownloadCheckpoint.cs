using System;
using System.Net.Http.Headers;

namespace BirdMessenger;

/// <summary>Resume only with the exact prefix previously written for this URI and strong ETag.</summary>
public sealed class TusDownloadCheckpoint
{
    public Uri FileLocation { get; }
    /// <summary>Number of bytes already written, also the start of the next range.</summary>
    public long Offset { get; }
    /// <summary>Strong entity tag, including the surrounding double quotes.</summary>
    public string ETag { get; }
    public long? TotalSize { get; }

    public TusDownloadCheckpoint(Uri fileLocation, long offset, string etag, long? totalSize = null)
    {
        if (fileLocation == null || !fileLocation.IsAbsoluteUri)
            throw new ArgumentException("An absolute download URI is required.", nameof(fileLocation));
        if (offset <= 0 || offset >= totalSize)
            throw new ArgumentOutOfRangeException(nameof(offset));
        if (!EntityTagHeaderValue.TryParse(etag, out var tag) || tag.IsWeak || tag.Tag == "*")
            throw new ArgumentException("A strong ETag is required.", nameof(etag));

        FileLocation = fileLocation;
        Offset = offset;
        ETag = tag.Tag;
        TotalSize = totalSize;
    }
}
