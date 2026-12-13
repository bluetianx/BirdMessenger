using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using BirdMessenger.Collections;
using Xunit;
using Xunit.Abstractions;

namespace BirdMessenger.Test;

public class HttpClientExtensionTest
{
    private readonly ITestOutputHelper _testOutputHelper;
    public static readonly Uri TusEndpoint = new(
        Environment.GetEnvironmentVariable("BIRDMESSENGER_TEST_ENDPOINT") ?? "http://localhost:5094/files");

    public HttpClientExtensionTest(ITestOutputHelper testOutputHelper)
    {
        _testOutputHelper = testOutputHelper;
    }
    

    [Theory]
    [InlineData(1000)]
    [InlineData(50)]
    [InlineData(1)]
    [InlineData(0)]
    public async Task TestTusHeadAsync(long uploadLength)
    {
        using var httpClient = new HttpClient();
        TusCreateRequestOption tusCreateRequestOption = new TusCreateRequestOption()
        {
            Endpoint = TusEndpoint,
            UploadLength = uploadLength,
            IsUploadDeferLength = uploadLength <= 0,
            OnPreSendRequestAsync = x =>
            {
                _testOutputHelper.WriteLine("OnPreSendRequestAsync is invoked");
                return Task.CompletedTask;
            }
        };
        var resp = await httpClient.TusCreateAsync(tusCreateRequestOption, CancellationToken.None);
        
        bool isInovkeOnPreSendRequestAsync = false;
        var tusHeadRequestOption = new TusHeadRequestOption
        {
            FileLocation = resp.FileLocation,
            OnPreSendRequestAsync = x =>
            {
                _testOutputHelper.WriteLine("TusHeadRequestOption is invoked");
                isInovkeOnPreSendRequestAsync = true;
                return Task.CompletedTask;
            }
        };

        var tusHeadResp = await httpClient.TusHeadAsync(tusHeadRequestOption, CancellationToken.None);

        Assert.True(isInovkeOnPreSendRequestAsync);
        Assert.Equal(0, tusHeadResp.UploadOffset);
        if (uploadLength > 0)
        {
            Assert.Equal(uploadLength, tusHeadResp.UploadLength);
        }
        else
        {
            Assert.True(tusHeadResp.UploadLength < 0);
        }
        Assert.Equal(TusVersion.V1_0_0, tusHeadResp.TusResumableVersion);
    }

    #region TestPatch

    private static byte[] CreateUploadData()
    {
        // Keep a partial final chunk even with a 1 MiB buffer.
        var bytes = new byte[2 * 1024 * 1024 + 37];
        new Random(42).NextBytes(bytes);
        return bytes;
    }

    private static async Task AssertUploadedFileAsync(HttpClient client, Uri url, byte[] expected)
    {
        var head = await client.TusHeadAsync(new TusHeadRequestOption { FileLocation = url });
        Assert.Equal(expected.LongLength, head.UploadOffset);
        Assert.Equal(expected.LongLength, head.UploadLength);

        var downloaded = await client.GetByteArrayAsync(url);
        Assert.Equal(expected.Length, downloaded.Length);
        Assert.True(expected.SequenceEqual(downloaded), "The downloaded bytes differ from the upload source.");
    }

