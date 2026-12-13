using BirdMessenger.Collections;
using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace BirdMessenger
{
    /// <summary>Creates, inspects, uploads to and deletes tus resources, and queries server capabilities.</summary>
    public interface ITusClient
    {
        /// <summary>Creates a tus upload resource with a POST request.</summary>
        /// <param name="reqOption">The creation endpoint, file metadata and upload length or deferred-length flag.</param>
        /// <param name="ct">A token that requests cancellation of the operation.</param>
        /// <returns>The upload URL to use for subsequent HEAD, PATCH and DELETE requests.</returns>
        /// <exception cref="ArgumentException">The options or endpoint are missing, the length is negative, or a positive length is marked as deferred.</exception>
        /// <exception cref="Infrastructure.TusException">The server rejected creation or returned an invalid upload location or protocol header.</exception>
        /// <exception cref="OperationCanceledException">The request was canceled.</exception>
        Task<TusCreateResponse> TusCreateAsync(TusCreateRequestOption reqOption, CancellationToken ct = default);

        /// <summary>Queries a tus upload to find the next byte the server expects.</summary>
        /// <param name="reqOption">The upload URL returned by the creation request and any additional headers.</param>
        /// <param name="ct">A token that requests cancellation of the operation.</param>
        /// <returns>The server offset and the declared upload length, or a negative length if unknown.</returns>
        /// <exception cref="ArgumentNullException">The options or upload URL are missing.</exception>
        /// <exception cref="Infrastructure.TusException">The server rejected the HEAD request, omitted a required header or returned an out-of-range offset.</exception>
        /// <exception cref="OperationCanceledException">The request was canceled.</exception>
        Task<TusHeadResponse> TusHeadAsync(TusHeadRequestOption reqOption, CancellationToken ct = default);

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
        Task<TusPatchResponse> TusPatchAsync(TusPatchRequestOption reqOption, CancellationToken ct = default);


        /// <summary>Queries the server for the tus versions and extensions it supports.</summary>
        /// <param name="reqOption">The tus server endpoint and any additional headers.</param>
        /// <param name="ct">A token that requests cancellation of the operation.</param>
        /// <returns>The supported protocol versions and extension names.</returns>
        /// <exception cref="ArgumentNullException">The options or server endpoint are missing.</exception>
        /// <exception cref="Infrastructure.TusException">The server rejected OPTIONS or omitted a required protocol header.</exception>
        /// <exception cref="OperationCanceledException">The request was canceled.</exception>
        Task<TusOptionResponse> TusOptionAsync( TusOptionRequestOption reqOption, CancellationToken ct);

        /// <summary>Deletes a tus upload on a server that supports the termination extension.</summary>
        /// <param name="reqOption">The upload URL to delete and any additional headers.</param>
        /// <param name="ct">A token that requests cancellation of the operation.</param>
        /// <returns>The server response to the DELETE request.</returns>
        /// <exception cref="ArgumentNullException">The options or upload URL are missing.</exception>
        /// <exception cref="Infrastructure.TusException">The server rejected deletion or omitted a required protocol header.</exception>
        /// <exception cref="OperationCanceledException">The request was canceled.</exception>
        Task<TusDeleteResponse> TusDeleteAsync(TusDeleteRequestOption reqOption, CancellationToken ct);
    }
}
