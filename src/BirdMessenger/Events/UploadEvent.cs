namespace BirdMessenger.Events;

/// <summary>Carries the original request options to upload callbacks.</summary>
public abstract class UploadEvent
{
    /// <summary>Initializes an event for the current upload.</summary>
    /// <param name="tusRequestOption">The options supplied for the upload.</param>
    public UploadEvent(TusRequestOptionBase tusRequestOption)
    {
        TusRequestOption = tusRequestOption;
    }

    /// <summary>The options supplied for the upload.</summary>
    public TusRequestOptionBase TusRequestOption { get; }
}