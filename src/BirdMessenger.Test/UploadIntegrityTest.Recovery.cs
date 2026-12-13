using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using BirdMessenger.Infrastructure;
using Xunit;

namespace BirdMessenger.Test;

public partial class UploadIntegrityTest
{
    // Keep observations separate for every call, including retries on the same URL.
    private sealed class Attempt
    {
        public readonly List<HttpRequestMessage> Patches = new();
        public readonly List<Exception> Failures = new();
        public int Completions;
        public TusPatchResponse Response;

        public void AssertCompleted(long length)
        {
            Assert.Empty(Failures);
            Assert.Equal(1, Completions);
            Assert.Equal(length, Response.UploadedSize);
        }

        public T AssertFailed<T>() where T : Exception
        {
            Assert.Equal(0, Completions);
            return Assert.IsAssignableFrom<T>(Assert.Single(Failures));
        }
    }

    private static async Task<Attempt> UploadAsync(HttpClient client, Uri url, Stream source,
        UploadType mode, bool deferLength, uint bufferSize = 4, CancellationToken ct = default)
    {
        var attempt = new Attempt();
        var methods = new List<HttpMethod>();
        attempt.Response = await client.TusPatchAsync(new TusPatchRequestOption
        {
            FileLocation = url, Stream = source, UploadType = mode,
            IsUploadDeferLength = deferLength, UploadBufferSize = bufferSize,
            OnPreSendRequestAsync = e =>
            {
                methods.Add(e.HttpRequestMsg.Method);
                if (e.HttpRequestMsg.Method == HttpMethod.Patch) attempt.Patches.Add(e.HttpRequestMsg);
                return Task.CompletedTask;
            },
            OnCompletedAsync = _ => { attempt.Completions++; return Task.CompletedTask; },
            OnFailedAsync = e => { attempt.Failures.Add(e.Exception); return Task.CompletedTask; }
        }, ct);
        Assert.Equal(HttpMethod.Head, methods.First());
        Assert.All(methods.Skip(1), method => Assert.Equal(HttpMethod.Patch, method));
        return attempt;
    }

    private static long Offset(HttpRequestMessage patch) =>
        long.Parse(patch.Headers.GetValues(TusHeaders.UploadOffset).Single());

    private static Task<TusHeadResponse> HeadAsync(HttpClient client, Uri url) =>
        client.TusHeadAsync(new TusHeadRequestOption { FileLocation = url });

    // Consume the client's full request, forward the chosen prefix and hide the acknowledgement.
    private sealed class LosePatchResponse : DelegatingHandler
    {
        private int _remaining;
        private int? _prefixSize;
        public byte[] SentBody { get; private set; }

        public LosePatchResponse(int failOnPatch = 0, int? prefixSize = null) : base(new HttpClientHandler())
            => Interrupt(failOnPatch, prefixSize);

        public void Interrupt(int failOnPatch, int? prefixSize)
        {
            _remaining = failOnPatch;
            _prefixSize = prefixSize;
            SentBody = null;
        }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            if (request.Method != HttpMethod.Patch || _remaining == 0 || --_remaining != 0)
                return await base.SendAsync(request, ct);

            if (_prefixSize.HasValue)
            {
                SentBody = await request.Content.ReadAsByteArrayAsync(ct);
                if (_prefixSize == 0) throw new IOException("Disconnected before the server received any data");
                request.Content = new ByteArrayContent(SentBody, 0, _prefixSize.Value);
                request.Content.Headers.Add(TusHeaders.ContentType, TusHeaders.UploadContentTypeValue);
            }

