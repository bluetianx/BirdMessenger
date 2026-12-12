using System;

namespace BirdMessenger;

/// <summary>Specifies where to query tus server capabilities.</summary>
public class TusOptionRequestOption:TusRequestOptionBase
{
    /// <summary>The URL that accepts tus OPTIONS requests.</summary>
    public Uri Endpoint { get; set; }
}