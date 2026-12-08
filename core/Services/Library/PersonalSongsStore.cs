using System.Text.Json;
using System.Text.Json.Serialization;
using Cadenza.Core.Interfaces;
using Cadenza.Core.Models;

namespace Cadenza.Core.Services.Library;

/// <summary>
/// Liked and scored songs in one JSON file on this device. Every change applies in memory at once; a single
/// background writer then replaces the file atomically (temporary file, then move), so callers never wait on
/// disk I/O. Bursts of changes coalesce: at most one write is in flight and one more is pending, and the
/// pending one always holds the latest state.
/// </summary>
/// <remarks>
/// Bounded at <see cref="MaxSongs"/> songs. When a new song would go over, the song touched (liked or scored)
/// longest ago is dropped, choosing among scored-but-unliked songs first and liked songs only if there are none.
/// </remarks>
public sealed class PersonalSongsStore : IPersonalSongsStore
{
    public const int MaxSongs = 10_000;

    private static readonly JsonSerializerOptions _json = new()
    {
        Converters = { new JsonStringEnumConverter() },
    };

    private readonly string? _path;
    private readonly TimeProvider _clock;
    private readonly Lock _gate = new();
    private readonly Dictionary<string, SavedSong> _songs = new(StringComparer.Ordinal);

    // One Track per unchanged song, so a rebuilt Liked list hands the UI the same objects and its
    // reference-based list reuse (and PlaybackContext.StartingAt) keeps working after a like or score.
    private readonly Dictionary<string, (SavedSong Song, Track Track)> _tracks = new(StringComparer.Ordinal);
    private Track[]? _liked;
    private SavedSong[]? _all;

    // The writer's queue: one pending snapshot (null songs = delete the file) plus the task that drains it.
    private bool _hasPending;
    private SavedSong[]? _pendingSongs;
    private Task? _writer;

    /// <param name="path">JSON file, or null to keep songs in memory only.</param>
    /// <param name="clock">Source of the like and score times.</param>
    public PersonalSongsStore(string? path, TimeProvider clock)
    {
        ArgumentNullException.ThrowIfNull(clock);
        _path = path;
        _clock = clock;
        Load();
    }

    public IReadOnlyList<Track> Liked
    {
        get
        {
            lock (_gate)
            {
                _liked ??= _songs.Values
                    .Where(song => song.LikedAt is not null)
                    .OrderByDescending(song => song.LikedAt)
                    .Select(TrackFor)
                    .ToArray();

                return _liked;
            }
        }
    }

    /// <summary>Every liked or scored song, most recently touched first.</summary>
    public IReadOnlyList<SavedSong> All
    {
        get
        {
            lock (_gate)
            {
                _all ??= _songs.Values.OrderByDescending(TouchedAt).ToArray();

                return _all;
            }
        }
    }

    public bool IsLiked(string trackId)
    {
        ArgumentNullException.ThrowIfNull(trackId);
        lock (_gate)
            return _songs.TryGetValue(trackId, out var song) && song.IsLiked;
    }

    public int? ScoreOf(string trackId)
    {
        ArgumentNullException.ThrowIfNull(trackId);
        lock (_gate)
            return _songs.TryGetValue(trackId, out var song) ? song.Score : null;
    }

    public bool ToggleLike(Track track)
    {
        ArgumentNullException.ThrowIfNull(track);
        var now = _clock.GetUtcNow();
        lock (_gate)
        {
            _songs.TryGetValue(track.Id, out var existing);
            var liked = existing is not { IsLiked: true };
            if (liked)
                Put(SavedSong.From(track, now, existing?.Score, existing?.ScoredAt));
            else if (existing!.Score is null)
                _songs.Remove(track.Id);
            else
                Put(SavedSong.From(track, likedAt: null, existing.Score, existing.ScoredAt));

            Changed();

            return liked;
        }
    }

    public void SetScore(Track track, int? score)
    {
        ArgumentNullException.ThrowIfNull(track);
        if (score is < SavedSong.MinScore or > SavedSong.MaxScore)
            throw new ArgumentOutOfRangeException(nameof(score), score, $"A score must be from {SavedSong.MinScore} to {SavedSong.MaxScore}.");

        var now = _clock.GetUtcNow();
        lock (_gate)
        {
            _songs.TryGetValue(track.Id, out var existing);
            if (score is not null)
                Put(SavedSong.From(track, existing?.LikedAt, score, now));
            else if (existing is null)
                return;
            else if (!existing.IsLiked)
                _songs.Remove(track.Id);
            else
                Put(SavedSong.From(track, existing.LikedAt, score: null, scoredAt: null));

            Changed();
        }
    }

    public Task FlushAsync(CancellationToken cancellationToken = default)
    {
        Task? writer;
        lock (_gate)
            writer = _writer;

        // The writer drains every pending snapshot before it finishes, so this covers all earlier changes.
        return writer is null ? Task.CompletedTask : writer.WaitAsync(cancellationToken);
    }