            using var response = await base.SendAsync(request, ct);
            response.EnsureSuccessStatusCode();
            throw new IOException("Lost PATCH response");
        }
    }

    // A1: a streamed request may have consumed the entire source without committing any bytes.
    [Theory]
    [InlineData(UploadType.Chunk, false)]
    [InlineData(UploadType.Stream, false)]
    [InlineData(UploadType.Chunk, true)]
    [InlineData(UploadType.Stream, true)]
    public async Task UncommittedStreamingBodyNeedsReopeningToRecoverAllBytes(UploadType retryMode, bool reopen)
    {
        using var handler = new LosePatchResponse(1, prefixSize: 0);
        using var client = new HttpClient(handler);
        var bytes = new byte[] { 1, 2, 3, 4, 5 };
        var url = await CreateAsync(client);
        using var source = new ForwardOnlyStream(bytes);
        var first = await UploadAsync(client, url, source, UploadType.Stream, true);
        first.AssertFailed<IOException>();
        Assert.Equal(bytes, handler.SentBody);
        Assert.Equal(bytes.Length, source.BytesRead);
        Assert.Equal(0, (await HeadAsync(client, url)).UploadOffset);
        using var fresh = reopen ? new ForwardOnlyStream(bytes) : null;
        await AssertForwardOnlyRetryAsync(client, url, fresh ?? source, retryMode,
            reopen ? bytes : Array.Empty<byte>());
    }

    // Characterize the risk of reusing a consumed stream alongside the supported fresh-source retry.
    // The server has no bytes and no declared length, so even an exhausted stream looks complete.
    private static async Task AssertForwardOnlyRetryAsync(HttpClient client, Uri url,
        ForwardOnlyStream source, UploadType retryMode, byte[] expected)
    {
        var retry = await UploadAsync(client, url, source, retryMode, true);
        retry.AssertCompleted(expected.Length);
        await AssertStoredBytesAsync(client, url, expected);
    }

    private static async Task AssertStoredBytesAsync(HttpClient client, Uri url, byte[] expected)
    {
        var head = await HeadAsync(client, url);
        Assert.Equal(expected.Length, head.UploadOffset);
        Assert.Equal(expected.Length, head.UploadLength);
        Assert.Equal(expected, await client.GetByteArrayAsync(url));
    }

    // A2: a single PATCH can advance the local reader further than the remote file.
    [Theory]
    [InlineData(UploadType.Chunk, false)]
    [InlineData(UploadType.Stream, false)]
    [InlineData(UploadType.Chunk, true)]
    [InlineData(UploadType.Stream, true)]
    public async Task PartialPatchResumesAtPersistedPrefix(UploadType mode, bool deferLength)
    {
        using var handler = new LosePatchResponse(1, prefixSize: 2);
        using var client = new HttpClient(handler);
        var bytes = new byte[] { 1, 2, 3, 4 };
        var url = await CreateAsync(client, deferLength ? null : bytes.Length);
        using var source = new MemoryStream(bytes);

        var first = await UploadAsync(client, url, source, mode, deferLength);
        first.AssertFailed<IOException>();
        Assert.Single(first.Patches);
        Assert.Equal(bytes, handler.SentBody);
        Assert.Equal(4, source.Position);
        Assert.Equal(2, (await HeadAsync(client, url)).UploadOffset);

        var retry = await UploadAsync(client, url, source, mode, deferLength);
        retry.AssertCompleted(bytes.Length);
        Assert.Equal(2, Offset(Assert.Single(retry.Patches)));
        Assert.Equal(bytes, await client.GetByteArrayAsync(url));
    }

    // A3: lose the last data response, or the response to the empty length declaration.
    [Theory]
    [InlineData(UploadType.Chunk, false, false)]
    [InlineData(UploadType.Stream, false, false)]
    [InlineData(UploadType.Chunk, true, false)]
    [InlineData(UploadType.Stream, true, false)]
    [InlineData(UploadType.Chunk, true, true)]
    [InlineData(UploadType.Stream, true, true)]
    public async Task LostFinalResponseRequiresOnlyMissingDeclaration(
        UploadType mode, bool deferLength, bool loseDeclaration)
    {
        var bytes = new byte[] { 1, 2, 3, 4, 5 };
        int dataPatches = mode == UploadType.Chunk ? 2 : 1;
        using var client = new HttpClient(new LosePatchResponse(dataPatches + (loseDeclaration ? 1 : 0)));
        var url = await CreateAsync(client, deferLength ? null : bytes.Length);
        using var source = deferLength ? new ForwardOnlyStream(bytes) : new MemoryStream(bytes);
        var first = await UploadAsync(client, url, source, mode, deferLength);
        first.AssertFailed<IOException>();
        Assert.Equal(dataPatches + (loseDeclaration ? 1 : 0), first.Patches.Count);
        if (loseDeclaration) AssertDeclaration(first.Patches.Last(), bytes.Length);

        var head = await HeadAsync(client, url);
        bool missingLength = deferLength && !loseDeclaration;
        Assert.Equal(bytes.Length, head.UploadOffset);
        Assert.Equal(missingLength ? -1 : bytes.Length, head.UploadLength);

        using var complete = new MemoryStream(bytes);
        var retry = await UploadAsync(client, url, missingLength ? complete : source, mode, deferLength);
        retry.AssertCompleted(bytes.Length);
        if (missingLength)
            AssertDeclaration(Assert.Single(retry.Patches), bytes.Length);
        else
            Assert.Empty(retry.Patches);
        Assert.Equal(bytes.Length, (await HeadAsync(client, url)).UploadLength);
        Assert.Equal(bytes, await client.GetByteArrayAsync(url));
    }

    private static void AssertDeclaration(HttpRequestMessage patch, long length)
    {
        Assert.Equal(length, Offset(patch));
        Assert.Equal(length.ToString(), patch.Headers.GetValues(TusHeaders.UploadLength).Single());
        Assert.Equal(0L, patch.Content.Headers.ContentLength);
    }

    // A4: a forward-only reader cannot rely on Seek to reject negative offsets.
    [Theory]
    [InlineData(UploadType.Chunk, null)]
    [InlineData(UploadType.Stream, null)]
    [InlineData(UploadType.Chunk, "abc")]
    [InlineData(UploadType.Stream, "abc")]
    [InlineData(UploadType.Chunk, "-1")]
    [InlineData(UploadType.Stream, "-1")]
    [InlineData(UploadType.Chunk, "9223372036854775808")]
    [InlineData(UploadType.Stream, "9223372036854775808")]
    [InlineData(UploadType.Chunk, "6")]
    [InlineData(UploadType.Stream, "6")]
    public async Task InvalidHeadOffsetStopsBeforePatch(UploadType mode, string offset)
    {
        using var handler = new CorruptFirstOffset(HttpMethod.Head, offset);
        using var client = new HttpClient(handler);
        var bytes = new byte[] { 1, 2, 3, 4, 5 };
        var url = await CreateAsync(client, bytes.Length);
        using var source = offset == "-1" ? new ForwardOnlyStream(bytes) : new MemoryStream(bytes);
        var first = await UploadAsync(client, url, source, mode, true);
        Assert.Empty(first.Patches);
        Assert.Equal(0, handler.Patches);
        var error = first.AssertFailed<Exception>();
        Assert.True(error is TusException or FormatException or OverflowException, error.ToString());
        Assert.Equal(0, (await HeadAsync(client, url)).UploadOffset);

        var retry = await UploadAsync(client, url, source, mode, true);
        retry.AssertCompleted(bytes.Length);
        Assert.Equal(bytes, await client.GetByteArrayAsync(url));
    }

    // A4: callers can also use TusHeadAsync directly to decide whether to resume.
    [Theory]
    [InlineData("-1", null)]
    [InlineData("-1", 5L)]
    [InlineData("6", 5L)]
    public async Task HeadCannotReturnImpossibleOffset(string offset, long? length)
    {
        using var client = new HttpClient(new CorruptFirstOffset(HttpMethod.Head, offset));
        var url = await CreateAsync(client, length);
        await Assert.ThrowsAsync<TusException>(() => HeadAsync(client, url));
        var valid = await HeadAsync(client, url);
        Assert.Equal(0, valid.UploadOffset);
        Assert.Equal(length ?? -1, valid.UploadLength);
    }

    // The first value alone would indicate completion. A conflicting second value makes the
    // response ambiguous, even if the real server happened to store all bytes on PATCH.
    [Theory]
    [InlineData(UploadType.Chunk, true)]
    [InlineData(UploadType.Stream, true)]
    [InlineData(UploadType.Chunk, false)]
    [InlineData(UploadType.Stream, false)]
    public async Task ConflictingOffsetsCannotConfirmCompletion(UploadType mode, bool corruptHead)
    {
        using var handler = new CorruptFirstOffset(corruptHead ? HttpMethod.Head : HttpMethod.Patch, "5", "0");
        using var client = new HttpClient(handler);
        var bytes = new byte[] { 1, 2, 3, 4, 5 };
        var url = await CreateAsync(client, bytes.Length);
        using var source = new MemoryStream(bytes);
        var first = await UploadAsync(client, url, source, mode, false, bufferSize: 5);
        Assert.Equal(corruptHead ? 0 : 1, handler.Patches);
        Assert.Equal(corruptHead ? 0 : bytes.Length, (await HeadAsync(client, url)).UploadOffset);
        first.AssertFailed<TusException>();

        var retry = await UploadAsync(client, url, source, mode, false, bufferSize: 5);
        retry.AssertCompleted(bytes.Length);
        Assert.Equal(1, handler.Patches);
        Assert.Equal(bytes, await client.GetByteArrayAsync(url));
    }

    private sealed class InterceptFirstPatch : DelegatingHandler
    {
        private Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> _intercept;

        public InterceptFirstPatch(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> intercept)
            : base(new HttpClientHandler { UseProxy = false }) => _intercept = intercept;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            if (request.Method == HttpMethod.Patch && _intercept != null)
            {
                var intercept = _intercept;
                _intercept = null;
                var response = await intercept(request, ct);
                if (response != null) return response;
            }

            return await base.SendAsync(request, ct);
        }
    }

    private static async Task WritePrefixAsync(HttpClient client, Uri url, byte[] bytes, int count,
        CancellationToken ct)
    {
        using var write = new HttpRequestMessage(HttpMethod.Patch, url);
        write.Headers.Add(TusHeaders.TusResumable, "1.0.0");
        write.Headers.Add(TusHeaders.UploadOffset, "0");
        write.Content = new ByteArrayContent(bytes, 0, count);
        write.Content.Headers.Add(TusHeaders.ContentType, TusHeaders.UploadContentTypeValue);
        using var response = await client.SendAsync(write, ct);
        response.EnsureSuccessStatusCode();
    }

    // B1: another writer wins between the original HEAD and PATCH.
    [Theory]
    [InlineData(UploadType.Chunk)]
    [InlineData(UploadType.Stream)]
    public async Task ConflictStopsUntilFreshHead(UploadType mode)
    {
        var bytes = new byte[] { 1, 2, 3, 4, 5 };
        using var other = new HttpClient();
        var url = await CreateAsync(other, bytes.Length);
        using var client = new HttpClient(new InterceptFirstPatch(async (_, ct) =>
        {
            await WritePrefixAsync(other, url, bytes, 2, ct);
            return null; // Let the stale PATCH reach the server.
        }));

        using var source = new MemoryStream(bytes);
        var stale = await UploadAsync(client, url, source, mode, false);
        var error = stale.AssertFailed<TusException>();
        Assert.Equal(HttpStatusCode.Conflict, error.OriginHttpResponse.StatusCode);
        Assert.Equal(0, Offset(Assert.Single(stale.Patches)));
        Assert.Equal(2, (await HeadAsync(other, url)).UploadOffset);

        var retry = await UploadAsync(client, url, source, mode, false);
        retry.AssertCompleted(bytes.Length);
        Assert.Equal(2, Offset(Assert.Single(retry.Patches)));
        Assert.Equal(bytes, await client.GetByteArrayAsync(url));
    }

    // B2: a failed request must stop this call. Recovery belongs to the caller.
    [Theory]
    [InlineData(UploadType.Chunk, HttpStatusCode.InternalServerError)]
    [InlineData(UploadType.Stream, HttpStatusCode.InternalServerError)]
    [InlineData(UploadType.Chunk, HttpStatusCode.BadGateway)]
    [InlineData(UploadType.Stream, HttpStatusCode.BadGateway)]
    [InlineData(UploadType.Chunk, HttpStatusCode.ServiceUnavailable)]
    [InlineData(UploadType.Stream, HttpStatusCode.ServiceUnavailable)]
    [InlineData(UploadType.Chunk, HttpStatusCode.GatewayTimeout)]
    [InlineData(UploadType.Stream, HttpStatusCode.GatewayTimeout)]
    public async Task ServerErrorAllowsExplicitRetry(UploadType mode, HttpStatusCode status)
    {
        using var client = new HttpClient(new InterceptFirstPatch(
            (_, _) => Task.FromResult(new HttpResponseMessage(status))));
        var bytes = new byte[] { 1, 2, 3, 4, 5 };
        var url = await CreateAsync(client, bytes.Length);
        using var source = new MemoryStream(bytes);
        var first = await UploadAsync(client, url, source, mode, false);
        var error = first.AssertFailed<TusException>();
        Assert.Equal(status, error.OriginHttpResponse.StatusCode);
        Assert.Single(first.Patches);
        Assert.Equal(0, (await HeadAsync(client, url)).UploadOffset);

        var retry = await UploadAsync(client, url, source, mode, false);
        retry.AssertCompleted(bytes.Length);
        Assert.Equal(0, Offset(retry.Patches.First()));
        Assert.Equal(bytes, await client.GetByteArrayAsync(url));
    }

    [Theory]
    [InlineData(UploadType.Chunk, false)]
    [InlineData(UploadType.Stream, false)]
    [InlineData(UploadType.Chunk, true)]
    [InlineData(UploadType.Stream, true)]
    public async Task InFlightCancellationOrTimeoutAllowsExplicitRetry(UploadType mode, bool userCancel)
    {
        using var cancel = new CancellationTokenSource();
        using var client = new HttpClient(new InterceptFirstPatch((_, ct) =>
        {
            if (userCancel)
            {
                cancel.Cancel();
                ct.ThrowIfCancellationRequested();
            }
            throw new TaskCanceledException("PATCH timed out", new TimeoutException());
        }));
        var bytes = new byte[] { 1, 2, 3, 4, 5 };
        var url = await CreateAsync(client);
        using var source = new MemoryStream(bytes);
        var first = await UploadAsync(client, url, source, mode, true, ct: cancel.Token);
        var error = first.AssertFailed<OperationCanceledException>();
        Assert.Equal(userCancel, cancel.IsCancellationRequested);
        if (!userCancel) Assert.IsType<TimeoutException>(error.InnerException);
        Assert.Single(first.Patches);
        Assert.Equal(0, (await HeadAsync(client, url)).UploadOffset);

        var retry = await UploadAsync(client, url, source, mode, true);
        retry.AssertCompleted(bytes.Length);
        Assert.Equal(0, Offset(retry.Patches.First()));
        Assert.Equal(bytes, await client.GetByteArrayAsync(url));
    }

    // B3: first lose part of a chunk, then part of a streamed request, then switch back.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RepeatedInterruptionsUseEachNewOffset(bool deferLength)
    {
        using var handler = new LosePatchResponse(2, prefixSize: 2);
        using var client = new HttpClient(handler);
        var bytes = Enumerable.Range(1, 13).Select(i => (byte)i).ToArray();
        var url = await CreateAsync(client, deferLength ? null : bytes.Length);
        using var source = deferLength ? new ForwardOnlyStream(bytes) : new MemoryStream(bytes);
        var first = await UploadAsync(client, url, source, UploadType.Chunk, deferLength);
        first.AssertFailed<IOException>();
        Assert.Equal(new long[] { 0, 4 }, first.Patches.Select(Offset));
        var head = await HeadAsync(client, url);
        Assert.Equal(6, head.UploadOffset);
        Assert.Equal(deferLength ? -1 : bytes.Length, head.UploadLength);

        handler.Interrupt(1, prefixSize: 2);
        using var reopened = new MemoryStream(bytes);
        var second = await UploadAsync(client, url, reopened, UploadType.Stream, deferLength);
        second.AssertFailed<IOException>();
        Assert.Equal(6, Offset(Assert.Single(second.Patches)));
        Assert.Equal(bytes[6..], handler.SentBody);
        Assert.Equal(bytes.Length, reopened.Position);
        Assert.Equal(8, (await HeadAsync(client, url)).UploadOffset);

        var final = await UploadAsync(client, url, reopened, UploadType.Chunk, deferLength);
        final.AssertCompleted(bytes.Length);
        Assert.Equal(new long[] { 8, 12 }, final.Patches.Select(Offset));
        Assert.Equal(bytes, await client.GetByteArrayAsync(url));
    }

    // B4 characterizes the current limitation. Callers must preserve file identity across retries.
    [Theory]
    [InlineData(UploadType.Chunk)]
    [InlineData(UploadType.Stream)]
    public async Task SameLengthReplacementIsCurrentlyUndetectable(UploadType mode)
    {
        using var client = new HttpClient(new LosePatchResponse(1));
        var original = new byte[] { 1, 2, 3, 4, 5 };
        var replacement = new byte[] { 6, 7, 8, 9, 10 };
        var url = await CreateAsync(client, original.Length);
        using var source = new MemoryStream(original);
        var first = await UploadAsync(client, url, source, UploadType.Chunk, false, bufferSize: 2);
        first.AssertFailed<IOException>();
        Assert.Equal(2, (await HeadAsync(client, url)).UploadOffset);

        using var changed = new MemoryStream(replacement);
        var retry = await UploadAsync(client, url, changed, mode, false);
        retry.AssertCompleted(replacement.Length);
        Assert.Equal(2, Offset(Assert.Single(retry.Patches)));
        Assert.Equal(new byte[] { 1, 2, 8, 9, 10 }, await client.GetByteArrayAsync(url));
    }
}
