using System;

namespace BirdMessenger;

/// <summary>Identifies the upload whose current offset should be queried.</summary>
public class TusHeadRequestOption:TusRequestOptionBase
{
    /// <summary>The URL of the existing tus upload resource.</summary>
    public Uri FileLocation { get; set; }
}