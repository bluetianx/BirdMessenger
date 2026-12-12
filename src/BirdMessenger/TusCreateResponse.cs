using System;
using BirdMessenger.Abstractions;

namespace BirdMessenger;

/// <summary>Describes a newly created tus resource.</summary>
public sealed class TusCreateResponse:TusResponseBase
{
    /// <summary>The upload URL resolved from the Location header. Keep it to resume the upload later.</summary>
    public Uri FileLocation { get; set; }
}