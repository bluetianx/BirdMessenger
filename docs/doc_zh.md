# BirdMessenger 使用文档

本文档适用于 BirdMessenger `4.1.0`。HTTP 下载和断点续传的用法见 [TusDownloadAsync](#tusdownloadasync)。

### 框架兼容性

NuGet 包提供 `netstandard2.0`、`net5.0`、`net6.0`、`net7.0`、`net8.0` 和 `net10.0` 六个目标框架的程序集。在 .NET 11 项目中，NuGet 会自动选择 `net10.0` 程序集。手动加载符号时也请选择 `lib/net10.0/BirdMessenger.pdb`。

上传和下载测试在 .NET 6、8、10、11 上运行。发布前还会分别在 .NET 10 和 11 应用中安装本地 NuGet 包，验证 Debug 和 Release 配置下的上传、下载取消和断点续传。

### 调试 BirdMessenger 源码

在调试器中添加 NuGet 符号服务器 `https://symbols.nuget.org/download/symbols` 并启用 Source Link。Visual Studio 可关闭“仅我的代码”后按 F11 进入调用，Rider 可启用外部源码调试。

`4.1.0` 主包 `.nupkg` 随 DLL 提供 IntelliSense 使用的 XML 文档，独立符号包 `.snupkg` 中的 PDB 嵌入源码。需要离线调试时，提前下载对应版本的符号包，按 ZIP 格式解压并将调试器的符号路径指向与实际加载的 DLL 匹配的 `lib/<目标框架>` 目录。详见[调试说明](nuget.md#debug-the-library)。

### 简单使用

* 集成依赖注入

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

* 延迟上传长度（Defer Length）

```c#
            // 使用 Defer Length 时不需要指定 UploadLength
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

* 直接使用HttpClient的扩展方法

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

### API文档

上传相关方法可通过 `ITusClient` 或 `HttpClient` 扩展方法调用。下载请使用 `HttpClient` 或具体类型 `TusClient`，原有的 `ITusClient` 接口保持不变。

#### TusCreateAsync

##### 定义

创建一个新的上传资源

```c#
Task<TusCreateResponse> TusCreateAsync(TusCreateRequestOption reqOption, CancellationToken ct = default)
```

##### 参数

###### TusCreateRequestOption

继承 [TusRequestOptionBase](#TusRequestOptionBase)

| 名称                | 类型                                                     | 说明                                                         |
| ------------------- | -------------------------------------------------------- | ------------------------------------------------------------ |
| Endpoint            | Uri                                                      | tus 服务器地址                                               |
| UploadLength        | long                                                     | 整个上传文件的大小（字节）                                   |
| IsUploadDeferLength | bool                                                     | 表示上传大小当前未知，将在后续传输                           |
| Metadata            | MetadataCollection, 实现 IDictionary<string, string>     | Upload-Metadata                                              |

##### 返回值

###### TusCreateResponse

继承 [TusResponseBase](#TusResponseBase)

| 名称         | 类型 | 说明              |
| ------------ | ---- | ----------------- |
| FileLocation | Uri  | 资源文件 URL      |

#### TusHeadAsync

##### 定义

tus HEAD 请求，获取上传偏移量

```c#
Task<TusHeadResponse> TusHeadAsync(TusHeadRequestOption reqOption, CancellationToken ct = default)
```

##### 参数

###### TusHeadRequestOption

继承 [TusRequestOptionBase](#TusRequestOptionBase)

| 名称         | 类型 | 说明          |
| ------------ | ---- | ------------- |
| FileLocation | Uri  | 上传文件 Uri  |

##### 返回值

###### TusHeadResponse

继承 [TusResponseBase](#TusResponseBase)

| 名称         | 类型 | 说明              |
| ------------ | ---- | ----------------- |
| UploadOffset | long | 上传偏移量        |
| UploadLength | long | 上传文件大小      |

#### TusPatchAsync

##### 定义

上传文件或从服务端已确认的位置续传

```c#
Task<TusPatchResponse> TusPatchAsync(TusPatchRequestOption reqOption, CancellationToken ct = default)
```

首次上传长度未知的流时，设置 `IsUploadDeferLength = true`，并提供从头开始的完整数据源。每次调用 `TusPatchAsync` 时，客户端先发出 `HEAD` 查询服务端进度。

**上传失败后，请根据数据源选择重试方式。**

- **可定位流**（`CanSeek == true`）可以续传。复用原上传 URL，提供与首次上传内容相同的完整文件流。客户端会按服务端确认的 `Upload-Offset` 定位。仅凭长度相同无法判断文件内容是否一致。
- **不可定位流**（`CanSeek == false`）只用于从头上传。失败后请重新打开或生成完整数据源。如果服务端偏移量为 0 且上传未完成，可以复用原 URL。如果服务端已保存部分数据，客户端会拒绝用不可定位流续传。此时可改用可定位的完整流，或调用 `TusCreateAsync` 创建新上传资源，从头上传。

> **不要复用已经读取过的不可定位流。** 即使 `Upload-Offset` 为 0，客户端也可能已从本地流中读走数据。BirdMessenger 不跨请求记录流的读取位置。复用该流可能只上传剩余内容，甚至将空文件报告为上传成功。

如果本地长度与服务端已声明的总长度不一致，或服务端确认的偏移量与发送的字节数不符，客户端会停止上传。请注册 `OnFailedAsync` 接收传输错误。方法仍可能返回部分进度，重试前可通过 `TusHeadAsync` 查询已确认的偏移量。

当 `HEAD` 确认已上传字节数等于已声明的总长度时，客户端直接将该响应传给 `OnCompletedAsync`，不再发送 `PATCH`。如果总长度尚未声明，即使没有剩余数据，也需要发送空的 `PATCH` 来确认总长度。完成回调自身抛出的异常会传给调用方，不会触发 `OnFailedAsync`。

##### 参数

###### TusPatchRequestOption

继承 [TusRequestOptionBase](#TusRequestOptionBase)

| 名称                | 类型                             | 说明                                                         |
| ------------------- | -------------------------------- | ------------------------------------------------------------ |
| Stream              | Stream                           | 完整数据源。不可定位流必须从头开始，续传需要可定位流         |
| FileLocation        | Uri                              | 文件 Uri                                                     |
| UploadBufferSize    | uint                             | 上传大小，默认 1MB                                           |
| UploadType          | UploadType                       | 使用 Chunk 或 Stream 上传，默认 Stream                       |
| IsUploadDeferLength | bool                             | 表示上传大小当前未知，将在后续传输                           |
| OnProgressAsync     | Func<UploadProgressEvent,Task>?  | 上传进度回调                                                 |
| OnFailedAsync       | Func<UploadExceptionEvent,Task>? | 上传异常回调                                                 |
| OnCompletedAsync    | Func<UploadCompletedEvent,Task>? | 上传完成回调                                                 |

##### 返回值

###### TusPatchResponse

继承 [TusResponseBase](#TusResponseBase)

| 名称         | 类型 | 说明                   |
| ------------ | ---- | ---------------------- |
| UploadedSize | long | 已上传字节数           |

#### TusOptionAsync

##### 定义

获取 tus 服务器信息

```c#
Task<TusOptionResponse> TusOptionAsync(TusOptionRequestOption reqOption, CancellationToken ct)
```

##### 参数

###### TusOptionRequestOption

继承 [TusRequestOptionBase](#TusRequestOptionBase)

| 名称     | 类型 | 说明          |
| -------- | ---- | ------------- |
| Endpoint | Uri  | tus 服务器地址 |

##### 返回值

###### TusOptionResponse

继承 [TusResponseBase](#TusResponseBase)

| 名称          | 类型         | 说明               |
| ------------- | ------------ | ------------------ |
| TusVersions   | List<string> | 服务器支持的版本   |
| TusExtensions | List<string> | 服务器支持的扩展   |

#### TusDeleteAsync

##### 定义

删除文件

```c#
Task<TusDeleteResponse> TusDeleteAsync(TusDeleteRequestOption reqOption, CancellationToken ct)
```

##### 参数

###### TusDeleteRequestOption

继承 [TusRequestOptionBase](#TusRequestOptionBase)

| 名称         | 类型 | 说明      |
| ------------ | ---- | --------- |
| FileLocation | Uri  | 文件 Uri  |

##### 返回值

###### TusDeleteResponse

继承 [TusResponseBase](#TusResponseBase)

---

#### TusDownloadAsync

客户端支持通过 HTTP GET 下载文件。服务端需要提供下载地址，部分服务端会将它与 tus 上传地址分开。

```csharp
Task<TusDownloadResponse> TusDownloadAsync(TusDownloadRequestOption reqOption,
    CancellationToken ct = default)
```

| 参数 | 说明 |
| --- | --- |
| `FileLocation` | 下载地址。使用相对路径时需设置 `HttpClient.BaseAddress`。 |
| `OutputStream` | 由调用方管理的可写流。首次下载使用空流，续传使用原来的部分文件，流必须支持定位。 |
| `ResumeFrom` | 首次下载留空。续传时传入与本地文件对应的 `TusDownloadCheckpoint`。 |
| `DownloadBufferSize` | 每次读取的最大字节数，默认 1 MiB。 |
| `OnProgressAsync` | 每次写入后报告累计的 `DownloadedSize`、可空的 `TotalSize` 和可用时的 `Checkpoint`。 |
| `OnCompletedAsync` / `OnFailedAsync` | 分别通知完成和传输失败。失败仍抛出异常，传输中途取消会抛出 `OperationCanceledException`，不触发这两个回调。 |

总长度已知时，客户端确认响应结束并校验长度后才报告 100% 进度。在这次回调中调用 `Cancel()` 并正常返回，下载仍会成功并触发 `OnCompletedAsync`。总长度未知时，读取到响应末尾前仍可取消。

首次下载时可在进度回调中保存断点。需要跨进程恢复时，先刷新文件，再持久化对应的断点。断点包含原始地址、已写入的字节数、强 ETag 和可选的总长度。调用方需要确保本地已写入的内容没有被改动。

```csharp
// 首次下载使用新的临时文件。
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

下载中断后，先关闭原来的输出流并确认断点与本地文件匹配。下次调用时使用新的取消令牌。

```csharp
// saved 来自前一次下载的进度回调。打开文件后无需手动设置 Position。
using var part = new FileStream(partPath, FileMode.Open, FileAccess.Write);
using var result = await httpClient.TusDownloadAsync(new TusDownloadRequestOption
{
    FileLocation = saved.FileLocation,
    OutputStream = part,
    ResumeFrom = saved
}, cancellationToken);
```

续传要求本地长度等于 `saved.Offset`。客户端自行设置 `Range`、`If-Range` 和 `Accept-Encoding`。服务端须返回相同的强 ETag，并在一次 206 响应中提供从断点到文件末尾的完整字节范围和总长度。服务端不提供强 ETag 时仍可从头下载。

如果本地文件比断点长，且能确认前 `saved.Offset` 字节与断点对应，请将这些字节复制到新的临时文件中再续传。文件过短或无法确认内容时，请保留原文件，另建文件重新下载。

若续传收到 200、416 或不匹配的响应头，客户端会在写入前抛出 `TusException`。传输中途失败时，已写入的字节可能保留。建议先下载到临时文件，成功后关闭文件再改名。释放 `TusDownloadResponse` 会释放 HTTP 消息，输出流仍由调用方关闭。

[完整示例](../samples/demo/Program.cs) 演示了取消、关闭文件、重新打开并续传的过程。

---

#### TusRequestOptionBase

##### 定义

Tus 请求基类

##### 属性

| 名称                  | 类型                                                     | 说明                         |
| --------------------- | -------------------------------------------------------- | ---------------------------- |
| OnPreSendRequestAsync | Func<[PreSendRequestEvent](#PreSendRequestEvent), Task>? | 发送 HTTP 请求前的回调       |
| HttpHeaders           | Dictionary<string,string>                                | 附加 HTTP 请求头             |

#### TusResponseBase

##### 定义

Tus 响应基类

##### 属性

| 名称                     | 类型                | 说明                |
| ------------------------ | ------------------- | ------------------- |
| OriginResponseMessage    | HttpResponseMessage | 原始 HTTP 响应      |
| OriginHttpRequestMessage | HttpRequestMessage  | 原始 HTTP 请求      |
| TusResumableVersion      | TusVersion          | 服务器 tus 版本     |

#### UploadEvent

##### 定义

Tus 上传事件抽象基类

##### 属性

| 名称             | 类型                                          | 说明 |
| ---------------- | --------------------------------------------- | ---- |
| TusRequestOption | [TusRequestOptionBase](#TusRequestOptionBase) |      |

#### PreSendRequestEvent

##### 定义

继承 UploadEvent

##### 属性

| 名称             | 类型                                          | 说明                              |
| ---------------- | --------------------------------------------- | --------------------------------- |
| TusRequestOption | [TusRequestOptionBase](#TusRequestOptionBase) |                                    |
| HttpRequestMsg   | HttpRequestMessage                            | 将发送到服务器的 HttpRequestMsg    |

#### UploadProgressEvent

##### 定义

继承 UploadEvent

##### 属性

| 名称         | 类型   | 说明                            |
| ------------ | ------ | ------------------------------- |
| TotalSize    | long?  | 整个上传大小（字节），未知时为 null |
| UploadedSize | long   | 已上传字节数                    |

#### UploadCompletedEvent

##### 定义

继承 UploadEvent

##### 属性

| 名称                | 类型                | 说明               |
| ------------------- | ------------------- | ------------------ |
| TusRequestOption    | TusRequestOptionBase |                    |
| OriginResponseMessage | HttpResponseMessage | 服务器原始响应     |

#### UploadExceptionEvent

##### 定义

继承 UploadEvent

##### 属性

| 名称                     | 类型                | 说明               |
| ------------------------ | ------------------- | ------------------ |
| TusRequestOption         | TusRequestOptionBase |                    |
| Exception                | Exception           | 上传过程中的异常   |
| OriginHttpResponse       | HttpResponseMessage | 原始 HTTP 响应     |
| OriginHttpRequestMessage | HttpRequestMessage  | 原始 HTTP 请求     |

#### TusException

##### 定义

继承 Exception

##### 属性

| 名称               | 类型                | 说明           |
| ------------------ | ------------------- | -------------- |
| OriginHttpRequest  | HttpRequestMessage  | 原始 HTTP 请求 |
| OriginHttpResponse | HttpResponseMessage | 原始 HTTP 响应 |





### 事件

### Event 
```C#
//每次发次http请求前会调用该事件
Func<PreSendRequestEvent,Task>? OnPreSendRequestAsync 

//文件上传进度
Func<UploadProgressEvent,Task>? OnProgressAsync
  

```




### 集成Polly
[参考这篇httpclientfactory如何集成Polly](https://docs.microsoft.com/en-us/aspnet/core/fundamentals/http-requests?view=aspnetcore-3.0#use-polly-based-handlers)
