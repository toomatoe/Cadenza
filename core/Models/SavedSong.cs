namespace Cadenza.Core.Models;

/// <summary>
/// A song the listener liked or scored in Cadenza, kept on this device. Holds the track's details so
/// Liked songs can be shown and played without asking Spotify or the shared library again.
/// </summary>
public sealed class SavedSong
{
    /// <summary>Lowest optional score.</summary>
    public const int MinScore = 1;

    /// <summary>Highest optional score.</summary>
    public const int MaxScore = 10;

    // Parameter names match the property names so System.Text.Json can round-trip the file.
    public SavedSong(
        string id,
        string name,
        string artist,
        string artistId,
        string album,
        int durationMs,
        string url,
        bool @explicit,
        string artworkUrl,
        string leadArtist,
        MusicSource source,
        MusicOrigin origin,
        DateTimeOffset? likedAt,
        int? score,
        DateTimeOffset? scoredAt)
    {
        Id = id;
        Name = name;
        Artist = artist;
        ArtistId = artistId;
        Album = album;
        DurationMs = durationMs;
        Url = url;
        Explicit = @explicit;
        ArtworkUrl = artworkUrl;
        LeadArtist = leadArtist;
        Source = source;
        Origin = origin;
        LikedAt = likedAt;
        Score = score;
        ScoredAt = scoredAt;
    }

    public string Id { get; }

    public string Name { get; }

    public string Artist { get; }

    public string ArtistId { get; }

    public string Album { get; }

    public int DurationMs { get; }

    public string Url { get; }

    public bool Explicit { get; }

    public string ArtworkUrl { get; }

    public string LeadArtist { get; }

    public MusicSource Source { get; }

    public MusicOrigin Origin { get; }

    /// <summary>When the song was liked, or null if it isn't liked.</summary>
    public DateTimeOffset? LikedAt { get; }

    /// <summary>The listener's optional score from <see cref="MinScore"/> to <see cref="MaxScore"/>, or null.</summary>
    public int? Score { get; }

    public DateTimeOffset? ScoredAt { get; }

    public bool IsLiked => LikedAt is not null;

    public static SavedSong From(Track track, DateTimeOffset? likedAt, int? score, DateTimeOffset? scoredAt)
    {
        ArgumentNullException.ThrowIfNull(track);

        return new SavedSong(
            track.Id,
            track.Name,
            track.Artist,
            track.ArtistId,
            track.Album,
            track.DurationMs,
            track.Url,
            track.Explicit,
            track.ArtworkUrl,
            track.LeadArtist,
            track.Source,
            track.Origin,
            likedAt,
            score,
            scoredAt);
    }

    public Track ToTrack() =>
        new(Id, Name, Artist, ArtistId, Album, DurationMs, Url, Explicit, ArtworkUrl, LeadArtist, Source, Origin);
}
