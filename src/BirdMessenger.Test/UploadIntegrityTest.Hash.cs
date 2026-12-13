using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Threading.Tasks;
using Xunit;

namespace BirdMessenger.Test;

public partial class UploadIntegrityTest
{
    // Only the .NET test site exposes this endpoint. Keep it out of the shared tusd suite.
    private static string Sha256(byte[] data) => Convert.ToHexString(SHA256.HashData(data));

    [Theory]
    [InlineData(UploadType.Chunk, 0)]
    [InlineData(UploadType.Chunk, 2 * 1024 * 1024 + 37)]
    [InlineData(UploadType.Stream, 2 * 1024 * 1024 + 37)]
    public async Task ServerSha256MatchesSourceWithoutDownloadingFile(UploadType mode, int size)
    {
        using var client = new HttpClient();
        var bytes = new byte[size];
        new Random(42).NextBytes(bytes);
        var expected = Sha256(bytes);
        var url = await CreateAsync(client);
        using var source = new ForwardOnlyStream(bytes);
        var upload = await UploadAsync(client, url, source, mode, true, bufferSize: 64 * 1024);
        upload.AssertCompleted(size);

        using var response = await client.GetAsync($"{url}/sha256");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);
        Assert.Equal(expected, await response.Content.ReadAsStringAsync());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ServerSha256RequiresCompletedUpload(bool deferLength)
    {
        using var client = new HttpClient(new LosePatchResponse(1));
        var bytes = new byte[] { 1, 2, 3, 4, 5 };
        var expected = Sha256(bytes);
        var url = await CreateAsync(client, deferLength ? null : bytes.Length);
        using var source = new ForwardOnlyStream(bytes);
        var interrupted = await UploadAsync(client, url, source, UploadType.Chunk, true, bufferSize: 2);
        interrupted.AssertFailed<IOException>();
        Assert.Equal(2, (await HeadAsync(client, url)).UploadOffset);

        using var partial = await client.GetAsync($"{url}/sha256");
        Assert.Equal(HttpStatusCode.Conflict, partial.StatusCode);
        using var complete = new MemoryStream(bytes);
        var retry = await UploadAsync(client, url, complete, UploadType.Stream, deferLength);
        retry.AssertCompleted(bytes.Length);
        Assert.Equal(expected, await client.GetStringAsync($"{url}/sha256"));
    }

    [Theory]
    [InlineData("invalid")]
    [InlineData("00000000000000000000000000000000")]
    public async Task ServerSha256RejectsUnknownFile(string id)
    {
        using var client = new HttpClient();
        using var response = await client.GetAsync($"{HttpClientExtensionTest.TusEndpoint}/{id}/sha256");
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }
}
