using System.Text.Json;
using Cadenza.Core.Interfaces;
using Cadenza.Core.Models;
using Cadenza.Core.Models.Recommendations;

namespace Cadenza.Core.Services.Recommendations;

/// <summary>
/// Remembers each artist's tracks so a refresh doesn't repeat ~20 Spotify searches. Entries last
/// <see cref="Lifetime"/>; the file holds at most <see cref="MaxArtists"/> artists (oldest dropped).
/// </summary>
public sealed class CachedTrackResolver : ITrackResolver
{
    public const int MaxArtists = 400;
    public static readonly TimeSpan Lifetime = TimeSpan.FromDays(7);

    private readonly ITrackResolver _inner;
    private readonly string? _path;
    private readonly Func<DateTimeOffset> _clock;
    private readonly Lock _lock = new();
    private Dictionary<string, Entry> _entries = [];
    private Task _writer = Task.CompletedTask;
    private bool _writePending;

    /// <param name="path">JSON cache file, or null to cache in memory only.</param>
    public CachedTrackResolver(ITrackResolver inner, string? path, Func<DateTimeOffset>? clock = null)
    {
        _inner = inner;
        _path = path;
        _clock = clock ?? (() => DateTimeOffset.UtcNow);
        Load();
    }

    public async Task<IReadOnlyList<Track>> FindTracksAsync(string artistName, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(artistName);
        var key = TasteProfile.Key(artistName);
        lock (_lock)
        {
            if (_entries.TryGetValue(key, out var cached) && _clock() - cached.Fetched < Lifetime)
                return cached.Tracks.Select(record => record.ToTrack()).ToArray();
        }

        var tracks = await _inner.FindTracksAsync(artistName, cancellationToken);
        lock (_lock)
        {
            _entries[key] = new Entry(_clock(), tracks.Select(TrackRecord.From).ToArray());
            if (_entries.Count > MaxArtists)
            {
                foreach (var stale in _entries.OrderBy(pair => pair.Value.Fetched).Take(_entries.Count - MaxArtists).Select(pair => pair.Key).ToArray())
                {
                    _entries.Remove(stale);
                }
            }

            Save();
        }

        return tracks;
    }

    public void Clear()
    {
        // The delete runs on the writer chain, after any write already queued, so a pending write can't
        // bring the cache back once it's been cleared.
        lock (_lock)
        {
            _entries = [];
            if (_path is null)
                return;

            _writer = _writer.ContinueWith(_ => DeleteFile(), CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default);
        }
    }

    private void DeleteFile()
    {
        try
        {
            File.Delete(_path!);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // Only a cache; a stale file just means a few searches are skipped until entries expire.
        }
    }

    private void Load()
    {
        if (_path is null || !File.Exists(_path))
            return;

        try
        {
            _entries = JsonSerializer.Deserialize<Dictionary<string, Entry>>(File.ReadAllText(_path)) ?? [];
        }
        catch (Exception error) when (error is IOException or JsonException)
        {
            _entries = [];
        }
    }

    /// <summary>Waits for a pending cache write (tests, and app shutdown).</summary>
    public void Flush(TimeSpan timeout)
    {
        Task writer;
        lock (_lock)
            writer = _writer;

        writer.Wait(timeout);
    }

    /// <summary>
    /// Schedules a background write; called under <see cref="_lock"/>. A refresh looks up ~20 artists, so writes
    /// coalesce into one in flight plus one queued, instead of rewriting the whole file on the UI thread each time.
    /// </summary>
    private void Save()
    {
        if (_path is null || _writePending)
            return;

        _writePending = true;
        _writer = _writer.ContinueWith(_ => WriteLatest(), CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default);
    }

    private void WriteLatest()
    {
        string json;
        lock (_lock)
        {
            _writePending = false;
            json = JsonSerializer.Serialize(_entries);
        }

        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            var temporary = _path + ".tmp";
            File.WriteAllText(temporary, json);
            File.Move(temporary, _path!, overwrite: true);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // Only an optimisation; the next refresh searches again.
        }
    }

    private sealed class Entry
    {
        public Entry(DateTimeOffset fetched, TrackRecord[] tracks)
        {
            Fetched = fetched;
            Tracks = tracks;
        }

        public DateTimeOffset Fetched { get; }

        public TrackRecord[] Tracks { get; }
    }}
