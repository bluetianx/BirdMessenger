using System;
using BirdMessenger.Collections;

namespace BirdMessenger;

/// <summary>Specifies the resource to create on the tus server.</summary>
public class TusCreateRequestOption:TusRequestOptionBase
{
    /// <summary>The server URL that accepts upload creation requests.</summary>
    public Uri Endpoint { get; set; }
    
    /// <summary>The total number of bytes to upload. Set this to zero when deferring the length.</summary>
    public long UploadLength { get; set; }
    
    /// <summary>Set to true to send Upload-Defer-Length and declare the size later in a PATCH request.</summary>
    public bool IsUploadDeferLength { get; set; }

    /// <summary>Client metadata to send in Upload-Metadata. Supply plain text values for Base64 encoding.</summary>
    public MetadataCollection Metadata = new MetadataCollection();
    
}