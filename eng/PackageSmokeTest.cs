// Compiled in a separate consumer project with the freshly built NuGet package.
using System.Net;
using BirdMessenger;
using BirdMessenger.Infrastructure;

if (args.Length != 1 || args[0] != $"net{Environment.Version.Major}.0")
    throw new InvalidOperationException($"Unexpected consumer runtime .NET {Environment.Version}.");

using var http = new HttpClient();
var client = new TusClient(http);
var created = await client.TusCreateAsync(new TusCreateRequestOption
{
    Endpoint = new Uri("http://localhost:5094/files"),
    IsUploadDeferLength = true
});
var url = created.FileLocation;
var bytes = new byte[64 * 1024 + 17];
new Random(42).NextBytes(bytes);
using var source = new MemoryStream(bytes, writable: false);
var upload = await client.TusPatchAsync(new TusPatchRequestOption
{
    FileLocation = url, Stream = source, UploadType = UploadType.Chunk, UploadBufferSize = 8192,
    OnFailedAsync = e => throw new IOException("Package upload failed.", e.Exception)
});
if (upload.UploadedSize != bytes.Length)
    throw new InvalidDataException("The package failed to upload all bytes.");

var path = Path.GetTempFileName();
try
{
    using var cancel = new CancellationTokenSource();
    TusDownloadCheckpoint? saved = null;
    using (var part = File.OpenWrite(path))
    {
        try
        {
            using var download = await http.TusDownloadAsync(new TusDownloadRequestOption
            {
                FileLocation = url, OutputStream = part, DownloadBufferSize = 4096,
                OnProgressAsync = e =>
                {
                    saved = e.Checkpoint;
                    cancel.Cancel();
                    return Task.CompletedTask;
                }
            }, cancel.Token);
            throw new InvalidOperationException("The download ignored cancellation.");
        }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested) { }
    }

    if (saved == null || saved.Offset != new FileInfo(path).Length || saved.TotalSize != bytes.Length)
        throw new InvalidDataException("The checkpoint does not match the partial file.");

    // A stale If-Range makes the sample server return the full representation.
    using (var part = File.OpenWrite(path))
    {
        try
        {
            using var stale = await client.TusDownloadAsync(new TusDownloadRequestOption
            {
                FileLocation = url, OutputStream = part,
                ResumeFrom = new TusDownloadCheckpoint(url, saved.Offset, "\"stale\"", saved.TotalSize)
            });
            throw new InvalidOperationException("A stale checkpoint was accepted.");
        }
        catch (TusException error) when (error.OriginHttpResponse?.StatusCode == HttpStatusCode.OK) { }
    }

    if (!File.ReadAllBytes(path).SequenceEqual(bytes.Take(checked((int)saved.Offset))))
        throw new InvalidDataException("A rejected resume modified the saved prefix.");

    using (var part = File.OpenWrite(path))
    {
        using var result = await client.TusDownloadAsync(new TusDownloadRequestOption
        {
            FileLocation = url, OutputStream = part,
            ResumeFrom = new TusDownloadCheckpoint(saved.FileLocation, saved.Offset, saved.ETag, saved.TotalSize)
        });
        if (result.OriginResponseMessage.StatusCode != HttpStatusCode.PartialContent ||
            result.DownloadedSize != bytes.Length || result.TotalSize != bytes.Length)
            throw new InvalidDataException("The resumed response did not complete the file.");
    }

    if (!File.ReadAllBytes(path).SequenceEqual(bytes))
        throw new InvalidDataException("Downloaded bytes differ from the uploaded file.");
    Console.WriteLine($".NET {Environment.Version} loaded {typeof(TusClient).Assembly.FullName} and passed the upload and resume checks.");
}
finally
{
    File.Delete(path);
}
