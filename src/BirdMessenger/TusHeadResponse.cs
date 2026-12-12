using BirdMessenger.Abstractions;

namespace BirdMessenger;

/// <summary>Reports the current state of a tus upload.</summary>
public class TusHeadResponse:TusResponseBase
{
    /// <summary>The number of bytes accepted by the server and the offset for the next PATCH request.</summary>
    public long UploadOffset { get; set; }
    
    /// <summary>The declared file size in bytes, or -1 if the length header is missing or invalid.</summary>
    public long UploadLength { get; set; }
}