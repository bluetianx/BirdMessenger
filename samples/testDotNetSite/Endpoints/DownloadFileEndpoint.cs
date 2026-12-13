using System.Security.Cryptography;
using System.Text;
using Microsoft.Net.Http.Headers;
using tusdotnet.Interfaces;
using tusdotnet.Models;

namespace TestDotNetSite.Endpoints;

public static class DownloadFileEndpoint
{
    private static async Task<ITusFile?> GetCompletedFileAsync(HttpContext context)
    {
        var ct = context.RequestAborted;
        var config = context.RequestServices.GetRequiredService<DefaultTusConfiguration>();
        var id = context.Request.RouteValues["fileId"] as string;
        // This demo uses TusDiskStore's default GUID identifiers.
        if (config.Store is not ITusReadableStore store || !Guid.TryParseExact(id, "N", out _))
        {
            context.Response.StatusCode = StatusCodes.Status404NotFound;
            return null;
        }

        var file = await store.GetFileAsync(id!, ct);
        if (file == null)
        {
            context.Response.StatusCode = StatusCodes.Status404NotFound;
            return null;
        }
        var length = await config.Store.GetUploadLengthAsync(file.Id, ct);
        if (!length.HasValue || length != await config.Store.GetUploadOffsetAsync(file.Id, ct))
        {
            context.Response.StatusCode = StatusCodes.Status409Conflict;
            return null;
        }

        return file;
    }

    public static async Task HandleSha256(HttpContext context)
    {
        context.Response.Headers.CacheControl = "no-store";
        var file = await GetCompletedFileAsync(context);
        if (file == null) return;

        var ct = context.RequestAborted;
        await using var stream = await file.GetContentAsync(ct);
        var digest = await SHA256.HashDataAsync(stream, ct);
        context.Response.ContentType = "text/plain; charset=utf-8";
        await context.Response.WriteAsync(Convert.ToHexString(digest), ct);
    }

    public static async Task HandleRoute(HttpContext context)
    {
        var file = await GetCompletedFileAsync(context);
        if (file == null) return;
        var ct = context.RequestAborted;

        // A completed file is immutable and its ID is never reused in this demo.
        // Mutable stores must supply their own strong, version-specific validator.
        var tag = new EntityTagHeaderValue($"\"{file.Id}\"");
        var metadata = await file.GetMetadataAsync(ct);
        var type = metadata.TryGetValue("contentType", out var content)
            ? content.GetString(Encoding.UTF8) : "application/octet-stream";
        var name = metadata.TryGetValue("filename", out var filename) ||
                   metadata.TryGetValue("name", out filename) ? filename.GetString(Encoding.UTF8) : null;
        var stream = await file.GetContentAsync(ct);
        await Results.Stream(stream, type, name, entityTag: tag, enableRangeProcessing: true)
            .ExecuteAsync(context);
    }
}
