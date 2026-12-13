using System;
using System.IO;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace BirdMessenger.Test;

public partial class UploadIntegrityTest
{
    private sealed class FailingReader : ForwardOnlyStream
    {
        private readonly int _failureOffset;
        private bool _failed;
        public readonly IOException Error = new("Read interrupted");

        public FailingReader(byte[] bytes, int failureOffset) : base(bytes) => _failureOffset = failureOffset;

        private void CheckRead()
        {
            if (!_failed && BytesRead == _failureOffset)
            {
                _failed = true;
                throw Error;
            }
        }

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken ct)
        {
            CheckRead();
            return base.ReadAsync(buffer, offset, count, ct);
        }

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default)
        {
            CheckRead();
            return base.ReadAsync(buffer, ct);
        }
    }

    // A1: distinguish a reader that failed on its very first read from one that returned
    // bytes before failing. Buffer the streaming body locally so no partial write can race HEAD.
    [Theory]
    [InlineData(UploadType.Chunk, 0, UploadType.Chunk, false)]
    [InlineData(UploadType.Chunk, 0, UploadType.Stream, false)]
    [InlineData(UploadType.Stream, 0, UploadType.Chunk, false)]
    [InlineData(UploadType.Stream, 0, UploadType.Stream, false)]
    [InlineData(UploadType.Stream, 2, UploadType.Chunk, false)]
    [InlineData(UploadType.Stream, 2, UploadType.Stream, false)]
    [InlineData(UploadType.Stream, 2, UploadType.Chunk, true)]
    [InlineData(UploadType.Stream, 2, UploadType.Stream, true)]
    public async Task ReaderFailureAtZeroServerOffset(UploadType firstMode, int consumed, UploadType retryMode,
        bool reopen)
    {
        using var client = new HttpClient();
        var url = await CreateAsync(client);
        var bytes = new byte[] { 1, 2, 3, 4, 5 };
        using var source = new FailingReader(bytes, consumed);
        using var interrupted = new HttpClient(new LosePatchResponse(1, prefixSize: 0));
        var first = await UploadAsync(interrupted, url, source, firstMode, true, bufferSize: 2);
        Assert.Same(source.Error, first.AssertFailed<Exception>().GetBaseException());
        Assert.Equal(firstMode == UploadType.Chunk ? 0 : 1, first.Patches.Count);
        Assert.Equal(consumed, source.BytesRead);
        Assert.Equal(0, (await HeadAsync(client, url)).UploadOffset);

        using var fresh = reopen ? new ForwardOnlyStream(bytes) : null;
        await AssertForwardOnlyRetryAsync(client, url, fresh ?? source, retryMode, reopen ? bytes : bytes[consumed..]);
    }

    // An EOF read alone does not consume bytes. An empty stream remains a valid complete source.
    [Theory]
    [InlineData(UploadType.Chunk)]
    [InlineData(UploadType.Stream)]
    public async Task EmptyForwardOnlySourceSurvivesUncommittedPatch(UploadType mode)
    {
        using var handler = new LosePatchResponse(1, prefixSize: 0);
        using var client = new HttpClient(handler);
        var url = await CreateAsync(client);
        using var source = new ForwardOnlyStream(Array.Empty<byte>());
        var first = await UploadAsync(client, url, source, mode, true);
        first.AssertFailed<IOException>();
        Assert.Empty(handler.SentBody);
        Assert.Equal(0, source.BytesRead);
        var head = await HeadAsync(client, url);
        Assert.Equal(0, head.UploadOffset);
        Assert.Equal(-1, head.UploadLength);

        var retry = await UploadAsync(client, url, source, mode, true);
        retry.AssertCompleted(0);
        Assert.Equal(0, (await HeadAsync(client, url)).UploadLength);
        Assert.Empty(await client.GetByteArrayAsync(url));
    }
}
