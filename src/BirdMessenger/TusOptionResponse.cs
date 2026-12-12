using System.Collections.Generic;
using BirdMessenger.Abstractions;

namespace BirdMessenger;

/// <summary>Describes the capabilities advertised by a tus server.</summary>
public class TusOptionResponse:TusResponseBase
{
    /// <summary>The supported protocol versions from the Tus-Version header.</summary>
    public List<string> TusVersions { get; set; } = new List<string>();

    /// <summary>The extension names from the Tus-Extension header.</summary>
    public List<string> TusExtensions { get; set; } = new List<string>();
}