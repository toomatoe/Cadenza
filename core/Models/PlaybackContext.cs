namespace Cadenza.Core.Models;

/// <summary>
/// The list a track was started from (a playlist, Liked songs, search results, the library), so Next and
/// Previous can keep going through it the way Spotify does. Holds a copy, so later changes to the page
/// don't move playback.
/// </summary>
public sealed class PlaybackContext
{
    /// <summary>Most tracks a context keeps; matches the catalog's page limit.</summary>
    public const int Capacity = CatalogModel.ItemLimit;

    /// <param name="name">What the list is called, for messages ("Liked songs", a playlist's name).</param>
    /// <param name="tracks">The list, in play order. Only the first <see cref="Capacity"/> are kept.</param>
    /// <param name="index">The track playing now.</param>
    public PlaybackContext(string name, IEnumerable<Track> tracks, int index)
    {
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(tracks);
        Name = name;
        Tracks = tracks.Take(Capacity).ToArray();
        if (index < 0 || index >= Tracks.Count)
            throw new ArgumentOutOfRangeException(nameof(index));

        Index = index;
    }

    public string Name { get; }

    public IReadOnlyList<Track> Tracks { get; }

    /// <summary>Position of the context's current track in <see cref="Tracks"/>.</summary>
    public int Index { get; private set; }

    public Track Current => Tracks[Index];

    public bool HasNext => Index < Tracks.Count - 1;

    /// <summary>The track after the current one, or null at the end.</summary>
    public Track? PeekNext => HasNext ? Tracks[Index + 1] : null;

    /// <summary>A context for one track played on its own.</summary>
    public static PlaybackContext OnlyTrack(string name, Track track) => new(name, [track], 0);

    /// <summary>A context starting at <paramref name="track"/> in <paramref name="tracks"/>, or just that track if it isn't there.</summary>
    public static PlaybackContext StartingAt(string name, IReadOnlyList<Track> tracks, Track track)
    {
        ArgumentNullException.ThrowIfNull(tracks);
        var limit = Math.Min(tracks.Count, Capacity);
        for (var index = 0; index < limit; index++)
        {
            if (ReferenceEquals(tracks[index], track))
                return new PlaybackContext(name, tracks, index);
        }

        return OnlyTrack(name, track);
    }

    /// <summary>Moves to the next track once it has started playing.</summary>
    public void Advance()
    {
        if (HasNext)
            Index++;
    }

    /// <summary>Moves back one track if <paramref name="track"/> is the one before the current track.</summary>
    public void StepBackTo(Track track)
    {
        if (Index > 0 && ReferenceEquals(Tracks[Index - 1], track))
            Index--;
    }
}
