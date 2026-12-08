using Cadenza.Core.Models;

namespace Cadenza.Core.Interfaces;

/// <summary>
/// Songs liked or scored in Cadenza, kept on this device. Changes apply in memory at once and are written
/// to disk in the background, so the UI thread never waits on the file.
/// </summary>
public interface IPersonalSongsStore
{
    /// <summary>Liked songs, most recently liked first.</summary>
    IReadOnlyList<Track> Liked { get; }

    bool IsLiked(string trackId);

    /// <summary>Likes or unlikes <paramref name="track"/>.</summary>
    /// <returns>Whether the track is liked now.</returns>
    bool ToggleLike(Track track);

    /// <summary>The track's optional score, or null if the listener hasn't given one.</summary>
    int? ScoreOf(string trackId);

    /// <summary>Sets or clears (<see langword="null"/>) the track's score.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The score is outside <see cref="SavedSong.MinScore"/>–<see cref="SavedSong.MaxScore"/>.</exception>
    void SetScore(Track track, int? score);

    /// <summary>Every liked or scored song, for taste and export.</summary>
    IReadOnlyList<SavedSong> All { get; }

    /// <summary>Waits until pending changes are on disk.</summary>
    Task FlushAsync(CancellationToken cancellationToken = default);

    /// <summary>Deletes every like and score, for example on disconnect.</summary>
    void Clear();
}
