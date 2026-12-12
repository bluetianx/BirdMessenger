using System;
using System.Net.Http;
using System.Security.Cryptography.X509Certificates;

namespace BirdMessenger.Infrastructure
{
    /// <summary>Indicates a tus protocol violation, a rejected request or an invalid download response.</summary>
    public  class TusException : Exception
    {
        /// <summary>Creates an exception with optional HTTP context.</summary>
        /// <param name="message">A description of the failure.</param>
        /// <param name="originHttpRequest">The request that caused the failure, if available.</param>
        /// <param name="originHttpResponse">The response returned by the server, if available.</param>
        public TusException(string message,HttpRequestMessage originHttpRequest =default,HttpResponseMessage originHttpResponse=default) : base(message)
        {
            OriginHttpRequest = originHttpRequest;
            OriginHttpResponse = originHttpResponse;
        }
        
        /// <summary>The request related to the failure, if available.</summary>
        public HttpRequestMessage OriginHttpRequest { get; private set; }
        
        /// <summary>The response related to the failure, if available.</summary>
        public HttpResponseMessage OriginHttpResponse { get; private set; }
    }
}