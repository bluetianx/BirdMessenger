using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Threading;
using System.Threading.Tasks;
using BirdMessenger.Events;
using BirdMessenger.Infrastructure;

namespace BirdMessenger.Internal;

internal static class DownloadTransfer
{
    internal static async Task<TusDownloadResponse> RunAsync(
        HttpClient httpClient, TusDownloadRequestOption reqOption, CancellationToken ct)
    {
        if (httpClient == null) throw new ArgumentNullException(nameof(httpClient));
        if (reqOption == null) throw new ArgumentNullException(nameof(reqOption));
        if (reqOption.FileLocation == null) throw new ArgumentNullException(nameof(reqOption.FileLocation));
        var output = reqOption.OutputStream ?? throw new ArgumentNullException(nameof(reqOption.OutputStream));
        if (!output.CanWrite) throw new ArgumentException("A writable stream is required.", nameof(reqOption.OutputStream));
        var size = reqOption.DownloadBufferSize;
        if (size == 0 || size > int.MaxValue) throw new ArgumentOutOfRangeException(nameof(reqOption.DownloadBufferSize));
        ct.ThrowIfCancellationRequested();

        var uri = reqOption.FileLocation.IsAbsoluteUri
            ? reqOption.FileLocation
            : new Uri(httpClient.BaseAddress ?? throw new ArgumentException("Missing base address."), reqOption.FileLocation);
        var resume = reqOption.ResumeFrom;
        if (resume != null && (!output.CanSeek || uri != resume.FileLocation))
            throw new ArgumentException("Resume requires the original URI and a seekable output.", nameof(reqOption.ResumeFrom));
        var offset = resume?.Offset ?? 0;
        if (output.CanSeek && output.Length != offset)
            throw new ArgumentException("Output length does not match the expected prefix.", nameof(reqOption.OutputStream));

        var request = new HttpRequestMessage(HttpMethod.Get, uri);
        var result = new TusDownloadResponse { OriginHttpRequestMessage = request };
        var completed = false;
        try
        {
            await PrepareRequestAsync(httpClient, request, reqOption, resume).ConfigureAwait(false);
            var response = await httpClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct)
                .ConfigureAwait(false);
            result.OriginResponseMessage = response;
            var total = ValidateHeaders(request, response, resume);
            var effectiveUri = response.RequestMessage?.RequestUri ?? request.RequestUri;
            if (resume != null && effectiveUri != uri)
                throw new TusException("Cannot resume across a redirect.", request, response);

            if (output.CanSeek)
            {
                if (output.Length != offset) throw new IOException("Output length changed during the request.");
                output.Position = offset;
            }
            var tag = response.Headers.ETag;
            var etag = effectiveUri == uri && tag != null && !tag.IsWeak && tag.Tag != "*" ? tag.Tag : null;
            var version = response.GetValueOfHeaderWithoutException(TusHeaders.TusResumable);
            if (!string.IsNullOrEmpty(version)) result.TusResumableVersion = version.ConvertToTusVersion();

#if NET5_0_OR_GREATER
            using var input = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
#else
            using var input = await response.Content.ReadAsStreamAsync().ConfigureAwait(false);
#endif
            var written = await CopyAsync(input, output, (int)size, offset, total, uri, etag, reqOption, ct)
                .ConfigureAwait(false);
            result.DownloadedSize = written;
            result.TotalSize = total ?? written;
            completed = true;
            if (reqOption.OnCompletedAsync != null)
                await reqOption.OnCompletedAsync(new DownloadCompletedEvent(reqOption, response)).ConfigureAwait(false);
            return result;
        }
        catch (Exception ex)
        {
            try
            {
                if (!completed && !(ex is OperationCanceledException && ct.IsCancellationRequested)
                    && reqOption.OnFailedAsync != null)
                {
                    await reqOption.OnFailedAsync(new DownloadExceptionEvent(reqOption, ex)
                    {
                        OriginHttpRequestMessage = request,
                        OriginResponseMessage = result.OriginResponseMessage
                    }).ConfigureAwait(false);
                }
            }
            catch (Exception callbackError) { throw new AggregateException(ex, callbackError); }
            finally { result.Dispose(); }
            throw;
        }
    }

    private static async Task PrepareRequestAsync(HttpClient httpClient, HttpRequestMessage request,
        TusDownloadRequestOption reqOption, TusDownloadCheckpoint resume)
    {
        var uri = request.RequestUri;
        request.Headers.Add(TusHeaders.TusResumable, reqOption.TusVersion.GetEnumDescription());
        reqOption.AddCustomHttpHeaders(request);
        if (request.Headers.Contains("Range") || request.Headers.Contains("If-Range") ||
            request.Headers.Contains("Accept-Encoding") || httpClient.DefaultRequestHeaders.Contains("Range") ||
            httpClient.DefaultRequestHeaders.Contains("If-Range"))
            throw new ArgumentException("The download controls Range, If-Range and Accept-Encoding.");

        request.Headers.AcceptEncoding.Add(new StringWithQualityHeaderValue("identity"));
        if (resume != null)
        {
            request.Headers.Range = new RangeHeaderValue(resume.Offset, null);
            request.Headers.IfRange = new RangeConditionHeaderValue(new EntityTagHeaderValue(resume.ETag));
        }

        var expectedRange = request.Headers.Range?.ToString();
        if (reqOption.OnPreSendRequestAsync != null)
            await reqOption.OnPreSendRequestAsync(new PreSendRequestEvent(reqOption, request)).ConfigureAwait(false);

        if (request.Method != HttpMethod.Get || request.RequestUri != uri ||
            request.Headers.Range?.ToString() != expectedRange || request.Headers.IfRange?.ToString() != resume?.ETag ||
            request.Headers.AcceptEncoding.ToString() != "identity")
            throw new InvalidOperationException("The pre-send hook changed the download target or byte range.");
    }

    // This overload retrieves one complete file or its remaining suffix in a single GET.
    private static long? ValidateHeaders(HttpRequestMessage request, HttpResponseMessage response,
        TusDownloadCheckpoint resume)
    {
        TusException Error(string message) => new TusException(message, request, response);
        var expected = resume == null ? HttpStatusCode.OK : HttpStatusCode.PartialContent;
        if (response.StatusCode != expected)
            throw Error($"Expected {(int)expected}, received {(int)response.StatusCode}. No data appended.");

        var headers = response.Content.Headers;
        if (headers.ContentEncoding.Any(c => !string.Equals(c, "identity", StringComparison.OrdinalIgnoreCase))
            || string.Equals(headers.ContentType?.MediaType, "multipart/byteranges", StringComparison.OrdinalIgnoreCase))
            throw Error("Expected one identity-encoded representation.");
        if (resume == null)
        {
            if (headers.Contains("Content-Range")) throw Error("Unexpected Content-Range for a full download.");
            return headers.ContentLength;
        }

        var range = headers.ContentRange;
        if (range == null || !string.Equals(range.Unit, "bytes", StringComparison.OrdinalIgnoreCase)
            || range.From != resume.Offset || !range.Length.HasValue || range.Length <= resume.Offset
            || range.To != range.Length - 1)
            throw Error("Expected the complete suffix starting at the saved offset.");
        if (response.Headers.ETag?.ToString() != resume.ETag ||
            (resume.TotalSize.HasValue && range.Length != resume.TotalSize))
            throw Error("The remote representation has changed or its ETag is missing.");
        if (headers.ContentLength.HasValue && headers.ContentLength != range.Length - resume.Offset)
            throw Error("Content-Length does not match Content-Range.");
        return range.Length;
    }

    private static async Task<long> CopyAsync(Stream input, Stream output, int bufferSize, long count,
        long? total, Uri uri, string etag, TusDownloadRequestOption options, CancellationToken ct)
    {
        var buffer = new byte[bufferSize];
        while (true)
        {
            ct.ThrowIfCancellationRequested();
            int read = await input.ReadAsync(buffer, 0, buffer.Length, ct).ConfigureAwait(false);
            if (read == 0) break;
            long next = checked(count + read);
            if (next > total) throw new InvalidDataException("Body exceeds the announced length.");
            await output.WriteAsync(buffer, 0, read, ct).ConfigureAwait(false);
            count = next;
            if (options.OnProgressAsync != null && count != total)
            {
                var progress = new DownloadProgressEvent(options, total) { DownloadedSize = count };
                if (etag != null && output.CanSeek)
                    progress.Checkpoint = new TusDownloadCheckpoint(uri, count, etag, total);
                await options.OnProgressAsync(progress).ConfigureAwait(false);
            }
        }
        ct.ThrowIfCancellationRequested();
        if (total.HasValue && count != total) throw new EndOfStreamException("Download ended early.");
        if (output.CanSeek && output.Length != count) throw new IOException("Unexpected output length.");

        // Report 100% only after verifying EOF and the file length. Cancellation from this
        // notification cannot turn an already verified download into a partial one.
        if (total > 0 && options.OnProgressAsync != null)
        {
            var progress = new DownloadProgressEvent(options, total) { DownloadedSize = count };
            await options.OnProgressAsync(progress).ConfigureAwait(false);
        }
        return count;
    }
}