    [Theory]
    [Trait("Category", "TusInterop")]
    [InlineData(UploadType.Stream,1*1024)]
    [InlineData(UploadType.Stream,1*1024*1024)]
    [InlineData(UploadType.Chunk,1*1024)]
    [InlineData(UploadType.Chunk,4*1024*1024)]
    [InlineData(UploadType.Chunk,1*1024*1024)]
    public async Task TestPatchAsync(UploadType uploadOption,uint bufferSize)
    {
        using var httpClient = new HttpClient();
        var bytes = CreateUploadData();
        using var fileStream = new MemoryStream(bytes, writable: false);
        MetadataCollection metadata = new MetadataCollection();
        metadata["filename"] = "upload.bin";
        TusCreateRequestOption tusCreateRequestOption = new TusCreateRequestOption()
        {
            Endpoint = TusEndpoint,
            Metadata = metadata,
            UploadLength = fileStream.Length,
        };
        var resp = await httpClient.TusCreateAsync(tusCreateRequestOption, CancellationToken.None);
        bool isInvokeOnProgressAsync = false;
        bool isInvokeOnCompletedAsync = false;
        long uploadedSize = 0;
        bool isIncludedCustomHeader = true;
        string customHeader = "customHeader";
        string customHeaderValue = "customHeaderValue";
        bool isInvokeHeadMethod = false;

        TusPatchRequestOption tusPatchRequestOption = new TusPatchRequestOption
        {
            FileLocation = resp.FileLocation,
            Stream = fileStream,
            UploadType = uploadOption,
            UploadBufferSize = bufferSize,
            OnPreSendRequestAsync = x =>
            {
                x.HttpRequestMsg.Headers.TryGetValues(customHeader, out var values);
                if (values != null && values.Contains(customHeaderValue))
                {
                }
                else
                {
                    isIncludedCustomHeader = false;
                }

                if (!isInvokeHeadMethod)
                {
                    isInvokeHeadMethod = x.HttpRequestMsg.Method == HttpMethod.Head;
                }
                return Task.CompletedTask;
            },
            OnProgressAsync = x =>
            {
                isInvokeOnProgressAsync = true;
                uploadedSize = x.UploadedSize;
                var uploadedProgress = 0;
                if (x.TotalSize.HasValue)
                {
                    uploadedProgress = (int)Math.Floor(100 * (double)x.UploadedSize / x.TotalSize.Value);
                }
                _testOutputHelper.WriteLine($"OnProgressAsync-TotalSize:{x.TotalSize}-UploadedSize:{x.UploadedSize}-uploadedProgress:{uploadedProgress}");
                return Task.CompletedTask;
            },
            OnCompletedAsync = x =>
            {
                isInvokeOnCompletedAsync = true;
                var reqOption = x.TusRequestOption as TusPatchRequestOption;
                _testOutputHelper.WriteLine($"File:{reqOption.FileLocation} Completed ");
                return Task.CompletedTask;
            },
            OnFailedAsync = x =>
            {
                _testOutputHelper.WriteLine($"error： {x.Exception.Message}");
                return Task.CompletedTask;
            }
        };
        tusPatchRequestOption.HttpHeaders[customHeader] = customHeaderValue;

        var tusPatchResp = await httpClient.TusPatchAsync(tusPatchRequestOption, CancellationToken.None);
        
        Assert.True(isInvokeOnProgressAsync);
        Assert.True(isInvokeOnCompletedAsync);
        Assert.Equal(fileStream.Length,tusPatchResp.UploadedSize);
        Assert.True(isIncludedCustomHeader);
        Assert.True(isInvokeHeadMethod);
        await AssertUploadedFileAsync(httpClient, resp.FileLocation, bytes);
    }

    [Theory]
    [Trait("Category", "TusInterop")]
    [InlineData(UploadType.Stream,1*1024)]
    [InlineData(UploadType.Stream,1*1024*1024)]
    [InlineData(UploadType.Chunk,1*1024)]
    [InlineData(UploadType.Chunk,1*1024*1024)]
    public async Task TestResumeUploadAsync(UploadType uploadOption, uint bufferSize)
    {
        using var client = new HttpClient();
        var bytes = CreateUploadData();
        var created = await client.TusCreateAsync(new TusCreateRequestOption
        {
            Endpoint = TusEndpoint,
            UploadLength = bytes.Length
        });

        using var source = new MemoryStream(bytes, writable: false);
        long progress = 0;
        int completions = 0, failures = 0, heads = 0;
        bool headerMissing = false;
        var options = new TusPatchRequestOption
        {
            FileLocation = created.FileLocation,
            Stream = source,
            UploadType = uploadOption,
            UploadBufferSize = bufferSize,
            OnPreSendRequestAsync = evt =>
            {
                var request = evt.HttpRequestMsg;
                if (request.Method == HttpMethod.Head) heads++;
                if (!request.Headers.TryGetValues("X-Upload-Test", out var values) || !values.Contains("resume"))
                    headerMissing = true;
                return Task.CompletedTask;
            },
            OnProgressAsync = evt =>
            {
                progress = evt.UploadedSize;
                if (progress > bytes.Length / 2)
                    throw new IOException("Interrupted upload");
                return Task.CompletedTask;
            },
            OnCompletedAsync = _ => { completions++; return Task.CompletedTask; },
            OnFailedAsync = _ => { failures++; return Task.CompletedTask; }
        };
        options.HttpHeaders["X-Upload-Test"] = "resume";

        var interrupted = await client.TusPatchAsync(options);
        Assert.InRange(progress, 1L, bytes.LongLength - 1);
        Assert.Equal(progress, interrupted.UploadedSize);
        Assert.Equal(1, heads);
        Assert.Equal(1, failures);
        Assert.Equal(0, completions);

        // A streaming PATCH may report progress before the server has persisted the bytes.
        if (uploadOption == UploadType.Stream)
            await WaitForUploadUnlockAsync(client, created.FileLocation);

        source.Position = 0;
        options.OnProgressAsync = null;
        var resumed = await client.TusPatchAsync(options);
        Assert.Equal(2, heads);
        Assert.False(headerMissing);
        Assert.Equal(1, failures);
        Assert.Equal(1, completions);
        Assert.Equal(bytes.Length, resumed.UploadedSize);
        await AssertUploadedFileAsync(client, created.FileLocation, bytes);
    }

