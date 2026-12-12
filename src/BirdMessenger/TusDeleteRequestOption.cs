using System;

namespace BirdMessenger;

/// <summary>Identifies an upload to terminate.</summary>
public class TusDeleteRequestOption:TusRequestOptionBase
{
    /// <summary>The URL of the individual upload resource to delete.</summary>
    public Uri FileLocation { get; set; }
}