using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using BirdMessenger.Abstractions;
using BirdMessenger.Collections;
using BirdMessenger.Infrastructure;

namespace BirdMessenger
{
    /// <summary>Uses a shared HTTP client for tus operations and resumable HTTP downloads.</summary>
    public class TusClient : ITusClient
    {
        private readonly HttpClient _httpClient;

        /// <summary>Creates a client for uploads and downloads.</summary>
        /// <param name="httpClient">The HTTP client to reuse. Its lifetime remains with the caller.</param>
        /// <exception cref="ArgumentNullException"><paramref name="httpClient"/> is null.</exception>
        public TusClient(HttpClient httpClient)
        {
            if (httpClient is null)
            {
                throw new ArgumentNullException(nameof(httpClient));
            }

            _httpClient = httpClient;

        }

        /// <summary>Creates a tus upload resource with a POST request.</summary>
        /// <param name="reqOption">The creation endpoint, file metadata and upload length or deferred-length flag.</param>
        /// <param name="ct">A token that requests cancellation of the operation.</param>
        /// <returns>The upload URL to use for subsequent HEAD, PATCH and DELETE requests.</returns>
        /// <exception cref="ArgumentException">The options or endpoint are missing, the length is negative, or a positive length is marked as deferred.</exception>
        /// <exception cref="Infrastructure.TusException">The server rejected creation or returned an invalid upload location or protocol header.</exception>
        /// <exception cref="OperationCanceledException">The request was canceled.</exception>
        public async Task<TusCreateResponse> TusCreateAsync(TusCreateRequestOption reqOption, CancellationToken ct = default)
        {
            var resp = await _httpClient.TusCreateAsync(reqOption, ct);

            return resp;
        }

        /// <summary>Queries a tus upload to find the next byte the server expects.</summary>
        /// <param name="reqOption">The upload URL returned by the creation request and any additional headers.</param>
        /// <param name="ct">A token that requests cancellation of the operation.</param>
        /// <returns>The server offset and the declared upload length, or a negative length if unknown.</returns>
        /// <exception cref="ArgumentNullException">The options or upload URL are missing.</exception>
        /// <exception cref="Infrastructure.TusException">The server rejected the HEAD request, omitted a required header or returned an out-of-range offset.</exception>
        /// <exception cref="OperationCanceledException">The request was canceled.</exception>
        public async Task<TusHeadResponse> TusHeadAsync(TusHeadRequestOption reqOption, CancellationToken ct = default)
        {
            var resp = await _httpClient.TusHeadAsync(reqOption, ct);

            return resp;
        }

        /// <summary>Continues a tus upload from the server offset using a stream or a sequence of chunks.</summary>
        /// <remarks>
        /// Register <see cref="TusPatchRequestOption.OnFailedAsync"/> to observe transfer failures. A returned
        /// response can describe an incomplete upload.
        /// </remarks>
        /// <param name="reqOption">The upload URL, input stream, transfer mode and progress or failure callbacks.</param>
        /// <param name="ct">A token that requests cancellation of the operation.</param>
        /// <returns>The reported byte count, which can be partial after an interruption. Use HEAD to verify the server offset.</returns>
        /// <exception cref="ArgumentNullException">The options, upload URL or input stream are missing.</exception>
        /// <exception cref="ArgumentOutOfRangeException">The buffer size must fit a positive Int32 and the transfer mode must be Stream or Chunk.</exception>
        public async Task<TusPatchResponse> TusPatchAsync(TusPatchRequestOption reqOption, CancellationToken ct = default)
        {
            var resp = await _httpClient.TusPatchAsync(reqOption, ct);

            return resp;
        }

        /// <summary>Queries the server for the tus versions and extensions it supports.</summary>
        /// <param name="reqOption">The tus server endpoint and any additional headers.</param>
        /// <param name="ct">A token that requests cancellation of the operation.</param>
        /// <returns>The supported protocol versions and extension names.</returns>
        /// <exception cref="ArgumentNullException">The options or server endpoint are missing.</exception>
        /// <exception cref="Infrastructure.TusException">The server rejected OPTIONS or omitted a required protocol header.</exception>
        /// <exception cref="OperationCanceledException">The request was canceled.</exception>
        public async Task<TusOptionResponse> TusOptionAsync(TusOptionRequestOption reqOption, CancellationToken ct)
        {
            var resp = await _httpClient.TusOptionAsync(reqOption, ct);

            return resp;
        }

        /// <summary>Deletes a tus upload on a server that supports the termination extension.</summary>
        /// <param name="reqOption">The upload URL to delete and any additional headers.</param>
        /// <param name="ct">A token that requests cancellation of the operation.</param>
        /// <returns>The server response to the DELETE request.</returns>
        /// <exception cref="ArgumentNullException">The options or upload URL are missing.</exception>
        /// <exception cref="Infrastructure.TusException">The server rejected deletion or omitted a required protocol header.</exception>
        /// <exception cref="OperationCanceledException">The request was canceled.</exception>
        public async Task<TusDeleteResponse> TusDeleteAsync(TusDeleteRequestOption reqOption, CancellationToken ct)
        {
            var resp = await _httpClient.TusDeleteAsync(reqOption, ct);

            return resp;
        }

        /// <summary>Downloads a file using HTTP GET, optionally resuming a verified partial download.</summary>
        /// <remarks>
        /// Resuming requires the original file prefix, a matching strong ETag and a single HTTP 206 response
        /// covering the remaining range. Transfer errors propagate after the failure callback.
        /// </remarks>
        /// <param name="reqOption">The download URL, caller-owned output stream and optional checkpoint for that stream.</param>
        /// <param name="ct">A token that requests cancellation of the operation.</param>
        /// <returns>The final byte counts and HTTP messages. Dispose the response and close the output stream separately.</returns>
        /// <exception cref="ArgumentNullException">A required client, option, URI or output stream is missing.</exception>
        /// <exception cref="ArgumentOutOfRangeException">The download buffer size must fit a positive Int32.</exception>
        /// <exception cref="ArgumentException">The stream, URL, request headers or checkpoint are incompatible.</exception>
        /// <exception cref="Infrastructure.TusException">The response status, byte range or strong ETag failed validation.</exception>
        /// <exception cref="System.IO.IOException">The stream failed or the transfer ended before the expected length.</exception>
        /// <exception cref="OperationCanceledException">The download was canceled.</exception>
        public Task<TusDownloadResponse> TusDownloadAsync(TusDownloadRequestOption reqOption,
            CancellationToken ct = default)
            => _httpClient.TusDownloadAsync(reqOption, ct);
    }
}
