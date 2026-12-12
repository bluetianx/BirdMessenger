using System.ComponentModel;

namespace BirdMessenger;

/// <summary>Selects how to send data to a tus resource.</summary>
public enum UploadType
{
    /// <summary>No upload mode is selected. Choose Stream or Chunk before uploading.</summary>
    Unknown = 0,
    
    /// <summary>Send successive PATCH requests, each with at most one buffer of data.</summary>
    [Description("Chunk")]
    Chunk = 1,
    
    /// <summary>Stream data through a single PATCH request.</summary>
    [Description("Stream")]
    Stream = 2,
}