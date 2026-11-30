namespace Cadenza.Core.Models.Social;

/// <summary>A song in the shared Cadenza library: music someone uploaded because it isn't on Spotify.</summary>
public sealed class LibraryTrack
{
    public LibraryTrack(
        string id,
        string title,
        string artist,
        string album,
        int durationMs,
        string format,
        string uploadedBy,
        MusicOrigin origin = MusicOrigin.Upload,
        string sourceUrl = "")
    {
        Id = id;
        Title = title;
        Artist = artist;
        Album = album;
        DurationMs = durationMs;
        Format = format;
        UploadedBy = uploadedBy;
        Origin = origin;
        SourceUrl = sourceUrl;
    }

    public string Id { get; }

    public string Title { get; }

    public string Artist { get; }

    public string Album { get; }

    public int DurationMs { get; }

    public string Format { get; }

    public string UploadedBy { get; }

    public MusicOrigin Origin { get; }

    /// <summary>The song's page where it came from (a SoundCloud track link), or empty.</summary>
    public string SourceUrl { get; }

    /// <summary>As a <see cref="Track"/> for the search list, queue and player.</summary>
    public Track ToTrack() => new(
        Id,
        Title,
        Artist,
        artistId: "",
        album: Album.Length > 0 ? Album : $"{(Origin == MusicOrigin.SoundCloud ? "SoundCloud" : "Cadenza library")} · added by {UploadedBy}",
        DurationMs,
        url: SourceUrl,
        explicitContent: false,
        source: MusicSource.Library,
        origin: Origin);
}

/// <summary>Song details sent with an upload, read from the file's tags (or its name) on the uploader's PC.</summary>
public sealed class UploadMetadata
{
    public UploadMetadata(
        string title,
        string artist,
        string album,
        int durationMs,
        MusicOrigin origin = MusicOrigin.Upload,
        string sourceUrl = "")
    {
        Title = title;
        Artist = artist;
        Album = album;
        DurationMs = durationMs;
        Origin = origin;
        SourceUrl = sourceUrl;
    }

    public string Title { get; }

    public string Artist { get; }

    public string Album { get; }

    public int DurationMs { get; }

    public MusicOrigin Origin { get; }

    /// <summary>A SoundCloud track link when <see cref="Origin"/> is SoundCloud, otherwise empty.</summary>
    public string SourceUrl { get; }

    /// <summary>A copy with a different origin and source link.</summary>
    public UploadMetadata WithOrigin(MusicOrigin origin, string sourceUrl) => new(Title, Artist, Album, DurationMs, origin, sourceUrl);
}