    /// <summary>Deletes every like and score; the file is deleted by the background writer (see <see cref="FlushAsync"/>).</summary>
    public void Clear()
    {
        lock (_gate)
        {
            _songs.Clear();
            Invalidate();
            Schedule(songs: null);
        }
    }

    private static DateTimeOffset TouchedAt(SavedSong song)
    {
        var liked = song.LikedAt ?? DateTimeOffset.MinValue;
        var scored = song.ScoredAt ?? DateTimeOffset.MinValue;

        return liked > scored ? liked : scored;
    }

    // Called under _gate.
    private void Put(SavedSong song)
    {
        var isNew = !_songs.ContainsKey(song.Id);
        _songs[song.Id] = song;
        if (isNew && _songs.Count > MaxSongs)
            _songs.Remove(OldestEvictable(exceptId: song.Id).Id);
    }

    // Called under _gate. Scored-but-unliked songs go first, then liked ones; oldest touched within each.
    private SavedSong OldestEvictable(string exceptId)
    {
        SavedSong? oldest = null;
        foreach (var song in _songs.Values)
        {
            if (song.Id == exceptId)
                continue;

            if (oldest is null || (song.IsLiked, TouchedAt(song)).CompareTo((oldest.IsLiked, TouchedAt(oldest))) < 0)
                oldest = song;
        }

        return oldest!;
    }

    // Called under _gate.
    private void Changed()
    {
        Invalidate();
        if (_path is not null)
            Schedule(_songs.Values.ToArray());
    }

    private void Invalidate()
    {
        _liked = null;
        _all = null;
        foreach (var id in _tracks.Keys.Where(id => !_songs.ContainsKey(id)).ToArray())
            _tracks.Remove(id);
    }

    // Called under _gate.
    private Track TrackFor(SavedSong song)
    {
        if (_tracks.TryGetValue(song.Id, out var cached) && ReferenceEquals(cached.Song, song))
            return cached.Track;

        var track = song.ToTrack();
        _tracks[song.Id] = (song, track);

        return track;
    }

    // Called under _gate. SavedSong is immutable, so the snapshot array can be serialized off this thread.
    private void Schedule(SavedSong[]? songs)
    {
        if (_path is null)
            return;

        _pendingSongs = songs;
        _hasPending = true;
        _writer ??= Task.Run(WriteLoop);
    }

    private void WriteLoop()
    {
        while (true)
        {
            SavedSong[]? songs;
            lock (_gate)
            {
                if (!_hasPending)
                {
                    _writer = null;
                    return;
                }

                songs = _pendingSongs;
                _pendingSongs = null;
                _hasPending = false;
            }

            Write(songs);
        }
    }

    private void Write(SavedSong[]? songs)
    {
        var path = _path!;
        var temporary = path + ".tmp";
        try
        {
            if (songs is null)
            {
                File.Delete(temporary);
                File.Delete(path);
                return;
            }

            var directory = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(directory))
                Directory.CreateDirectory(directory);

            File.WriteAllBytes(temporary, JsonSerializer.SerializeToUtf8Bytes(songs, _json));
            File.Move(temporary, path, overwrite: true);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // Likes still work in memory this session; the next change tries the file again.
        }
    }

    private void Load()
    {
        if (_path is null || !File.Exists(_path))
            return;

        try
        {
            var songs = JsonSerializer.Deserialize<List<SavedSong?>>(File.ReadAllBytes(_path), _json) ?? [];
            var kept = songs
                .Select(Sanitize)
                .OfType<SavedSong>()
                .OrderByDescending(song => song.IsLiked)
                .ThenByDescending(TouchedAt);
            foreach (var song in kept)
            {
                if (_songs.Count == MaxSongs)
                    break;

                _songs.TryAdd(song.Id, song);
            }
        }
        catch (JsonException)
        {
            // Keep the unreadable file instead of letting the next like overwrite every saved like and score.
            _songs.Clear();
            SetAside(_path);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            _songs.Clear();
        }
    }

    private void SetAside(string path)
    {
        try
        {
            File.Move(path, $"{path}.unreadable-{_clock.GetUtcNow():yyyyMMdd-HHmmss}", overwrite: true);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // Couldn't move it; it will be replaced on the next change, as before.
        }
    }

    // The file is outside input: drop entries that are neither liked nor scored, and fill in missing text.
    private static SavedSong? Sanitize(SavedSong? song)
    {
        if (song is null || string.IsNullOrEmpty(song.Id))
            return null;

        var score = song.Score is >= SavedSong.MinScore and <= SavedSong.MaxScore ? song.Score : null;
        if (song.LikedAt is null && score is null)
            return null;

        return new SavedSong(
            song.Id,
            song.Name ?? "",
            song.Artist ?? "",
            song.ArtistId ?? "",
            song.Album ?? "",
            song.DurationMs,
            song.Url ?? "",
            song.Explicit,
            song.ArtworkUrl ?? "",
            song.LeadArtist ?? "",
            Enum.IsDefined(song.Source) ? song.Source : MusicSource.Spotify,
            Enum.IsDefined(song.Origin) ? song.Origin : MusicOrigin.Upload,
            song.LikedAt,
            score,
            score is null ? null : song.ScoredAt);
    }
}