    private static async Task WaitForUploadUnlockAsync(HttpClient httpClient, Uri location)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        while (true)
        {
            using var request = new HttpRequestMessage(HttpMethod.Head, location);
            request.Headers.Add(TusHeaders.TusResumable, "1.0.0");
            using var response = await httpClient.SendAsync(request, timeout.Token);
            if (response.StatusCode != HttpStatusCode.Locked)
            {
                response.EnsureSuccessStatusCode();
                return;
            }
            await Task.Delay(50, timeout.Token);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ChunkUpload_DeclaresPreviouslyUnknownLengthOnlyOnFirstPatch(bool deferLength)
    {
        using var client = new HttpClient();
        var created = await client.TusCreateAsync(new TusCreateRequestOption
        {
            Endpoint = TusEndpoint,
            IsUploadDeferLength = true
        });
        using var data = new MemoryStream(new byte[5]);
        var lengths = new List<string>();
        var result = await client.TusPatchAsync(new TusPatchRequestOption
        {
            FileLocation = created.FileLocation,
            Stream = data,
            UploadType = UploadType.Chunk,
            UploadBufferSize = 2,
            IsUploadDeferLength = deferLength,
            OnPreSendRequestAsync = evt =>
            {
                var request = evt.HttpRequestMsg;
                if (request.Method == HttpMethod.Patch)
                    lengths.Add(request.Headers.TryGetValues(TusHeaders.UploadLength, out var value) ? value.Single() : null);
                return Task.CompletedTask;
            }
        });
        Assert.Equal(new[] { "5", null, null }, lengths);
        Assert.Equal(data.Length, result.UploadedSize);
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(0, true)]
    [InlineData(5, false)]
    [InlineData(5, true)]
    public async Task ChunkUpload_DeclaresDeferredLengthBeforeCompletionWhenNoBytesRemain(int size, bool deferLength)
    {
        using var client = new HttpClient();
        var created = await client.TusCreateAsync(new TusCreateRequestOption
        {
            Endpoint = TusEndpoint,
            IsUploadDeferLength = true
        });
        var bytes = new byte[size];
        if (size > 0)
        {
            // Simulate an interruption after the last data chunk but before declaring the length.
            using var chunk = new HttpRequestMessage(HttpMethod.Patch, created.FileLocation);
            chunk.Headers.Add(TusHeaders.TusResumable, "1.0.0");
            chunk.Headers.Add(TusHeaders.UploadOffset, "0");
            chunk.Content = new ByteArrayContent(bytes);
            chunk.Content.Headers.Add(TusHeaders.ContentType, TusHeaders.UploadContentTypeValue);
            using var response = await client.SendAsync(chunk);
            Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        }

        using var data = new MemoryStream(bytes);
        var lengthsAtCompletion = new List<long>();
        var result = await client.TusPatchAsync(new TusPatchRequestOption
        {
            FileLocation = created.FileLocation,
            Stream = data,
            UploadType = UploadType.Chunk,
            IsUploadDeferLength = deferLength,
            OnCompletedAsync = async evt =>
            {
                var head = await client.TusHeadAsync(new TusHeadRequestOption { FileLocation = created.FileLocation });
                lengthsAtCompletion.Add(head.UploadLength);
            }
        });

        Assert.Equal(new[] { data.Length }, lengthsAtCompletion);
        Assert.Equal(data.Length, result.UploadedSize);
        Assert.Equal(HttpStatusCode.NoContent, result.OriginResponseMessage.StatusCode);
        Assert.Equal(0L, result.OriginHttpRequestMessage.Content.Headers.ContentLength);
        Assert.Equal(TusVersion.V1_0_0, result.TusResumableVersion);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ChunkUpload_DoesNotCompleteWhenFinalLengthPatchIsRejected(bool deferLength)
    {
        using var client = new HttpClient();
        var created = await client.TusCreateAsync(new TusCreateRequestOption
        {
            Endpoint = TusEndpoint,
            IsUploadDeferLength = true
        });
        using var data = new MemoryStream();
        bool completed = false;
        HttpStatusCode? failure = null;
        await client.TusPatchAsync(new TusPatchRequestOption
        {
            FileLocation = created.FileLocation,
            Stream = data,
            UploadType = UploadType.Chunk,
            IsUploadDeferLength = deferLength,
            OnPreSendRequestAsync = evt =>
            {
                // Omit a required header so the server rejects the final PATCH.
                if (evt.HttpRequestMsg.Method == HttpMethod.Patch)
                    evt.HttpRequestMsg.Headers.Remove(TusHeaders.UploadOffset);
                return Task.CompletedTask;
            },
            OnCompletedAsync = evt =>
            {
                completed = true;
                return Task.CompletedTask;
            },
            OnFailedAsync = evt =>
            {
                failure = evt.OriginResponseMessage?.StatusCode;
                return Task.CompletedTask;
            }
        });

        Assert.False(completed);
        Assert.Equal(HttpStatusCode.BadRequest, failure);
    }

    [Theory]
    [Trait("Category", "TusInterop")]
    [InlineData(UploadType.Chunk, 1 * 1024)]
    [InlineData(UploadType.Chunk, 4 * 1024 * 1024)]
    public async Task TestPatchAsyncWithDeferLength_Chunk(UploadType uploadOption, uint bufferSize)
    {
        using var httpClient = new HttpClient();
        var bytes = CreateUploadData();
        using var fileStream = new MemoryStream(bytes, writable: false);
        MetadataCollection metadata = new MetadataCollection();
        metadata["filename"] = "upload.bin";

        // Create with deferred length (UploadLength=0, IsUploadDeferLength=true)
        TusCreateRequestOption tusCreateRequestOption = new TusCreateRequestOption()
        {
            Endpoint = TusEndpoint,
            Metadata = metadata,
            UploadLength = 0,
            IsUploadDeferLength = true
        };
        var resp = await httpClient.TusCreateAsync(tusCreateRequestOption, CancellationToken.None);

        bool isInvokeOnProgressAsync = false;
        bool isInvokeOnCompletedAsync = false;
        bool isInvokeHeadMethod = false;

        TusPatchRequestOption tusPatchRequestOption = new TusPatchRequestOption
        {
            FileLocation = resp.FileLocation,
            Stream = fileStream,
            UploadType = uploadOption,
            UploadBufferSize = bufferSize,
            IsUploadDeferLength = true,
            OnPreSendRequestAsync = x =>
            {
                if (!isInvokeHeadMethod)
                {
                    isInvokeHeadMethod = x.HttpRequestMsg.Method == HttpMethod.Head;
                }
                return Task.CompletedTask;
            },
            OnProgressAsync = x =>
            {
                isInvokeOnProgressAsync = true;
                _testOutputHelper.WriteLine($"OnProgressAsync-TotalSize:{x.TotalSize}-UploadedSize:{x.UploadedSize}");
                return Task.CompletedTask;
            },
            OnCompletedAsync = x =>
            {
                isInvokeOnCompletedAsync = true;
                var reqOption = x.TusRequestOption as TusPatchRequestOption;
                _testOutputHelper.WriteLine($"File:{reqOption.FileLocation} Completed");
                return Task.CompletedTask;
            },
            OnFailedAsync = x =>
            {
                _testOutputHelper.WriteLine($"error: {x.Exception.Message}");
                return Task.CompletedTask;
            }
        };

        var tusPatchResp = await httpClient.TusPatchAsync(tusPatchRequestOption, CancellationToken.None);

        Assert.True(isInvokeOnProgressAsync);
        Assert.True(isInvokeOnCompletedAsync);
        Assert.Equal(fileStream.Length, tusPatchResp.UploadedSize);
        Assert.True(isInvokeHeadMethod);
        await AssertUploadedFileAsync(httpClient, resp.FileLocation, bytes);
    }

    [Theory]
    [Trait("Category", "TusInterop")]
    [InlineData(UploadType.Stream, 1 * 1024)]
    [InlineData(UploadType.Stream, 1 * 1024 * 1024)]
    public async Task TestPatchAsyncWithDeferLength_Stream(UploadType uploadOption, uint bufferSize)
    {
        using var httpClient = new HttpClient();
        var bytes = CreateUploadData();
        using var fileStream = new MemoryStream(bytes, writable: false);
        MetadataCollection metadata = new MetadataCollection();
        metadata["filename"] = "upload.bin";

        // Create with deferred length (UploadLength=0, IsUploadDeferLength=true)
        TusCreateRequestOption tusCreateRequestOption = new TusCreateRequestOption()
        {
            Endpoint = TusEndpoint,
            Metadata = metadata,
            UploadLength = 0,
            IsUploadDeferLength = true
        };
        var resp = await httpClient.TusCreateAsync(tusCreateRequestOption, CancellationToken.None);

        bool isInvokeOnProgressAsync = false;
        bool isInvokeOnCompletedAsync = false;
        bool isInvokeHeadMethod = false;

        TusPatchRequestOption tusPatchRequestOption = new TusPatchRequestOption
        {
            FileLocation = resp.FileLocation,
            Stream = fileStream,
            UploadType = uploadOption,
            UploadBufferSize = bufferSize,
            IsUploadDeferLength = true,
            OnPreSendRequestAsync = x =>
            {
                if (!isInvokeHeadMethod)
                {
                    isInvokeHeadMethod = x.HttpRequestMsg.Method == HttpMethod.Head;
                }
                return Task.CompletedTask;
            },
            OnProgressAsync = x =>
            {
                isInvokeOnProgressAsync = true;
                _testOutputHelper.WriteLine($"OnProgressAsync-TotalSize:{x.TotalSize}-UploadedSize:{x.UploadedSize}");
                return Task.CompletedTask;
            },
            OnCompletedAsync = x =>
            {
                isInvokeOnCompletedAsync = true;
                var reqOption = x.TusRequestOption as TusPatchRequestOption;
                _testOutputHelper.WriteLine($"File:{reqOption.FileLocation} Completed");
                return Task.CompletedTask;
            },
            OnFailedAsync = x =>
            {
                _testOutputHelper.WriteLine($"error: {x.Exception.Message}");
                return Task.CompletedTask;
            }
        };

        var tusPatchResp = await httpClient.TusPatchAsync(tusPatchRequestOption, CancellationToken.None);

        Assert.True(isInvokeOnProgressAsync);
        Assert.True(isInvokeOnCompletedAsync);
        Assert.Equal(fileStream.Length, tusPatchResp.UploadedSize);
        Assert.True(isInvokeHeadMethod);
        await AssertUploadedFileAsync(httpClient, resp.FileLocation, bytes);
    }

    #endregion

    [Fact]
    public async Task TestTusOptionAsync()
    {
        using var httpClient = new HttpClient();
        TusOptionRequestOption tusOptionRequestOption = new TusOptionRequestOption()
        {
            Endpoint = TusEndpoint
        };
        var resp = await httpClient.TusOptionAsync(tusOptionRequestOption, CancellationToken.None);
        
        Assert.Equal(TusVersion.V1_0_0, resp.TusResumableVersion);
        Assert.Contains("1.0.0", resp.TusVersions);
    }
}
