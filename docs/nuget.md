# BirdMessenger

A .NET client for resumable tus uploads and HTTP downloads.

[English guide](https://github.com/bluetianx/BirdMessenger/blob/master/docs/doc_eng.md) · [中文文档](https://github.com/bluetianx/BirdMessenger/blob/master/docs/doc_zh.md) · [Releases](https://github.com/bluetianx/BirdMessenger/releases)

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

When you reference this package directly in an SDK-style app, a Debug build copies the matching portable PDB next to BirdMessenger.dll by default. The PDB includes source files and Source Link information for the exact release commit. You can step into library code without cloning the repository.

* **Visual Studio** · Disable **Just My Code** and enable **Source Link support** in debugging options. Step into a BirdMessenger call with F11.
* **Rider** · Enable **External source debug** in the debugger settings. Use **Step Into**.
* If symbols are missing, enable the [NuGet symbol server](https://symbols.nuget.org/download/symbols) or point the debugger to the PDB next to the selected DLL in the NuGet package cache.

The library uses Release optimizations. Some locals and lines may be optimized away. Set `CopyDebugSymbolFilesFromPackages` to `false` in the consuming project to opt out of automatic symbol copying.

**中文** · 直接引用此包的 SDK 风格应用在 Debug 构建时默认复制匹配的 PDB。符号中已嵌入源码，调试时无需克隆仓库。Visual Studio 可关闭“仅我的代码”，在调用处按 F11 单步进入。Rider 请启用外部源码调试。
