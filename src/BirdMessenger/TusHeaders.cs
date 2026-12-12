using System;
using System.Collections.Generic;

namespace BirdMessenger;

/// <summary>Defines the header names and media type used in tus requests and responses.</summary>
public static class TusHeaders
{
    private static readonly HashSet<string> TusReservedWords = new(StringComparer.OrdinalIgnoreCase);

    static TusHeaders()
    {
        TusReservedWords.Add(UploadLength);
        TusReservedWords.Add(UploadOffset);
        TusReservedWords.Add(UploadMetadata);
        TusReservedWords.Add(TusResumable);
        TusReservedWords.Add(Location);
        TusReservedWords.Add(UploadDeferLength);
        TusReservedWords.Add(ContentType);
        TusReservedWords.Add(UploadChecksum);
        TusReservedWords.Add(UploadConcat);
        TusReservedWords.Add(UploadContentTypeValue);
        TusReservedWords.Add(TusVersion);
        TusReservedWords.Add(TusMaxSize);
        TusReservedWords.Add(TusExtension);
    }

    /// <summary>The header specifying the total upload size in bytes.</summary>
    public const string UploadLength = "Upload-Length";

    /// <summary>The header identifying the next byte the server expects.</summary>
    public const string UploadOffset = "Upload-Offset";

    /// <summary>The header containing comma-separated metadata keys and Base64-encoded values.</summary>
    public const string UploadMetadata = "Upload-Metadata";

    /// <summary>The header identifying the tus protocol version used for the request or response.</summary>
    public const string TusResumable = "Tus-Resumable";

    /// <summary>The response header containing the URL of a newly created upload.</summary>
    public const string Location = "Location";

    /// <summary>The header that signals a deferred upload length when its value is 1.</summary>
    public const string UploadDeferLength = "Upload-Defer-Length";

    /// <summary>The header that identifies the media type of the request body.</summary>
    public const string ContentType = "Content-Type";

    /// <summary>The header containing the checksum algorithm and digest for a PATCH request.</summary>
    public const string UploadChecksum = "Upload-Checksum";

    /// <summary>The header identifying a partial upload or the uploads to concatenate.</summary>
    public const string UploadConcat = "Upload-Concat";

    /// <summary>The media type required for the body of a tus PATCH request.</summary>
    public const string UploadContentTypeValue= "application/offset+octet-stream";

    /// <summary>The header listing the protocol versions supported by the server.</summary>
    public const string TusVersion = "Tus-Version";

    /// <summary>The header specifying the maximum upload size in bytes.</summary>
    public const string TusMaxSize = "Tus-Max-Size";

    /// <summary>The header listing the tus extensions supported by the server.</summary>
    public const string TusExtension = "Tus-Extension";

    /// <summary>Checks whether a name is reserved by the client.</summary>
    /// <param name="headerName">The candidate header name.</param>
    /// <returns>True for a reserved name, using a case-insensitive comparison.</returns>
    public static bool IsReserved(string headerName)
    {
        return string.IsNullOrWhiteSpace(headerName) is false &&
               TusReservedWords.Contains(headerName);
    }
}
