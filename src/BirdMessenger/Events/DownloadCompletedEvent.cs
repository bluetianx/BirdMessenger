using System.Net.Http;

namespace BirdMessenger.Events;

/// <summary>Provides the HTTP response for a completed download.</summary>
public class DownloadCompletedEvent : DownloadEvent
{
    /// <summary>Creates a completion notification for the download.</summary>
    /// <param name="tusRequestOption">The options supplied for the download.</param>
    /// <param name="httpResp">The final HTTP response.</param>
    public DownloadCompletedEvent(TusRequestOptionBase tusRequestOption, HttpResponseMessage httpResp) : base(
        tusRequestOption)
    {
        OriginResponseMessage = httpResp;
    }

    /// <summary>The response that completed the download.</summary>
    public HttpResponseMessage OriginResponseMessage { get; }
}
