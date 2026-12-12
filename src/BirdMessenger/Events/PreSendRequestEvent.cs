using System.Net.Http;

namespace BirdMessenger.Events;

/// <summary>Exposes an outgoing request before it is sent.</summary>
public sealed class PreSendRequestEvent:UploadEvent
{
    /// <summary>Creates a notification for an outgoing HTTP request.</summary>
    /// <param name="reqOption">The options for this request.</param>
    /// <param name="httpRequestMsg">The HTTP request about to be sent.</param>
    public PreSendRequestEvent(TusRequestOptionBase reqOption, HttpRequestMessage httpRequestMsg)
    :base(reqOption)
    {
        HttpRequestMsg = httpRequestMsg;
    }

    /// <summary>The request to inspect or customize. Preserve the download URI, method, byte range and encoding.</summary>
    public HttpRequestMessage HttpRequestMsg { get;  }
}