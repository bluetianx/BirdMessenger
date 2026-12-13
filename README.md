<img src="docs/img/logo.png" alt="BirdMessenger" height="120">

# BirdMessenger

[![GitHub](https://img.shields.io/github/license/bluetianx/BirdMessenger)](LICENSE) [![NuGet](https://img.shields.io/nuget/v/BirdMessenger.svg?color=blue&style=popout-square)](https://www.nuget.org/packages/BirdMessenger) [![NuGet](https://img.shields.io/nuget/dt/BirdMessenger.svg)](https://www.nuget.org/packages/BirdMessenger)
>"Our aim is to solve the problem of unreliable file uploads once and for all. tus is a new open protocol for resumable uploads built on HTTP. It offers simple, cheap and reusable stacks for clients and servers. It supports any language, any platform and any network." - https://tus.io


BirdMessenger is a .NET client for resumable tus uploads and HTTP downloads.

BirdMessenger 中文名为青鸟，相传为西王母的信使。它支持基于 tus 协议的断点上传，4.1.0 新增 HTTP 下载和断点续传。

[English guide](https://github.com/bluetianx/BirdMessenger/blob/master/docs/doc_eng.md) · [中文文档](https://github.com/bluetianx/BirdMessenger/blob/master/docs/doc_zh.md) · [Wiki](https://github.com/bluetianx/BirdMessenger/wiki)

## Features

### tus uploads

* Create
* HEAD
* PATCH
* OPTIONS
* DELETE

### HTTP downloads (4.1.0)

Download files with progress and cancellation. Resume an interrupted download using a saved checkpoint when the server supports byte ranges and strong ETags.

## Framework compatibility

BirdMessenger 4.1.0 ships assemblies for `netstandard2.0`, `net5.0`, `net6.0`, `net7.0`, `net8.0` and `net10.0`. The transfer tests run on .NET 6, 8, 10 and 11. NuGet selects the `net10.0` assembly for .NET 11 applications.

BirdMessenger 4.1.0 保留上述六个目标框架。使用 .NET 11 的项目可直接安装同一个 NuGet 包，NuGet 会自动选择 `net10.0` 程序集。完整验证步骤见[本地验证](#local-verification)。

## Install

This branch targets **4.1.0**. Check [NuGet](https://www.nuget.org/packages/BirdMessenger) for published versions. The commands below install the latest stable package.

```shell
dotnet add package BirdMessenger
```

Or use the Package Manager Console.

```powershell
Install-Package BirdMessenger
```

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

See the [cancel and resume demo](samples/demo/Program.cs) and the download guide in [English](docs/doc_eng.md#tusdownloadasync) or [中文](docs/doc_zh.md#tusdownloadasync).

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

Development is done on `master`. See [debugging the library](docs/nuget.md#debug-the-library) for debugger setup.

Version 4.1.0 includes IntelliSense XML with the DLLs. The separate symbol package provides portable PDBs with embedded source and Source Link.

### Local verification

To run the same checks as [CI](.github/workflows/test.yml), use the .NET 11 SDK with the .NET 6, 8, 10 and 11 runtimes and the ASP.NET Core 10 runtime in the same installation. Check the active installation with `dotnet --version` and `dotnet --list-runtimes`.

On macOS or Linux, leave port `5094` free and run these commands from the repository root.

```sh
artifacts=$(mktemp -d)
version=$(dotnet msbuild src/BirdMessenger/BirdMessenger.csproj -nologo -getProperty:Version)
bash eng/build-release.sh "$version" "$artifacts"
bash eng/test-tusd.sh --no-build --artifacts-path "$artifacts"
```

The first script builds the solution, runs the full test suite against a local tusdotnet server and verifies the locally built NuGet package without publishing it.

The .NET test site also exposes `GET /files/{fileId}/sha256`. It reads the completed file from storage and returns its SHA-256 digest as 64 uppercase hexadecimal characters. The hash tests compare this value with a digest computed from the original bytes before upload. Incomplete uploads return HTTP 409 and unknown IDs return HTTP 404. This endpoint is specific to the test site.

The second script runs the shared `TusInterop` tests against [tusd](https://github.com/tus/tusd), the Go reference server. The tests download completed uploads and compare the bytes with the original input, including after interruption and resume. These checks run in the tests only. The client does not automatically download uploaded files.

To run the Go checks alone, use `bash eng/test-tusd.sh`. The script verifies a pinned tusd download with SHA-256, starts it on a temporary loopback port and removes its test files on exit. Set `TUSD_BIN` to an existing tusd executable to skip the download.

With the .NET 10 SDK, you can still build the solution and run the .NET 6, 8 and 10 tests locally.

## Support and Sponsorship

<a href="https://www.jetbrains.com" target="_blank">
    <img src="./docs/img/jetbrains_logo.png" title="JetBrains" width="100" />
</a>
