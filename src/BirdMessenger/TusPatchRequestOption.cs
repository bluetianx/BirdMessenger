using System;
using System.IO;
using System.Threading.Tasks;
using BirdMessenger.Events;

namespace BirdMessenger;

/// <summary>Controls the data source, transfer mode and callbacks for a tus upload.</summary>
public class TusPatchRequestOption:TusRequestOptionBase
{
    /// <summary>The readable input stream. Resuming a partial upload requires a seekable stream containing the complete file.</summary>
    public Stream Stream { get; set; }
    
    /// <summary>The URL returned when the upload was created.</summary>
    public Uri FileLocation { get; set; }

    /// <summary>The transfer buffer size in bytes, from 1 through Int32.MaxValue. The default is 1 MiB.</summary>
    public uint UploadBufferSize = 1*1024*1024;

    /// <summary>The transfer mode. The default streams the data in one PATCH request.</summary>
    public UploadType UploadType = UploadType.Stream;
    
    /// <summary>Enable deferred-length handling for streams whose length may be unavailable.</summary>
    public bool IsUploadDeferLength { get; set; }
    
#nullable enable
    /// <summary>An optional callback reporting cumulative bytes sent. Streaming progress can precede server acknowledgement.</summary>
    public Func<UploadProgressEvent,Task>? OnProgressAsync { get; set; }
    
    /// <summary>An optional callback for transfer failures. Inspect the exception before deciding whether to resume.</summary>
    public Func<UploadExceptionEvent,Task>? OnFailedAsync { get; set; }
    
    /// <summary>Receives the final PATCH response or the HEAD response for an already completed upload.</summary>
    /// <remarks>Exceptions from this callback propagate to the caller without invoking <see cref="OnFailedAsync"/>.</remarks>
    public Func<UploadCompletedEvent,Task>? OnCompletedAsync { get; set; }

}
