# BirdMessenger

A .NET client for resumable tus uploads and HTTP downloads.

[English guide](https://github.com/bluetianx/BirdMessenger/blob/master/docs/doc_eng.md) · [中文文档](https://github.com/bluetianx/BirdMessenger/blob/master/docs/doc_zh.md) · [Releases](https://github.com/bluetianx/BirdMessenger/releases)

## Framework compatibility

The package targets `netstandard2.0`, `net5.0`, `net6.0`, `net7.0`, `net8.0` and `net10.0`. NuGet selects the `net10.0` assembly for .NET 11 applications. The package is tested in .NET 10 and 11 apps in both Debug and Release.

## Download a file

Use a URL that supports HTTP GET. To resume a partial download, save its checkpoint from the progress callback and pass it back as `ResumeFrom` with the matching file. Resuming requires a strong ETag and byte ranges.

```csharp
using BirdMessenger;

static async Task DownloadAsync(HttpClient client, Uri url, string path, CancellationToken ct)
{
    using var output = File.Open(path, FileMode.CreateNew, FileAccess.Write);
    using var download = await client.TusDownloadAsync(new TusDownloadRequestOption
    {
        FileLocation = url,
        OutputStream = output
    }, ct);
}
```

## Debug the library

The main package includes the library and XML documentation for IntelliSense. The separate symbol package contains portable PDBs with embedded source files and Source Link information for the exact release commit.

Add `https://symbols.nuget.org/download/symbols` to your debugger's symbol sources. The debugger can then download the matching PDB on demand.

* **Visual Studio** · Disable **Just My Code** and enable **Source Link support** in debugging options. Step into a BirdMessenger call with F11.
* **Rider** · Enable **External source debug** in the debugger settings. Use **Step Into**.
* **Offline debugging** · Download the matching `.snupkg` from the package version page on NuGet.org. Extract it as a ZIP and add the `lib/<framework>` directory matching the loaded DLL to the debugger's symbol paths.

The library uses Release optimizations. Some locals and lines may be optimized away.

**中文** · 主包提供 IntelliSense 文档。需要调试时，请启用 NuGet 符号服务器，按需加载独立符号包中包含源码的 PDB。Visual Studio 可关闭“仅我的代码”后按 F11 进入调用，Rider 可启用外部源码调试。
