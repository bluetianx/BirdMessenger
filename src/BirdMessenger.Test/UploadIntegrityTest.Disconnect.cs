using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace BirdMessenger.Test;

public partial class UploadIntegrityTest
{
    [Theory]
    [InlineData(UploadType.Chunk, 0, false)]
    [InlineData(UploadType.Stream, 0, false)]
    [InlineData(UploadType.Chunk, 2, false)]
    [InlineData(UploadType.Stream, 2, false)]
    [InlineData(UploadType.Chunk, 4, false)]
    [InlineData(UploadType.Stream, 4, false)]
    [InlineData(UploadType.Chunk, 2, true)]
    [InlineData(UploadType.Stream, 2, true)]
    public async Task InterruptedSocketResumesFromStoredBytes(UploadType mode, int stored, bool cancel)
    {
        using var server = new HttpClient();
        var bytes = new byte[] { 0, 255, 13, 10 };
        var url = await CreateAsync(server, bytes.Length);
        using var source = new MemoryStream(bytes);
        var first = await InterruptSocketAsync(server, url, source, mode, bytes, stored, cancel);
        if (cancel) first.AssertFailed<OperationCanceledException>();
        else first.AssertFailed<HttpRequestException>();
        Assert.Equal(0, Offset(Assert.Single(first.Patches)));
        Assert.Equal(bytes.Length, source.Position);
        Assert.Equal(stored, (await HeadAsync(server, url)).UploadOffset);

        var retry = await UploadAsync(server, url, source, mode, false);
        retry.AssertCompleted(bytes.Length);
        if (stored == bytes.Length)
            Assert.Empty(retry.Patches);
        else
            Assert.Equal(stored, Offset(Assert.Single(retry.Patches)));
        Assert.Equal(bytes, await server.GetByteArrayAsync(url));
    }

    [Theory]
    [InlineData(UploadType.Chunk, false)]
    [InlineData(UploadType.Stream, false)]
    [InlineData(UploadType.Chunk, true)]
    [InlineData(UploadType.Stream, true)]
    public async Task DisconnectedFirstChunkCannotLosePrefixOnNewClient(UploadType retryMode, bool reopen)
    {
        using var server = new HttpClient();
        var bytes = new byte[] { 1, 2, 3, 4, 5 };
        var url = await CreateAsync(server);
        using var source = new ForwardOnlyStream(bytes);
        var first = await InterruptSocketAsync(server, url, source, UploadType.Chunk, bytes[..4], 0, false);
        first.AssertFailed<HttpRequestException>();
        Assert.Single(first.Patches);
        Assert.Equal(4, source.BytesRead);
        Assert.Equal(0, (await HeadAsync(server, url)).UploadOffset);
        if (!reopen)
            await AssertConsumedSourceRejectedAsync(server, url, source, retryMode, bytes);
        else
            await AssertFreshSourceRecoversAsync(server, url, retryMode, bytes);
    }

    // Route only the first PATCH to a loopback peer. It forwards an exact prefix to tusdotnet
    // and closes the socket without returning a status line. HEAD, retries and GET stay real.
    private static async Task<Attempt> InterruptSocketAsync(HttpClient server, Uri url, Stream source,
        UploadType mode, byte[] expectedBody, int stored, bool cancel)
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var ct = deadline.Token;
        using var caller = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        try
        {
            var endpoint = new Uri($"http://{listener.LocalEndpoint}/first-patch");
            using var client = new HttpClient(new InterceptFirstPatch((request, _) =>
            {
                request.RequestUri = endpoint;
                return Task.FromResult<HttpResponseMessage>(null);
            }));

            var pending = UploadAsync(client, url, source, mode, !source.CanSeek, ct: caller.Token);
            using (var peer = await listener.AcceptTcpClientAsync(ct))
            {
                var body = await ReceivePatchAsync(peer.GetStream(), expectedBody.Length, ct);
                Assert.Equal(expectedBody, body);
                if (stored > 0) await WritePrefixAsync(server, url, body, stored, ct);
                if (cancel)
                {
                    // Keep the peer open so the failure must come from the caller's token.
                    caller.Cancel();
                    return await pending.WaitAsync(ct);
                }
            }
            return await pending.WaitAsync(ct);
        }
        finally
        {
            listener.Stop();
        }
    }

    // Only the small fixed-length HTTP/1.1 request above is supported. Reads may split either
    // the header terminator or the body across packets.
    private static async Task<byte[]> ReceivePatchAsync(NetworkStream stream, int size, CancellationToken ct)
    {
        var buffer = new byte[8192];
        int count = 0;
        while (count < buffer.Length)
        {
            int read = await stream.ReadAsync(buffer.AsMemory(count), ct);
            if (read == 0) throw new EndOfStreamException("Connection closed during PATCH");
            count += read;
            string wire = Encoding.ASCII.GetString(buffer, 0, count);
            int end = wire.IndexOf("\r\n\r\n", StringComparison.Ordinal);
            if (end < 0) continue;
            Assert.StartsWith("PATCH /first-patch HTTP/1.1\r\n", wire);
            Assert.Contains($"\r\nContent-Length: {size}\r\n", wire, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("\r\nUpload-Offset: 0\r\n", wire, StringComparison.OrdinalIgnoreCase);
            if (count >= end + 4 + size) return buffer[(end + 4)..count];
        }

        throw new InvalidDataException("PATCH exceeds the bounded loopback request buffer.");
    }
}
