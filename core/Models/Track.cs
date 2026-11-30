using System.Globalization;

namespace Cadenza.Core.Models;

/// <summary>A Spotify track as shown in the library, search results, playlists and the queue.</summary>
public sealed class Track
{
    // WinUI's metadata generator treats init-only setters as regular setters, so these are
    // get-only properties set by the constructor to keep the model immutable and bindable.
    public Track(
        string id,
        string name,
        string artist,
        string artistId,
        string album,
        int durationMs,
        string url,
        bool explicitContent,
        string artworkUrl = "",
        string leadArtist = "",
        MusicSource source = MusicSource.Spotify,
        MusicOrigin origin = MusicOrigin.Upload)
    {
        LeadArtist = leadArtist.Length > 0 ? leadArtist : artist;
        Source = source;
        Origin = origin;
        Id = id;
        Name = name;
        Artist = artist;
        ArtistId = artistId;
        Album = album;
        DurationMs = durationMs;
        Url = url;
        Explicit = explicitContent;
        ArtworkUrl = artworkUrl;
    }

    public string Id { get; }

    public string Name { get; }

    /// <summary>All artist names, comma separated.</summary>
    public string Artist { get; }

    /// <summary>The first credited artist's name; used to match artists across services.</summary>
    public string LeadArtist { get; }

    /// <summary>The lead artist's ID, used for shuffle spacing.</summary>
    public string ArtistId { get; }

    public string Album { get; }

    public int DurationMs { get; }

    /// <summary>The track's open.spotify.com page, or for a library song its SoundCloud page (often empty).</summary>
    public string Url { get; }

    public bool Explicit { get; }

    public string ArtworkUrl { get; }

    public MusicSource Source { get; }

    /// <summary>True for Spotify tracks, which have an open.spotify.com page and can be shared by ID.</summary>
    public bool IsSpotify => Source == MusicSource.Spotify;

    /// <summary>For library songs: where the file came from. Always <see cref="MusicOrigin.Upload"/> for Spotify tracks.</summary>
    public MusicOrigin Origin { get; }

    /// <summary>A library song downloaded from SoundCloud; shown with a SoundCloud label.</summary>
    public bool IsSoundCloud => Source == MusicSource.Library && Origin == MusicOrigin.SoundCloud;

    /// <summary>Whether <see cref="Url"/> is a page that can be opened (Spotify, or a SoundCloud song's link).</summary>
    public bool HasPage => Url.Length > 0 && (IsSpotify || IsSoundCloud);

    /// <summary>Duration formatted as m:ss.</summary>
    public string Duration => TimeSpan.FromMilliseconds(DurationMs).ToString(@"m\:ss", CultureInfo.InvariantCulture);
}
