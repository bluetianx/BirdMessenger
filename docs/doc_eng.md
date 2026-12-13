# Documentation

This guide covers BirdMessenger `4.1.0`. For resumable HTTP downloads, see [TusDownloadAsync](#tusdownloadasync).

## Framework compatibility

The package includes assemblies for `netstandard2.0`, `net5.0`, `net6.0`, `net7.0`, `net8.0` and `net10.0`. NuGet selects the `net10.0` assembly for .NET 11 applications. If you load symbols manually for a .NET 11 app, use `lib/net10.0/BirdMessenger.pdb` from the matching symbol package.

The transfer tests run on .NET 6, 8, 10 and 11. Before publishing, separate .NET 10 and 11 apps install the local NuGet package and verify uploads, download cancellation and resumption in both Debug and Release.

## Source debugging

Enable Source Link and the NuGet symbol server at `https://symbols.nuget.org/download/symbols`. In `4.1.0`, each portable PDB in the separate `.snupkg` embeds the source. The main `.nupkg` provides XML documentation for IntelliSense. See [debugging the library](nuget.md#debug-the-library).

## Getting started

* Integrate DI

```C#
						var services = new ServiceCollection();
            services.AddHttpClient<ITusClient, TusClient>(); // configure httpClient ,refer to https://docs.microsoft.com/en-us/dotnet/architecture/microservices/implement-resilient-applications/use-httpclientfactory-to-implement-resilient-http-requests
            var serviceProvider = services.BuildServiceProvider();
            var tusClient = serviceProvider.GetService<ITusClient>();
            
            var location = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location);
            // file to be uploaded
            FileInfo fileInfo = new FileInfo(Path.Combine(location, @"TestFile/test.txt"));
            using var fileStream = new FileStream(fileInfo.FullName,FileMode.Open,FileAccess.Read);
            MetadataCollection metadata = new MetadataCollection();
            metadata["filename"] = fileInfo.Name;
            TusCreateRequestOption tusCreateRequestOption = new TusCreateRequestOption()
            {
                Endpoint = TusEndpoint,
                Metadata = metadata,
                UploadLength = fileStream.Length
            };
            var resp = await tusClient.TusCreateAsync(tusCreateRequestOption, CancellationToken.None);

            TusPatchRequestOption tusPatchRequestOption = new TusPatchRequestOption
            {
                FileLocation = resp.FileLocation,
                Stream = fileStream,
                OnProgressAsync = x =>
                {
                    var uploadedProgress = x.TotalSize.HasValue ? (int)Math.Floor(100 * (double)x.UploadedSize / x.TotalSize.Value) : 0;
                    Console.WriteLine($"OnProgressAsync-TotalSize:{x.TotalSize}-UploadedSize:{x.UploadedSize}-uploadedProgress:{uploadedProgress}");
                    return Task.CompletedTask;
                },
                OnCompletedAsync = x =>
                {
                    var reqOption = x.TusRequestOption as TusPatchRequestOption;
                    Console.WriteLine($"File:{reqOption.FileLocation} Completed ");
                    return Task.CompletedTask;
                },
                OnFailedAsync = x =>
                {
                    Console.WriteLine($"error： {x.Exception.Message}");
                    if (x.OriginHttpRequestMessage is not null)
                    {
                        //log httpRequest
                    }

                    if (x.OriginResponseMessage is not null)
                    {
                        //log response
                    }
                    return Task.CompletedTask;
                }
            };

            var tusPatchResp = await tusClient.TusPatchAsync(tusPatchRequestOption, CancellationToken.None);
            // tusPatchResp.OriginResponseMessage
            // tusPatchResp.OriginHttpRequestMessage
```

* Deferred Length Upload

```c#
            // Use Defer Length when the upload size is not known upfront
            TusCreateRequestOption tusCreateRequestOption = new TusCreateRequestOption()
            {
                Endpoint = TusEndpoint,
                IsUploadDeferLength = true
            };
            var resp = await tusClient.TusCreateAsync(tusCreateRequestOption, CancellationToken.None);

            TusPatchRequestOption tusPatchRequestOption = new TusPatchRequestOption
            {
                FileLocation = resp.FileLocation,
                Stream = fileStream,
                IsUploadDeferLength = true,
                OnProgressAsync = x =>
                {
                    var uploadedSize = x.UploadedSize;
                    return Task.CompletedTask;
                }
            };
            var tusPatchResp = await tusClient.TusPatchAsync(tusPatchRequestOption, CancellationToken.None);
```

* Using HttpClient Extension Methods directly

  ```c#
  using var httpClient = new HttpClient();
              var location = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location);
              // file to be uploaded
              FileInfo fileInfo = new FileInfo(Path.Combine(location, @"TestFile/test.txt"));
              
              var fileStream = new FileStream(fileInfo.FullName,FileMode.Open,FileAccess.Read);
              MetadataCollection metadata = new MetadataCollection();
              metadata["filename"] = fileInfo.Name;
              TusCreateRequestOption tusCreateRequestOption = new TusCreateRequestOption()
              {
                  Endpoint = TusEndpoint,
                  Metadata = metadata,
                  UploadLength = fileStream.Length
              };
              var resp = await httpClient.TusCreateAsync(tusCreateRequestOption, CancellationToken.None);
              bool isInvokeOnProgressAsync = false;
              bool isInvokeOnCompletedAsync = false;
              long uploadedSize = 0;
  
              TusPatchRequestOption tusPatchRequestOption = new TusPatchRequestOption
              {
                  FileLocation = resp.FileLocation,
                  Stream = fileStream,
                  OnProgressAsync = x =>
                  {
                      isInvokeOnProgressAsync = true;
                      uploadedSize = x.UploadedSize;
                      var uploadedProgress = x.TotalSize.HasValue ? (int)Math.Floor(100 * (double)x.UploadedSize / x.TotalSize.Value) : 0;
                      Console.WriteLine($"OnProgressAsync-TotalSize:{x.TotalSize}-UploadedSize:{x.UploadedSize}-uploadedProgress:{uploadedProgress}");
                      return Task.CompletedTask;
                  },
                  OnCompletedAsync = x =>
                  {
                      isInvokeOnCompletedAsync = true;
                      var reqOption = x.TusRequestOption as TusPatchRequestOption;
                      Console.WriteLine($"File:{reqOption.FileLocation} Completed ");
                      return Task.CompletedTask;
                  },
                  OnFailedAsync = x =>
                  {
                      Console.WriteLine($"error： {x.Exception.Message}");
                      if (x.OriginHttpRequestMessage is not null)
                      {
                          //log httpRequest
                      }
  
                      if (x.OriginResponseMessage is not null)
                      {
                          //log response
                      }
                      return Task.CompletedTask;
                  }
              };
  
              var tusPatchResp = await httpClient.TusPatchAsync(tusPatchRequestOption, CancellationToken.None);
              // tusPatchResp.OriginResponseMessage
              // tusPatchResp.OriginHttpRequestMessage

  ```

See the [sample client](../samples/demo/Program.cs) and [tests](../src/BirdMessenger.Test).


### Polly Integration 
[HttpClientFactory With Polly](https://docs.microsoft.com/en-us/aspnet/core/fundamentals/http-requests?view=aspnetcore-3.0#use-polly-based-handlers)

### API Doc



#### TusCreateAsync



##### Definition

create a new upload resource

``` c#
Task<TusCreateResponse> TusCreateAsync(TusCreateRequestOption reqOption, CancellationToken ct = default)
```



##### Type Parameters

###### TusCreateRequestOption

[Derived TusRequestOptionBase](#TusRequestOptionBase)

| Name                | Type                                                     | Definition                                                   |
| ------------------- | -------------------------------------------------------- | ------------------------------------------------------------ |
| Endpoint            | Uri                                                      | tus server address                                           |
| UploadLength        | long                                                     | indicates the size of the entire upload in bytes             |
| IsUploadDeferLength | bool                                                     | indicates that the size of the upload is not known currently and will be transferred later |
| Metadata            | MetadataCollection,Implement IDictionary<string, string> | Upload-Metadata                                              |



##### Returns

###### TusCreateResponse

[Derived TusResponseBase](#TusResponseBase)

| Name         | Type | Definition        |
| ------------ | ---- | ----------------- |
| FileLocation | Uri  | resource file URL |



#### TusHeadAsync

##### Definition

tus Head request For getting upload-offset

```c#
Task<TusHeadResponse> TusHeadAsync(TusHeadRequestOption reqOption, CancellationToken ct = default)
```



##### Type Parameters

######  TusHeadRequestOption

[Derived TusRequestOptionBase](#TusRequestOptionBase)

| Name         | Type | Definition      |
| ------------ | ---- | --------------- |
| FileLocation | Uri  | Upload File Uri |



##### Returns

###### TusHeadResponse

[Derived TusResponseBase](#TusResponseBase)

| Name         | Type | Definition             |
| ------------ | ---- | ---------------------- |
| UploadOffset | long | Upload Offset          |
| UploadLength | long | the size of the upload |





#### TusPatchAsync

##### Definition

Upload a file or resume from the offset confirmed by the server.

```c#
Task<TusPatchResponse> TusPatchAsync(TusPatchRequestOption reqOption, CancellationToken ct = default)
```

For a new upload of unknown length, set `IsUploadDeferLength = true` and supply the complete source from the beginning. Each call to `TusPatchAsync` starts with a `HEAD` request to check the server's progress.

**Choose how to retry based on the source stream.**

- **Seekable stream** (`CanSeek == true`). Reuse the original upload URL and supply the complete file with the same content. The client seeks to the server's confirmed `Upload-Offset`. Matching lengths alone cannot establish that the content is the same.
- **Non-seekable stream** (`CanSeek == false`). Start from the beginning. After a failure, reopen or regenerate the complete source. If the offset is zero and the upload is incomplete, you can reuse the original URL. If the server has stored part of the file, the client rejects a non-seekable stream. Supply a complete seekable stream to resume, or call `TusCreateAsync` to create a new upload and start over.

> **Never reuse a non-seekable stream after reading from it.** Even when `Upload-Offset` is zero, the client may already have read local bytes. BirdMessenger does not track stream positions across calls. Reusing the stream can upload only the remaining bytes or even report success for an empty file.

A mismatch between the file length and the declared upload length, or an unexpected offset in a PATCH acknowledgement, stops the transfer. Register `OnFailedAsync` to receive transfer errors. A failed transfer can return partial progress. Use `TusHeadAsync` to check the confirmed offset before retrying.

When `HEAD` confirms that the offset equals the declared length, the client passes the HEAD response to `OnCompletedAsync` and skips `PATCH`. If the length is still undeclared and no bytes remain, the client sends an empty `PATCH` to declare it. Exceptions from the completion handler propagate to the caller without triggering `OnFailedAsync`.



##### Type Parameters



###### TusPatchRequestOption

[Derived TusRequestOptionBase](#TusRequestOptionBase)

| Name                | Type                             | Definition                                                   |
| ------------------- | -------------------------------- | ------------------------------------------------------------ |
| Stream              | Stream                           | Complete source. Non-seekable streams must start at the beginning. Resuming requires a seekable stream. |
| FileLocation        | Uri                              | file uri                                                     |
| UploadBufferSize    | uint                             | uploadSize ,default value 1MB                                |
| UploadType          | UploadType                       | setting upload file with chunk or stream, default value is Stream |
| IsUploadDeferLength | bool                             | indicates that the size of the upload is not known currently and will be transferred later |
| OnProgressAsync     | Func<UploadProgressEvent,Task>?  | invoke when uploading file                                   |
| OnFailedAsync       | Func<UploadExceptionEvent,Task>? | invoke when appear a Exception                               |
| OnCompletedAsync    | Func<UploadCompletedEvent,Task>? | invoke when complete uploading                               |



##### Returns

###### TusPatchResponse

[Derived TusResponseBase](#TusResponseBase)

| Name         | Type | Definition                          |
| ------------ | ---- | ----------------------------------- |
| UploadedSize | Long | indicate the size of uploaded bytes |





#### TusOptionAsync

##### Definition

getting tusServer Info

```c#
Task<TusOptionResponse> TusOptionAsync( TusOptionRequestOption reqOption, CancellationToken ct)
```

##### Type Parameters

###### TusOptionRequestOption

[Derived TusRequestOptionBase](#TusRequestOptionBase)

| Name     | Type | Definition         |
| -------- | ---- | ------------------ |
| Endpoint | Uri  | tus server address |



##### Returns

###### TusOptionResponse

[Derived TusResponseBase](#TusResponseBase)

| Name          | Type         | Definition                 |
| ------------- | ------------ | -------------------------- |
| TusVersions   | List<string> | server supports versions   |
| TusExtensions | List<string> | server supports extensions |



#### TusDeleteAsync

##### Definition

delete  file

```c#
Task<TusDeleteResponse> TusDeleteAsync(TusDeleteRequestOption reqOption, CancellationToken ct)
```



##### Type Parameters

###### TusDeleteRequestOption

[Derived TusRequestOptionBase](#TusRequestOptionBase)

| Name         | Type | Definition |
| ------------ | ---- | ---------- |
| FileLocation | Uri  | file uri   |



##### Returns

###### TusDeleteResponse

[Derived TusRequestOptionBase](#TusRequestOptionBase)





---



#### TusDownloadAsync

Use the `HttpClient` extension or the concrete `TusClient` class to download a file. The existing `ITusClient` interface remains unchanged. Supply a URL that supports HTTP GET, which may differ from the tus upload URL.

```csharp
Task<TusDownloadResponse> TusDownloadAsync(TusDownloadRequestOption reqOption,
    CancellationToken ct = default)
```

| Option | Behavior |
| --- | --- |
| `FileLocation` | Download URL. Relative paths require `HttpClient.BaseAddress`. |
| `OutputStream` | A writable stream owned by the caller. Start with an empty stream or reopen the matching seekable partial file. |
| `ResumeFrom` | Omit for a new download. To resume, supply the saved `TusDownloadCheckpoint` for this file. |
| `DownloadBufferSize` | Maximum bytes per read. Defaults to 1 MiB. |
| `OnProgressAsync` | Reports cumulative `DownloadedSize`, nullable `TotalSize` and an optional `Checkpoint` after each write. |
| `OnCompletedAsync` / `OnFailedAsync` | Notify success or transfer failure. Failures still throw. Cancellation during the transfer propagates as `OperationCanceledException` without either notification. |

For a known total size, the client reports 100% only after confirming the end of the response and checking the length. If that progress handler calls `Cancel()` and returns normally, the download still succeeds and `OnCompletedAsync` runs. For an unknown total size, cancellation remains possible until the client reads the end of the response.

Save the checkpoint from a progress event when available. For recovery across processes, flush the partial file before persisting the matching checkpoint. It records the original URI, byte offset, strong ETag and optional total size. Keep the local prefix unchanged.

```csharp
// On the first attempt, use an empty output stream and a temporary path.
TusDownloadCheckpoint? saved = null;
using var output = new FileStream(partPath, FileMode.CreateNew, FileAccess.Write);
using var download = await httpClient.TusDownloadAsync(new TusDownloadRequestOption
{
    FileLocation = fileUrl,
    OutputStream = output,
    OnProgressAsync = progress =>
    {
        if (progress.Checkpoint != null) saved = progress.Checkpoint;
        return Task.CompletedTask;
    }
}, cancellationToken);
```

After an interruption, close the first stream and check that the saved checkpoint matches the local file. Use a fresh cancellation token for the next call.

```csharp
// saved is a checkpoint from the earlier download. The client positions the stream.
using var part = new FileStream(partPath, FileMode.Open, FileAccess.Write);
using var result = await httpClient.TusDownloadAsync(new TusDownloadRequestOption
{
    FileLocation = saved.FileLocation,
    OutputStream = part,
    ResumeFrom = saved
}, cancellationToken);
```

The partial file must contain exactly `saved.Offset` bytes. The client manages `Range`, `If-Range` and `Accept-Encoding`. Resume requires a matching strong ETag and one 206 response covering the entire remaining byte range with a known total length. Servers without a strong ETag still support fresh downloads.

If the file is longer than the saved offset and you can verify its prefix, copy the first `saved.Offset` bytes to a new temporary file and resume there. If the file is shorter or you cannot verify the prefix, keep the original and start a fresh download in a new file.

If a resume request returns 200, 416 or inconsistent response headers, the client throws a `TusException` before appending data. An interrupted body can leave additional bytes on disk. Download to a temporary file. Once the download succeeds, close the file before renaming it. Dispose `TusDownloadResponse` to release the HTTP messages and close the output stream separately.

The [working example](../samples/demo/Program.cs) cancels a download, closes the file and resumes after reopening it.

---

#### TusRequestOptionBase

##### Definition

Responsible TusRequest Base Class



##### Properties

| Name                  | Type                                                     | Definition                                     |
| --------------------- | -------------------------------------------------------- | ---------------------------------------------- |
| OnPreSendRequestAsync | Func<[PreSendRequestEvent](#PreSendRequestEvent), Task>? | invoke before sending HTTP request to a server |
| HttpHeaders           | Dictionary<string,string>                                | add additional HTTP headers while HTTP request |
|                       |                                                          |                                                |



#### TusResponseBase

##### Definition

Responsible TusResponse Base Class



##### Properties

| Name                     | Type                | Definition                |
| ------------------------ | ------------------- | ------------------------- |
| OriginResponseMessage    | HttpResponseMessage | origin http response      |
| OriginHttpRequestMessage | HttpRequestMessage  | origin HttpRequestMessage |
| TusResumableVersion      | TusVersion          | tus version from server   |



#### UploadEvent

##### Definition

Tus Upload file Abstract Class event



##### Properties

| Name             | Type                                          | Definition |
| ---------------- | --------------------------------------------- | ---------- |
| TusRequestOption | [TusRequestOptionBase](#TusRequestOptionBase) |            |



#### PreSendRequestEvent

##### Definition

Derived UploadEvent

##### Properties

| Name             | Type                                          | Definition                              |
| ---------------- | --------------------------------------------- | --------------------------------------- |
| TusRequestOption | [TusRequestOptionBase](#TusRequestOptionBase) |                                         |
| HttpRequestMsg   | HttpRequestMessage                            | A HttpRequestMsg will be send to server |



#### TusException

##### Definition

Derived Exception

##### Properties

| Name               | Type                | Definition           |
| ------------------ | ------------------- | -------------------- |
| OriginHttpRequest  | HttpRequestMessage  | origin http request  |
| OriginHttpResponse | HttpResponseMessage | origin http response |

#### UploadProgressEvent

##### Definition

Derived UploadEvent

##### Properties

| Name         | Type   | Definition                                              |
| ------------ | ------ | ------------------------------------------------------- |
| TotalSize    | long?  | total size of the upload in bytes, null if unknown      |
| UploadedSize | long   | size of uploaded bytes                                  |

#### UploadCompletedEvent

##### Definition

Derived UploadEvent

##### Properties

| Name                  | Type                | Definition               |
| --------------------- | ------------------- | ------------------------ |
| TusRequestOption      | TusRequestOptionBase |                          |
| OriginResponseMessage | HttpResponseMessage | origin http response     |

#### UploadExceptionEvent

##### Definition

Derived UploadEvent

##### Properties

| Name                     | Type                | Definition                       |
| ------------------------ | ------------------- | -------------------------------- |
| TusRequestOption         | TusRequestOptionBase |                                  |
| Exception                | Exception           | exception during upload          |
| OriginHttpResponse       | HttpResponseMessage | origin http response             |
| OriginHttpRequestMessage | HttpRequestMessage  | origin http request              |
