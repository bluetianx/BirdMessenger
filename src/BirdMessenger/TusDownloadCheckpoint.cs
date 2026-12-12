using System;
using System.Net.Http.Headers;

namespace BirdMessenger;

/// <summary>Identifies a downloaded prefix and the server representation it belongs to.</summary>
public sealed class TusDownloadCheckpoint
{
    /// <summary>The absolute URI of the original download.</summary>
    public Uri FileLocation { get; }

    /// <summary>The byte length of the saved prefix and the starting offset of the next range.</summary>
    public long Offset { get; }

    /// <summary>The strong entity tag, including the surrounding double quotes.</summary>
    public string ETag { get; }

    /// <summary>The full file size in bytes, or null if it was unknown when the checkpoint was created.</summary>
    public long? TotalSize { get; }

    /// <summary>Restores a checkpoint for a partial file whose saved bytes have not changed.</summary>
    /// <param name="fileLocation">The absolute URI of the original file.</param>
    /// <param name="offset">The positive length of the saved prefix in bytes.</param>
    /// <param name="etag">The quoted strong entity tag returned by the server.</param>
    /// <param name="totalSize">The full file length in bytes, if known.</param>
    /// <exception cref="ArgumentException">The URI is missing or relative, or the entity tag is invalid or weak.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The offset is not positive or reaches the known file length.</exception>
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
