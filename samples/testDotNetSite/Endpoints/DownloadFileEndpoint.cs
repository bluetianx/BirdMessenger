using System.Text;
using Microsoft.Net.Http.Headers;
using tusdotnet.Interfaces;
using tusdotnet.Models;

namespace TestDotNetSite.Endpoints;

public static class DownloadFileEndpoint
{
    public static async Task HandleRoute(HttpContext context)
    {
        var ct = context.RequestAborted;
        var config = context.RequestServices.GetRequiredService<DefaultTusConfiguration>();
        var id = context.Request.RouteValues["fileId"] as string;
        // This demo uses TusDiskStore's default GUID identifiers.
        if (config.Store is not ITusReadableStore store || !Guid.TryParseExact(id, "N", out _))
        {
            context.Response.StatusCode = StatusCodes.Status404NotFound;
            return;
        }

        var file = await store.GetFileAsync(id!, ct);
        if (file == null)
        {
            context.Response.StatusCode = StatusCodes.Status404NotFound;
            return;
        }
        var length = await config.Store.GetUploadLengthAsync(file.Id, ct);
        if (!length.HasValue || length != await config.Store.GetUploadOffsetAsync(file.Id, ct))
        {
            context.Response.StatusCode = StatusCodes.Status409Conflict;
            return;
        }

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
