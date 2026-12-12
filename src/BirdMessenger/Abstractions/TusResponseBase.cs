using System.Net.Http;

namespace BirdMessenger.Abstractions;

/// <summary>Provides access to the underlying HTTP exchange and the negotiated tus version.</summary>
public abstract class TusResponseBase
{
    /// <summary>The HTTP response, when one was received.</summary>
    public HttpResponseMessage OriginResponseMessage { get; set; }
    
    
    /// <summary>The HTTP request associated with the operation, when available.</summary>
    public HttpRequestMessage OriginHttpRequestMessage { get; set; }
    
    /// <summary>The tus version reported by the server, or <see cref="TusVersion.Unknown"/> when unavailable.</summary>
    public TusVersion TusResumableVersion { get; set; }
}