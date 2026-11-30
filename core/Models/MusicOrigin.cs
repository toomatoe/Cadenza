namespace Cadenza.Core.Models;

/// <summary>Where a shared-library song came from before it was uploaded. Shown as a label; playback is the same.</summary>
public enum MusicOrigin
{
    /// <summary>A music file someone had.</summary>
    Upload,

    /// <summary>A file downloaded from SoundCloud with the artist's own Download button.</summary>
    SoundCloud
}
