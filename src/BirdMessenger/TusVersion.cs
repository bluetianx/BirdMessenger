using System.ComponentModel;

namespace BirdMessenger;

/// <summary>Identifies the tus protocol version.</summary>
public enum TusVersion
{
    /// <summary>No recognized version was reported.</summary>
    Unknown = 0,
    
    /// <summary>The tus 1.0.0 protocol.</summary>
    [Description("1.0.0")]
    V1_0_0 = 1,
}