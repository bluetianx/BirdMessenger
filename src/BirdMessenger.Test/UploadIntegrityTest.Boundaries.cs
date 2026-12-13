using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace BirdMessenger.Test;

public partial class UploadIntegrityTest
{
    // C1: keep only the final bytes in memory. A wrapped offset must not start a multi-GiB read.
    private sealed class VirtualFile : Stream
    {
        private readonly long _start;
        private readonly byte[] _tail;

        public VirtualFile(long start, byte[] tail)
        {
            _start = start;
            _tail = tail;
        }

        public override bool CanRead => true;
        public override bool CanSeek => true;
        public override bool CanWrite => false;
        public override long Length => _start + _tail.Length;
        public override long Position { get; set; }

        public override long Seek(long offset, SeekOrigin origin)
        {
            if (origin != SeekOrigin.Begin) throw new NotSupportedException();
            return Position = offset;
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            if (Position < _start || Position > Length)
                throw new IOException($"Unexpected read at {Position}, expected {_start} to {Length}.");
            int size = (int)Math.Min(count, Length - Position);
            Array.Copy(_tail, (int)(Position - _start), buffer, offset, size);
            Position += size;
            return size;
        }

        public override void Flush() { }
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    private sealed class VirtualUpload : HttpMessageHandler
    {
        private readonly long _start;
        private readonly long _length;
        public readonly List<byte> Tail = new();

        public VirtualUpload(long start, long length)
        {
            _start = start;
            _length = length;
        }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            if (request.Method == HttpMethod.Patch)
            {
                if (Offset(request) != _start + Tail.Count)
                    return new HttpResponseMessage(HttpStatusCode.Conflict);
                Tail.AddRange(await request.Content.ReadAsByteArrayAsync(ct));
            }
            else if (request.Method != HttpMethod.Head)
                throw new InvalidOperationException($"Unexpected {request.Method}");

            var response = new HttpResponseMessage(HttpStatusCode.NoContent) { RequestMessage = request };
            response.Headers.Add(TusHeaders.TusResumable, "1.0.0");
            response.Headers.Add(TusHeaders.UploadOffset, (_start + Tail.Count).ToString());
            if (request.Method == HttpMethod.Head)
                response.Headers.Add(TusHeaders.UploadLength, _length.ToString());
            return response;
        }
    }

    [Theory]
    [InlineData(UploadType.Chunk, (1L << 31) - 1)]
    [InlineData(UploadType.Chunk, 1L << 31)]
    [InlineData(UploadType.Chunk, (1L << 31) + 1)]
    [InlineData(UploadType.Stream, (1L << 31) - 1)]
    [InlineData(UploadType.Stream, 1L << 31)]
    [InlineData(UploadType.Stream, (1L << 31) + 1)]
    [InlineData(UploadType.Chunk, (1L << 32) - 1)]
    [InlineData(UploadType.Chunk, 1L << 32)]
    [InlineData(UploadType.Chunk, (1L << 32) + 1)]
    [InlineData(UploadType.Stream, (1L << 32) - 1)]
    [InlineData(UploadType.Stream, 1L << 32)]
    [InlineData(UploadType.Stream, (1L << 32) + 1)]
    public async Task LargeOffsetResumesWithoutTruncation(UploadType mode, long offset)
    {
        var tail = new byte[] { 1, 2, 3, 4, 5 };
        using var file = new VirtualFile(offset, tail);
        using var handler = new VirtualUpload(offset, file.Length);
        using var client = new HttpClient(handler);
        var url = new Uri("https://example.invalid/files/large");
        var upload = await UploadAsync(client, url, file, mode, false, bufferSize: 2);
        upload.AssertCompleted(offset + tail.Length);
        var expected = mode == UploadType.Chunk ? new[] { offset, offset + 2, offset + 4 } : new[] { offset };
        Assert.Equal(expected, upload.Patches.Select(Offset));
        Assert.Equal(tail, handler.Tail);
        Assert.Equal(file.Length, file.Position);
    }

    // C2: xUnit includes the seed, dimensions and exact persisted offsets in each case name.
    public static IEnumerable<object[]> InterruptionCases()
    {
        var random = new Random(20261213);
        for (int i = 0; i < 12; i++)
        {
            int size = random.Next(16, 257);
            int chunkSize = random.Next(4, 33);
            int interruptions = random.Next(1, 5);
            var stops = Enumerable.Range(0, interruptions).Select(_ => random.Next(1, size))
                .Distinct().OrderBy(value => value).ToArray();
            yield return new object[] { random.Next(), size, chunkSize, stops };
        }
    }

    [Theory(Timeout = 30000)]
    [MemberData(nameof(InterruptionCases))]
    public async Task SeededInterruptionsPreserveEveryByte(int seed, int size, int chunkSize, int[] stops)
    {
        var bytes = new byte[size];
        new Random(seed).NextBytes(bytes);
        using var handler = new LosePatchResponse();
        using var client = new HttpClient(handler);
        using var source = new MemoryStream(bytes);
        bool deferLength = (seed & 1) != 0;
        var url = await CreateAsync(client, deferLength ? null : size);
        int offset = 0;
        var mode = UploadType.Chunk;
        foreach (int stop in stops)
        {
            int requestSize = mode == UploadType.Chunk ? chunkSize : size;
            int distance = stop - offset;
            handler.Interrupt(failOnPatch: 1 + (distance - 1) / requestSize,
                prefixSize: 1 + (distance - 1) % requestSize);
            var interrupted = await UploadAsync(client, url, source, mode, deferLength, (uint)chunkSize);
            interrupted.AssertFailed<IOException>();
            Assert.Equal(offset, Offset(interrupted.Patches.First()));
            Assert.Equal(stop, (await HeadAsync(client, url)).UploadOffset);
            offset = stop;
            mode = mode == UploadType.Chunk ? UploadType.Stream : UploadType.Chunk;
        }

        var final = await UploadAsync(client, url, source, mode, deferLength, (uint)chunkSize);
        final.AssertCompleted(size);
        Assert.Equal(offset, Offset(final.Patches.First()));
        Assert.Equal(bytes, await client.GetByteArrayAsync(url));
    }
}
