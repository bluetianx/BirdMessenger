using System;
using System.Net.Http;

namespace BirdMessenger.Events;

/// <summary>Provides the exception and HTTP messages available when a download fails.</summary>
public class DownloadExceptionEvent : DownloadEvent
{
    /// <summary>Creates an error notification for the download.</summary>
    /// <param name="tusRequestOption">The options supplied for the download.</param>
    /// <param name="exception">The transfer error.</param>
    public DownloadExceptionEvent(TusRequestOptionBase tusRequestOption, Exception exception) : base(tusRequestOption)
    {
        Exception = exception;
    }

    /// <summary>The server response, if one was received.</summary>
    public HttpResponseMessage OriginResponseMessage { get; set; }

    /// <summary>The request associated with the failure, if available.</summary>
    public HttpRequestMessage OriginHttpRequestMessage { get; set; }

    /// <summary>The error that interrupted the download.</summary>
    public Exception Exception { get; }
}
