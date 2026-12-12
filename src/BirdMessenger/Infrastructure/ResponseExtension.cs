using System.Linq;
using System.Net.Http;

namespace BirdMessenger.Infrastructure
{
    /// <summary>Reads required or optional headers from HTTP responses.</summary>
    public static class ResponseExtension
    {
        /// <summary>Reads the first value of a required response header.</summary>
        /// <param name="response">The HTTP response to inspect.</param>
        /// <param name="key">The header name.</param>
        /// <returns>The first value of the specified header.</returns>
        /// <exception cref="TusException">The specified header is missing.</exception>
        public static string GetValueOfHeader(this HttpResponseMessage response, string key)
        {
            if (response.Headers.TryGetValues(key, out var values))
            {
                return values.First();
            }
            else
            {
                throw new TusException($"no found header of {key}");
            }
        }

        /// <summary>Reads the first value of an optional response header.</summary>
        /// <param name="response">The HTTP response to inspect.</param>
        /// <param name="key">The header name.</param>
        /// <returns>The first value, or an empty string when the header is missing.</returns>
        public static string GetValueOfHeaderWithoutException(this HttpResponseMessage response, string key)
        {
            if (response.Headers.TryGetValues(key, out var values))
            {
                return values.First();
            }
            else
            {
                return string.Empty;
            }
        }
    }
}