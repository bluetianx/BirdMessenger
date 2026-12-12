using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using BirdMessenger.Events;
using BirdMessenger.Infrastructure;
using Xunit;

namespace BirdMessenger.Test;

public class TusDownloadTest
{
    private static readonly Uri Url = new Uri("https://example.invalid/files/one");
    private const string Tag = "\"v1\"";
    private static byte[] Bytes(string text) => Encoding.ASCII.GetBytes(text);

    private static HttpResponseMessage Reply(int code, string data, string range = null, string tag = Tag)
    {
        var msg = new HttpResponseMessage((HttpStatusCode)code) { Content = new ByteArrayContent(Bytes(data)) };
        if (range != null) msg.Content.Headers.TryAddWithoutValidation("Content-Range", range);
        if (tag != null) msg.Headers.ETag = System.Net.Http.Headers.EntityTagHeaderValue.Parse(tag);
        return msg;
    }

    private static TusDownloadRequestOption Options(Stream output) => new()
    {
        FileLocation = Url, OutputStream = output, DownloadBufferSize = 3
    };

    [Fact]
    public async Task CancelThenReopenAtPositionZeroAndResumeWithSavedValidator()
    {
        using var cts = new CancellationTokenSource();
        using var file = new MemoryStream();
        var first = Options(file);
        TusDownloadCheckpoint saved = null;
        int terminal = 0;
        first.OnProgressAsync = e => { saved = e.Checkpoint; cts.Cancel(); return Task.CompletedTask; };
        first.OnCompletedAsync = e => { terminal++; return Task.CompletedTask; };
        first.OnFailedAsync = e => { terminal++; return Task.CompletedTask; };
        using var client = new HttpClient(new Stub(r =>
        {
            Assert.Null(r.Headers.Range);
            return Reply(200, "abcdef");
        }));
        var task = client.TusDownloadAsync(first, cts.Token);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => task);
        Assert.True(task.IsCanceled);
        Assert.Equal(0, terminal);
        Assert.Equal(Bytes("abc"), file.ToArray());
        Assert.Equal(3, saved.Offset);
        Assert.Equal(Tag, saved.ETag);

