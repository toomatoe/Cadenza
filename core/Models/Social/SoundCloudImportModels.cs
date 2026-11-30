namespace Cadenza.Core.Models.Social;

/// <summary>Where one pasted SoundCloud link is in an import.</summary>
public enum SoundCloudImportState
{
    /// <summary>The page is open; waiting for its download to land in the Downloads folder.</summary>
    Waiting,

    Uploading,

    Added,

    /// <summary>The file arrived but the server refused it, or it couldn't be read.</summary>
    Failed,

    /// <summary>Nothing arrived in time; the track probably has no Download button.</summary>
    NoDownload
}

/// <summary>One pasted link's progress. A new instance is reported each time it changes.</summary>
public sealed class SoundCloudImportItem
{
    public SoundCloudImportItem(string link, SoundCloudImportState state, string fileName = "", string detail = "")
    {
        Link = link;
        State = state;
        FileName = fileName;
        Detail = detail;
    }

    /// <summary>The tidied SoundCloud track link.</summary>
    public string Link { get; }

    public SoundCloudImportState State { get; }

    /// <summary>The downloaded file matched to this link, once there is one.</summary>
    public string FileName { get; }

    /// <summary>Why it failed, or a note such as "couldn't move it to the Recycle Bin".</summary>
    public string Detail { get; }

    public SoundCloudImportItem With(SoundCloudImportState state, string? fileName = null, string? detail = null) =>
        new(Link, state, fileName ?? FileName, detail ?? Detail);
}

/// <summary>How a SoundCloud link import behaves.</summary>
public sealed class SoundCloudImportOptions
{
    public SoundCloudImportOptions(string downloadsFolder, bool removeAfterAdding, TimeSpan idleTimeout)
    {
        DownloadsFolder = downloadsFolder;
        RemoveAfterAdding = removeAfterAdding;
        IdleTimeout = idleTimeout;
    }

    /// <summary>The folder the browser saves downloads to.</summary>
    public string DownloadsFolder { get; }

    /// <summary>Move each downloaded file to the Recycle Bin once it's in the library.</summary>
    public bool RemoveAfterAdding { get; }

    /// <summary>How long to wait with no new download before giving up on the links still waiting.</summary>
    public TimeSpan IdleTimeout { get; }
}
