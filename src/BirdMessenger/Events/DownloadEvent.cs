namespace BirdMessenger.Events;

/// <summary>Carries the original request options to download callbacks.</summary>
public abstract class DownloadEvent
{
    /// <summary>Initializes an event for the current download.</summary>
    /// <param name="tusRequestOption">The options supplied for the download.</param>
    public DownloadEvent(TusRequestOptionBase tusRequestOption)
    {
        TusRequestOption = tusRequestOption;
    }

    /// <summary>The options supplied for the download.</summary>
    public TusRequestOptionBase TusRequestOption { get; }
}