        file.Position = 0;
        var next = Options(file);
        next.ResumeFrom = saved;
        next.OnCompletedAsync = e => { terminal++; return Task.CompletedTask; };
        using var second = new HttpClient(new Stub(r =>
        {
            Assert.Equal("bytes=3-", r.Headers.Range.ToString());
            Assert.Equal(Tag, r.Headers.IfRange.ToString());
            Assert.Equal("identity", r.Headers.AcceptEncoding.ToString());
            return Reply(206, "def", "bytes 3-5/6");
        }));
        using (var response = await second.TusDownloadAsync(next))
        {
            Assert.Equal(6, response.DownloadedSize);
            Assert.Equal(6, response.TotalSize);
        }
        Assert.True(file.CanWrite);
        Assert.Equal(1, terminal);
        Assert.Equal(Bytes("abcdef"), file.ToArray());
    }

    [Theory]
    [InlineData(200, "abcdef", null, Tag)]
    [InlineData(206, "def", null, Tag)]
    [InlineData(206, "def", "bytes 3-5/6", null)]
    [InlineData(206, "def", "bytes 3-5/6", "\"v2\"")]
    [InlineData(206, "def", "bytes 3-5/6", "W/\"v1\"")]
    [InlineData(206, "cdef", "bytes 2-5/6", Tag)]
    [InlineData(206, "de", "bytes 3-4/6", Tag)]
    [InlineData(206, "def", "bytes 3-5/*", Tag)]
    [InlineData(206, "de", "bytes 3-5/6", Tag)]
    [InlineData(206, "defg", "bytes 3-6/7", Tag)]
    [InlineData(416, "", "bytes */3", Tag)]
    public async Task RejectBeforeWriting(int code, string data, string range, string etag)
    {
        using var client = new HttpClient(new Stub(r => Reply(code, data, range, etag)));
        using var file = new MemoryStream();
        file.Write(Bytes("abc"));
        file.Position = 0;
        var options = Options(file);
        options.ResumeFrom = new TusDownloadCheckpoint(Url, 3, Tag, 6);
        int failed = 0, done = 0;
        options.OnFailedAsync = e => { failed++; return Task.CompletedTask; };
        options.OnCompletedAsync = e => { done++; return Task.CompletedTask; };
        var error = await Assert.ThrowsAsync<TusException>(() => client.TusDownloadAsync(options));
        Assert.Equal(code, (int)error.OriginHttpResponse.StatusCode);
        Assert.Equal(1, failed);
        Assert.Equal(0, done);
        Assert.Equal(0, file.Position);
        Assert.Equal(Bytes("abc"), file.ToArray());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("W/\"weak\"")]
    [InlineData(Tag)]
    public async Task FullDownloadReportsIndependentProgressSnapshots(string tag)
    {
        using var file = new MemoryStream();
        var options = Options(file);
        var history = new List<DownloadProgressEvent>();
        options.OnProgressAsync = e => { history.Add(e); return Task.CompletedTask; };
        using var client = new HttpClient(new Stub(r => Reply(200, "abcdef", null, tag)));
        using var result = await client.TusDownloadAsync(options);
        Assert.Equal(Bytes("abcdef"), file.ToArray());
        Assert.Equal(3, history[0].DownloadedSize);
        Assert.Equal(6, history[1].DownloadedSize);
        Assert.Equal(tag == Tag, history[0].Checkpoint != null);
        Assert.Null(history[1].Checkpoint);
    }

    [Fact]
    public async Task NoCallbackStillThrowsFor404AndTransportFailure()
    {
        using var file = new MemoryStream();
        using var http = new HttpClient(new Stub(r => Reply(404, "")));
        using var offline = new HttpClient(new Stub(r => throw new HttpRequestException("offline")));
        var ex = await Assert.ThrowsAsync<TusException>(() => http.TusDownloadAsync(Options(file)));
        Assert.Equal(HttpStatusCode.NotFound, ex.OriginHttpResponse.StatusCode);
        await Assert.ThrowsAsync<HttpRequestException>(() => offline.TusDownloadAsync(Options(file)));
        Assert.Equal(0, file.Length);
    }

    [Fact]
    public async Task CompletedHandlerCannotTriggerFailureHandler()
    {
        using var file = new MemoryStream();
        var options = Options(file);
        int failures = 0;
        options.OnCompletedAsync = e => throw new InvalidOperationException();
        options.OnFailedAsync = e => { failures++; return Task.CompletedTask; };
        using var http = new HttpClient(new Stub(r => Reply(200, "")));
        await Assert.ThrowsAsync<InvalidOperationException>(() => http.TusDownloadAsync(options));
        Assert.Equal(0, failures);
    }

    [Fact]
    public async Task PreventOldTailWrongResourceAndWrongSizeBeforeNetwork()
    {
        using var file = new MemoryStream();
        file.Write(Bytes("old data"));
        file.Position = 0;
        var options = Options(file);
        using var http = new HttpClient(new Stub(r => throw new InvalidOperationException("never send")));
        await Assert.ThrowsAsync<ArgumentException>(() => http.TusDownloadAsync(options));
        options.ResumeFrom = new TusDownloadCheckpoint(new Uri(Url, "/another"), file.Length, Tag);
        await Assert.ThrowsAsync<ArgumentException>(() => http.TusDownloadAsync(options));
        options.ResumeFrom = new TusDownloadCheckpoint(Url, 2, Tag);
        await Assert.ThrowsAsync<ArgumentException>(() => http.TusDownloadAsync(options));
        Assert.Equal(Bytes("old data"), file.ToArray());
    }

    [Fact]
    public async Task RejectShortBodyEvenWithCorrectHeaders()
    {
        using var file = new MemoryStream();
        file.Write(Bytes("abc"));
        var options = Options(file);
        options.ResumeFrom = new TusDownloadCheckpoint(Url, 3, Tag);
        int done = 0;
        options.OnCompletedAsync = e => { done++; return Task.CompletedTask; };
        using var http = new HttpClient(new Stub(r =>
        {
            var msg = Reply(206, "de", "bytes 3-5/6");
            msg.Content.Headers.ContentLength = 3;
            return msg;
        }));
        await Assert.ThrowsAsync<EndOfStreamException>(() => http.TusDownloadAsync(options));
        Assert.Equal(0, done);
    }

    [Fact]
    public async Task APreexistingPrefixDoesNotImplicitlyRequestResume()
    {
        using var file = new MemoryStream();
        file.Write(Bytes("abc"));
        using var http = new HttpClient(new Stub(r => Reply(200, "abcdef")));
        await Assert.ThrowsAsync<ArgumentException>(() => http.TusDownloadAsync(Options(file)));
        Assert.Equal(Bytes("abc"), file.ToArray());
    }

    [Theory]
    [InlineData(206, "bytes 0-2/6", null)]
    [InlineData(200, "bytes 0-2/6", null)]
    [InlineData(200, null, "gzip")]
    public async Task FreshDownloadRequiresAnUnencodedCompleteResponse(int status, string range, string encoding)
    {
        using var file = new MemoryStream();
        using var client = new HttpClient(new Stub(r =>
        {
            var message = Reply(status, "abc", range);
            if (encoding != null) message.Content.Headers.ContentEncoding.Add(encoding);
            return message;
        }));
        await Assert.ThrowsAsync<TusException>(() => client.TusDownloadAsync(Options(file)));
        Assert.Equal(0, file.Length);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CancellingInFinalProgressKeepsTheVerifiedDownload(bool resume)
    {
        using var cancel = new CancellationTokenSource();
        using var file = new MemoryStream();
        var options = Options(file);
        options.DownloadBufferSize = 2;
        if (resume)
        {
            file.Write(Bytes("ab"));
            options.ResumeFrom = new TusDownloadCheckpoint(Url, 2, Tag, 5);
        }
        var progress = new List<long>();
        int completed = 0, failed = 0;
        options.OnProgressAsync = e =>
        {
            progress.Add(e.DownloadedSize);
            if (e.DownloadedSize == e.TotalSize) cancel.Cancel();
            return Task.CompletedTask;
        };
        options.OnCompletedAsync = _ => { completed++; return Task.CompletedTask; };
        options.OnFailedAsync = _ => { failed++; return Task.CompletedTask; };
        using var client = new HttpClient(new Stub(_ => resume
            ? Reply(206, "cde", "bytes 2-4/5")
            : Reply(200, "abcde")));

        using var result = await client.TusDownloadAsync(options, cancel.Token);
        Assert.True(cancel.IsCancellationRequested);
        Assert.Equal(resume ? new long[] { 4, 5 } : new long[] { 2, 4, 5 }, progress);
        Assert.Equal(5, result.DownloadedSize);
        Assert.Equal(1, completed);
        Assert.Equal(0, failed);
        Assert.Equal(Bytes("abcde"), file.ToArray());
    }

    [Fact]
    public async Task UnknownLengthDownloadRemainsCancellableUntilEof()
    {
        using var cancel = new CancellationTokenSource();
        using var file = new MemoryStream();
        var options = Options(file);
        TusDownloadCheckpoint saved = null;
        int terminal = 0;
        options.OnProgressAsync = e =>
        {
            Assert.Null(e.TotalSize);
            saved = e.Checkpoint;
            if (e.DownloadedSize == 5) cancel.Cancel();
            return Task.CompletedTask;
        };
        options.OnCompletedAsync = _ => { terminal++; return Task.CompletedTask; };
        options.OnFailedAsync = _ => { terminal++; return Task.CompletedTask; };
        using var client = new HttpClient(new Stub(_ =>
        {
            var response = Reply(200, "abcde");
            response.Content.Headers.ContentLength = null;
            return response;
        }));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => client.TusDownloadAsync(options, cancel.Token));
        Assert.Equal(0, terminal);
        Assert.Equal(5, saved.Offset);
        Assert.Null(saved.TotalSize);
        Assert.Equal(Bytes("abcde"), file.ToArray());
    }

    [Fact]
    public async Task RefuseExcessBytesBeforeWritingPastTheAnnouncedLength()
    {
        using var file = new MemoryStream();
        using var client = new HttpClient(new Stub(r =>
        {
            var message = Reply(200, "abcdef");
            message.Content.Headers.ContentLength = 3;
            return message;
        }));
        var options = Options(file);
        int progress = 0;
        options.OnProgressAsync = _ => { progress++; return Task.CompletedTask; };
        await Assert.ThrowsAsync<InvalidDataException>(() => client.TusDownloadAsync(options));
        Assert.Equal(0, progress);
        Assert.Equal(Bytes("abc"), file.ToArray());
    }

    [Fact]
    public async Task PreCancelledDownloadDoesNotReportSuccessOrFailure()
    {
        using var file = new MemoryStream();
        var options = Options(file);
        int notifications = 0;
        options.OnCompletedAsync = e => { notifications++; return Task.CompletedTask; };
        options.OnFailedAsync = e => { notifications++; return Task.CompletedTask; };
        using var http = new HttpClient(new Stub(r => Reply(200, "data")));
        var task = http.TusDownloadAsync(options, new CancellationToken(true));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => task);
        Assert.True(task.IsCanceled);
        Assert.Equal(0, notifications);
        Assert.Equal(0, file.Length);
    }

    [Theory]
    [InlineData(0, 6)]
    [InlineData(-1, 6)]
    [InlineData(6, 6)]
    [InlineData(7, 6)]
    public void CheckpointRequiresAPartialFile(long offset, long total)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new TusDownloadCheckpoint(Url, offset, Tag, total));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("*")]
    [InlineData("unquoted")]
    [InlineData("W/\"v1\"")]
    public void CheckpointRequiresAStrongValidator(string tag)
    {
        Assert.Throws<ArgumentException>(() => new TusDownloadCheckpoint(Url, 3, tag));
    }

    [Theory]
    [InlineData("Range")]
    [InlineData("If-Range")]
    [InlineData("Accept-Encoding")]
    public async Task PreSendHookCannotRemoveResumeGuards(string header)
    {
        using var file = new MemoryStream();
        file.Write(Bytes("abc"));
        var options = Options(file);
        options.ResumeFrom = new TusDownloadCheckpoint(Url, 3, Tag, 6);
        options.OnPreSendRequestAsync = e =>
        {
            e.HttpRequestMsg.Headers.Remove(header);
            return Task.CompletedTask;
        };
        int requests = 0;
        using var client = new HttpClient(new Stub(_ => { requests++; return Reply(206, "def", "bytes 3-5/6"); }));
        await Assert.ThrowsAsync<InvalidOperationException>(() => client.TusDownloadAsync(options));
        Assert.Equal(0, requests);
        Assert.Equal(Bytes("abc"), file.ToArray());
    }

    [Fact]
    public async Task RedirectedSuffixWithMatchingEtagDoesNotModifyThePrefix()
    {
        using var file = new MemoryStream();
        file.Write(Bytes("abc"));
        file.Position = 0;
        var options = Options(file);
        options.ResumeFrom = new TusDownloadCheckpoint(Url, 3, Tag, 6);
        using var redirected = new HttpRequestMessage(HttpMethod.Get, new Uri(Url, "two"));
        using var client = new HttpClient(new Stub(_ =>
        {
            var response = Reply(206, "def", "bytes 3-5/6");
            response.RequestMessage = redirected;
            return response;
        }));

        await Assert.ThrowsAsync<TusException>(() => client.TusDownloadAsync(options));
        Assert.Equal(0, file.Position);
        Assert.Equal(Bytes("abc"), file.ToArray());
    }

    [Fact]
    public async Task FailedWriteKeepsOnlyTheLastSuccessfulCheckpoint()
    {
        using var file = new FailSecondWriteStream();
        var options = Options(file);
        var offsets = new List<long>();
        int completed = 0;
        var failures = new List<Exception>();
        options.OnProgressAsync = e => { offsets.Add(e.Checkpoint?.Offset ?? -1); return Task.CompletedTask; };
        options.OnCompletedAsync = _ => { completed++; return Task.CompletedTask; };
        options.OnFailedAsync = e => { failures.Add(e.Exception); return Task.CompletedTask; };
        using var client = new HttpClient(new Stub(_ => Reply(200, "abcdef")));

        var error = await Assert.ThrowsAsync<IOException>(() => client.TusDownloadAsync(options));
        Assert.Same(error, Assert.Single(failures));
        Assert.Equal(0, completed);
        Assert.Equal(new[] { 3L }, offsets);
        Assert.Equal(Bytes("abc"), file.ToArray());
        Assert.True(file.CanWrite);
    }

    private sealed class FailSecondWriteStream : MemoryStream
    {
        public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken ct)
        {
            if (Length > 0) throw new IOException("Simulated full disk");
            return base.WriteAsync(buffer, offset, count, ct);
        }
    }

    private sealed class Stub : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, HttpResponseMessage> _reply;
        public Stub(Func<HttpRequestMessage, HttpResponseMessage> reply) => _reply = reply;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            return Task.FromResult(_reply(request));
        }
    }
}
