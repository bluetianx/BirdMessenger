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

public class UploadIntegrityTest
{
    private static async Task<Uri> CreateAsync(HttpClient client, long? length = null)
    {
        var created = await client.TusCreateAsync(new TusCreateRequestOption
        {
            Endpoint = HttpClientExtensionTest.TusEndpoint,
            IsUploadDeferLength = !length.HasValue,
            UploadLength = length ?? 0
        });
        return created.FileLocation;
    }

    [Theory]
    [InlineData(UploadType.Chunk, 0)]
    [InlineData(UploadType.Chunk, 4)]
    [InlineData(UploadType.Chunk, 5)]
    [InlineData(UploadType.Stream, 0)]
    [InlineData(UploadType.Stream, 5)]
    public async Task ForwardOnlySourceDeclaresLengthOnceAfterEofAndRoundTrips(UploadType mode, int size)
    {
        using var client = new HttpClient();
        var url = await CreateAsync(client);
        var bytes = new byte[] { 0, 255, 2, 16, 7 }[..size];
        using var source = new ForwardOnlyStream(bytes);
        var declarations = new List<(string Offset, string Length, long? BodySize)>();
        int completions = 0;
        var options = new TusPatchRequestOption
        {
            FileLocation = url, Stream = source, UploadType = mode,
            IsUploadDeferLength = true, UploadBufferSize = 2,
            OnPreSendRequestAsync = e =>
            {
                var request = e.HttpRequestMsg;
                if (request.Method == HttpMethod.Patch &&
                    request.Headers.TryGetValues(TusHeaders.UploadLength, out var lengths))
                {
                    declarations.Add((request.Headers.GetValues(TusHeaders.UploadOffset).Single(),
                        lengths.Single(), request.Content.Headers.ContentLength));
                }
                return Task.CompletedTask;
            },
            OnCompletedAsync = _ => { completions++; return Task.CompletedTask; }
        };

        var uploaded = await client.TusPatchAsync(options);
        Assert.Equal(1, completions);
        Assert.Equal(size, uploaded.UploadedSize);
        Assert.Equal((size.ToString(), size.ToString(), (long?)0), Assert.Single(declarations));

        using var output = new MemoryStream();
        using var downloaded = await new TusClient(client).TusDownloadAsync(new TusDownloadRequestOption
        {
            FileLocation = url, OutputStream = output, DownloadBufferSize = 2
        });
        Assert.Equal(bytes, output.ToArray());
        Assert.Equal(size, downloaded.TotalSize);
    }

    [Theory]
    [InlineData(false, UploadType.Chunk)]
    [InlineData(true, UploadType.Chunk)]
    [InlineData(false, UploadType.Stream)]
    [InlineData(true, UploadType.Stream)]
    public async Task ResumeUsesConfirmedOffsetWithoutRedeclaringLength(bool deferLength, UploadType resumeMode)
    {
        using var client = new HttpClient();
        var url = await CreateAsync(client);
        using var cancel = new CancellationTokenSource();
        var bytes = new byte[] { 1, 2, 3, 4, 5 };
        using var source = new MemoryStream(bytes);
        var offsets = new List<string>();
        int lengths = 0, completions = 0, failures = 0;
        var options = new TusPatchRequestOption
        {
            FileLocation = url, Stream = source, UploadType = UploadType.Chunk,
            IsUploadDeferLength = deferLength, UploadBufferSize = 2,
            OnProgressAsync = _ => { cancel.Cancel(); return Task.CompletedTask; },
            OnPreSendRequestAsync = e =>
            {
                var request = e.HttpRequestMsg;
                if (request.Method == HttpMethod.Patch)
                {
                    offsets.Add(request.Headers.GetValues(TusHeaders.UploadOffset).Single());
                    if (request.Headers.Contains(TusHeaders.UploadLength)) lengths++;
                }
                return Task.CompletedTask;
            },
            OnCompletedAsync = _ => { completions++; return Task.CompletedTask; },
            OnFailedAsync = _ => { failures++; return Task.CompletedTask; }
        };

        var partial = await client.TusPatchAsync(options, cancel.Token);
        Assert.Equal(2, partial.UploadedSize);
        Assert.Equal(0, completions);

        source.Position = 0;
        var progress = new List<long>();
        options.UploadType = resumeMode;
        options.OnProgressAsync = e => { progress.Add(e.UploadedSize); return Task.CompletedTask; };
        await client.TusPatchAsync(options);
        Assert.Equal(1, completions);
        Assert.Equal(new[] { 4L, 5L }, progress);

        // Checking a completed resource in chunk mode must not send more data.
        options.UploadType = UploadType.Chunk;
        await client.TusPatchAsync(options);
        Assert.Equal(resumeMode == UploadType.Chunk ? new[] { "0", "2", "4" } : new[] { "0", "2" }, offsets);
        Assert.Equal(1, lengths);
        Assert.Equal(0, failures);
        Assert.Equal(bytes, await client.GetByteArrayAsync(url));
    }

