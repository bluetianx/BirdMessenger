using BirdMessenger.Abstractions;

namespace BirdMessenger;

/// <summary>Reports how far an upload progressed, including any bytes uploaded earlier.</summary>
public class TusPatchResponse:TusResponseBase
{
    /// <summary>The cumulative byte count reported by the transfer. Query the server offset before resuming.</summary>
    public long UploadedSize { get; set; }
}