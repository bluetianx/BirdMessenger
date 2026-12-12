using System.Net.Http;

namespace BirdMessenger.Events;

/// <summary>Provides the HTTP response for a completed upload.</summary>
public class UploadCompletedEvent:UploadEvent
{
    /// <summary>Creates a completion notification for the upload.</summary>
    /// <param name="tusRequestOption">The options supplied for the upload.</param>
    /// <param name="httpResp">The final HTTP response.</param>
    public UploadCompletedEvent(TusRequestOptionBase tusRequestOption,HttpResponseMessage httpResp) : base(tusRequestOption)
    {
        OriginResponseMessage = httpResp;
    }
    
    /// <summary>The response that completed the upload.</summary>
    public HttpResponseMessage OriginResponseMessage { get; }
}