    private sealed class ForwardOnlyStream : MemoryStream
    {
        public ForwardOnlyStream(byte[] data) : base(data, writable: false) { }
        public override bool CanSeek => false;
        public override long Length => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    }

    [Theory]
    [InlineData(UploadType.Chunk, false)]
    [InlineData(UploadType.Chunk, true)]
    [InlineData(UploadType.Stream, false)]
    [InlineData(UploadType.Stream, true)]
    public async Task ShorterLocalFileCannotCompleteAnUploadWithAKnownLength(UploadType mode, bool deferLength)
    {
        using var client = new HttpClient();
        var url = await CreateAsync(client, 5);
        using var source = new MemoryStream();
        int completions = 0;
        Exception failure = null;
        var result = await client.TusPatchAsync(new TusPatchRequestOption
        {
            FileLocation = url, Stream = source, UploadType = mode,
            IsUploadDeferLength = deferLength,
            OnCompletedAsync = _ => { completions++; return Task.CompletedTask; },
            OnFailedAsync = e => { failure = e.Exception; return Task.CompletedTask; }
        });

        Assert.Equal(0, completions);
        Assert.IsType<TusException>(failure);
        Assert.Equal(HttpMethod.Head, result.OriginHttpRequestMessage.Method);
    }

    [Theory]
    [InlineData(UploadType.Chunk)]
    [InlineData(UploadType.Stream)]
    public async Task ForwardOnlySourceMustReachTheLengthAlreadyKnownToTheServer(UploadType mode)
    {
        using var client = new HttpClient();
        var url = await CreateAsync(client, 5);
        using var source = new ForwardOnlyStream(new byte[] { 1, 2, 3 });
        int completions = 0;
        Exception failure = null;
        var result = await client.TusPatchAsync(new TusPatchRequestOption
        {
            FileLocation = url, Stream = source, UploadType = mode,
            IsUploadDeferLength = true, UploadBufferSize = 2,
            OnCompletedAsync = _ => { completions++; return Task.CompletedTask; },
            OnFailedAsync = e => { failure = e.Exception; return Task.CompletedTask; }
        });
        Assert.Equal(0, completions);
        Assert.IsType<EndOfStreamException>(failure);
        Assert.Equal(3, result.UploadedSize);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TruncatedInputFailsBeforeSendingAnEmptyDataChunk(bool deferLength)
    {
        using var client = new HttpClient();
        var url = await CreateAsync(client);
        using var source = new MemoryStream(new byte[] { 1, 2, 3, 4, 5 });
        int patches = 0, completions = 0;
        Exception failure = null;
        var result = await client.TusPatchAsync(new TusPatchRequestOption
        {
            FileLocation = url, Stream = source, UploadType = UploadType.Chunk,
            UploadBufferSize = 2, IsUploadDeferLength = deferLength,
            OnPreSendRequestAsync = e =>
            {
                if (e.HttpRequestMsg.Method == HttpMethod.Patch && ++patches > 1)
                    throw new InvalidOperationException("Unexpected PATCH after the source was truncated.");
                return Task.CompletedTask;
            },
            OnProgressAsync = e => { source.SetLength(e.UploadedSize); return Task.CompletedTask; },
            OnCompletedAsync = _ => { completions++; return Task.CompletedTask; },
            OnFailedAsync = e => { failure = e.Exception; return Task.CompletedTask; }
        });

        Assert.Equal(1, patches);
        Assert.Equal(0, completions);
        Assert.IsType<EndOfStreamException>(failure);
        Assert.Equal(2, result.UploadedSize);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task StreamingUploadRejectsAnOffsetThatDoesNotMatchTheBytesSent(bool deferLength)
    {
        using var client = new HttpClient(new CorruptFirstPatchOffset("2"));
        var url = await CreateAsync(client);
        using var source = deferLength
            ? new ForwardOnlyStream(new byte[] { 1, 2, 3 })
            : new MemoryStream(new byte[] { 1, 2, 3 });
        int completions = 0;
        Exception failure = null;
        var result = await client.TusPatchAsync(new TusPatchRequestOption
        {
            FileLocation = url, Stream = source, UploadType = UploadType.Stream,
            IsUploadDeferLength = deferLength,
            OnCompletedAsync = _ => { completions++; return Task.CompletedTask; },
            OnFailedAsync = e => { failure = e.Exception; return Task.CompletedTask; }
        });
        Assert.Equal(0, completions);
        Assert.IsType<TusException>(failure);
        Assert.Equal(HttpStatusCode.NoContent, result.OriginResponseMessage.StatusCode);
    }

    [Theory]
    [InlineData(false, 0, null)]
    [InlineData(true, 0, "1")]
    [InlineData(false, 5, "5")]
    [InlineData(true, 5, "0")]
    public async Task InvalidPatchAcknowledgementStopsTransferAndFreshHeadAllowsRecovery(
        bool deferLength, int size, string invalidOffset)
    {
        using var handler = new CorruptFirstPatchOffset(invalidOffset);
        using var client = new HttpClient(handler);
        var url = await CreateAsync(client);
        var bytes = new byte[] { 1, 2, 3, 4, 5 }[..size];
        using var source = new MemoryStream(bytes);
        int completions = 0, failures = 0;
        Exception failure = null;
        var options = new TusPatchRequestOption
        {
            FileLocation = url, Stream = source, UploadType = UploadType.Chunk,
            UploadBufferSize = 2, IsUploadDeferLength = deferLength,
            OnCompletedAsync = _ => { completions++; return Task.CompletedTask; },
            OnFailedAsync = e => { failures++; failure = e.Exception; return Task.CompletedTask; }
        };

        var interrupted = await client.TusPatchAsync(options);
        Assert.Equal(0, completions);
        Assert.Equal(1, failures);
        Assert.IsType<TusException>(failure);
        Assert.Equal(1, handler.Patches);
        Assert.Equal(0, interrupted.UploadedSize);
        Assert.Equal(HttpStatusCode.NoContent, interrupted.OriginResponseMessage.StatusCode);

        // The real server already stored the bytes. Resuming must use HEAD, even after a lost acknowledgement.
        var resumed = await client.TusPatchAsync(options);
        Assert.Equal(1, completions);
        Assert.Equal(1, failures);
        Assert.Equal(size, resumed.UploadedSize);
        Assert.Equal(bytes, await client.GetByteArrayAsync(url));
    }

    private sealed class CorruptFirstPatchOffset : DelegatingHandler
    {
        private readonly string _offset;
        public int Patches { get; private set; }

        public CorruptFirstPatchOffset(string offset) : base(new HttpClientHandler()) => _offset = offset;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var response = await base.SendAsync(request, ct);
            if (request.Method == HttpMethod.Patch && ++Patches == 1)
            {
                response.Headers.Remove(TusHeaders.UploadOffset);
                if (_offset != null) response.Headers.Add(TusHeaders.UploadOffset, _offset);
            }
            return response;
        }
    }
}
