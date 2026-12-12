<img src="docs/img/logo.png" alt="BirdMessenger" height="120">

# BirdMessenger

[![GitHub](https://img.shields.io/github/license/bluetianx/BirdMessenger)](LICENSE) [![NuGet](https://img.shields.io/nuget/v/BirdMessenger.svg?color=blue&style=popout-square)](https://www.nuget.org/packages/BirdMessenger) [![NuGet](https://img.shields.io/nuget/dt/BirdMessenger.svg)](https://www.nuget.org/packages/BirdMessenger)
>"Our aim is to solve the problem of unreliable file uploads once and for all. tus is a new open protocol for resumable uploads built on HTTP. It offers simple, cheap and reusable stacks for clients and servers. It supports any language, any platform and any network." - https://tus.io


BirdMessenger is a .NET client for resumable tus uploads and HTTP downloads.

BirdMessenger 中文名为青鸟，相传为西王母的信使。它支持基于 tus 协议的断点上传，4.1 预览版新增了 HTTP 下载和断点续传。

[English guide](https://github.com/bluetianx/BirdMessenger/blob/master/docs/doc_eng.md) · [中文文档](https://github.com/bluetianx/BirdMessenger/blob/master/docs/doc_zh.md) · [Wiki](https://github.com/bluetianx/BirdMessenger/wiki)

## Features

### tus uploads

* Create
* HEAD
* PATCH
* OPTIONS
* DELETE

### HTTP downloads (4.1.0-beta)

Download files with progress and cancellation. Resume an interrupted download using a saved checkpoint when the server supports byte ranges and strong ETags.

## Install

### Stable (4.0.0)

Package manager

``Install-Package BirdMessenger -Version 4.0.0``

.NET CLI

``dotnet add package BirdMessenger --version 4.0.0``

### Beta (4.1.0-beta)

``dotnet add package BirdMessenger --version 4.1.0-beta``

You can also download the package from the [GitHub pre-release](https://github.com/bluetianx/BirdMessenger/releases/tag/v4.1.0-beta) and use the folder containing the `.nupkg` as a local NuGet source.

## Getting Started

### Download a file

Use a URL that serves the file over HTTP GET. A tus upload URL works only if the server also exposes a download endpoint there.

```csharp
using BirdMessenger;

static async Task DownloadAsync(HttpClient http, Uri url, string path, CancellationToken ct)
{
    using var output = new FileStream(path, FileMode.CreateNew, FileAccess.Write);
    using var result = await http.TusDownloadAsync(new TusDownloadRequestOption
    {
        FileLocation = url,
        OutputStream = output
    }, ct);
    Console.WriteLine($"Downloaded {result.DownloadedSize} bytes");
}
```

In `OnProgressAsync`, save the latest non-null `Checkpoint` alongside the matching partial file. To resume, reopen that file with `FileMode.Open` and pass the checkpoint as `ResumeFrom`. The client checks the response before appending. If the server ignores the range or the file has changed, the request fails and the existing prefix stays intact.

See the [cancel and resume demo](https://github.com/bluetianx/BirdMessenger/blob/v4.1.0-beta/samples/demo/Program.cs) and the download guide in [English](https://github.com/bluetianx/BirdMessenger/blob/v4.1.0-beta/docs/doc_eng.md#tusdownloadasync) or [中文](https://github.com/bluetianx/BirdMessenger/blob/v4.1.0-beta/docs/doc_zh.md#tusdownloadasync).

### Upload a file

```C#
public static Uri TusEndpoint = new Uri("http://localhost:5094/files");

        static async Task Main(string[] args)
        {
            await DemoUseTusClientByDependencyInjection();
            
            await DemoUseHttpClient();

        }
        /// <summary>
        /// recommend using DependencyInjection 
        /// </summary>
        private static async Task DemoUseTusClientByDependencyInjection()
        {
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
                //UploadBufferSize = 2*1024*1024, // upload size ,default value is 1MB
                //UploadType = UploadType.Chunk,  // setting upload file with Stream or chunk ,default value is Stream
                OnProgressAsync = x =>
                {
                    var uploadedProgress = x.TotalSize > 0 ? (int)(100d * x.UploadedSize / x.TotalSize.Value) : 0;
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
        }

        /// <summary>
        /// using httpclient directly
        /// </summary>
        private static async Task DemoUseHttpClient()
        {
            using var httpClient = new HttpClient();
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
            var resp = await httpClient.TusCreateAsync(tusCreateRequestOption, CancellationToken.None);
            bool isInvokeOnProgressAsync = false;
            bool isInvokeOnCompletedAsync = false;
            long uploadedSize = 0;

            TusPatchRequestOption tusPatchRequestOption = new TusPatchRequestOption
            {
                FileLocation = resp.FileLocation,
                Stream = fileStream,
                //UploadBufferSize = 2*1024*1024, // upload size ,default value is 1MB
                //UploadType = UploadType.Chunk,  // setting upload file with Stream or chunk ,default value is Stream
                OnProgressAsync = x =>
                {
                    isInvokeOnProgressAsync = true;
                    uploadedSize = x.UploadedSize;
                    var uploadedProgress = x.TotalSize > 0 ? (int)(100d * x.UploadedSize / x.TotalSize.Value) : 0;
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
        }
```

* You can see more examples in unit tests

## Document

[Wiki](https://github.com/bluetianx/BirdMessenger/wiki)

## Development

Development is done on `master`. See [debugging the library](docs/nuget.md#debug-the-library) and the [release checklist](docs/publishing.md).

The next release after `4.1.0-beta` ships XML documentation for IntelliSense with the DLLs. The separate symbol package includes portable PDBs with embedded source and Source Link. For `4.1.0-beta`, use the NuGet symbol server and Source Link to fetch the source from GitHub.

## Support and Sponsorship

<a href="https://www.jetbrains.com" target="_blank">
    <img src="./docs/img/jetbrains_logo.png" title="JetBrains" width="100" />
</a>
