using Cadenza.Core.Interfaces;
using System.Text.Json;
using Cadenza.Core.Models.Recommendations;

namespace Cadenza.Core.Services.Recommendations;

/// <summary>
/// Cadenza's local listening events and recently suggested tracks, kept in one JSON file on this
/// device. Bounded so it never grows without limit; never uploaded.
/// </summary>
public sealed class ListeningHistoryStore : IListeningHistoryStore
{
    public const int MaxEvents = 2000;
    public const int RememberedRefreshes = 3;

    private readonly string? _path;
    private readonly object _gate = new();
    private State _state = new();
    private Task _writer = Task.CompletedTask;
    private bool _writePending;

    /// <param name="path">JSON file, or null to keep history in memory only.</param>
    public ListeningHistoryStore(string? path)
    {
        _path = path;
        Load();
    }

    public IReadOnlyList<ListeningEvent> Events => _state.Events;

    /// <summary>Track IDs shown in the last few refreshes.</summary>
    public IReadOnlySet<string> RecentlySuggested => _state.Suggestions.SelectMany(ids => ids).ToHashSet(StringComparer.Ordinal);

    public void Record(ListeningEvent listeningEvent)
    {
        ArgumentNullException.ThrowIfNull(listeningEvent);
        lock (_gate)
        {
            _state.Events.Add(listeningEvent);
            if (_state.Events.Count > MaxEvents)
                _state.Events.RemoveRange(0, _state.Events.Count - MaxEvents);
        }

        Save();
    }

    public void RememberSuggestions(IEnumerable<string> trackIds)
    {
        var ids = trackIds.ToArray();
        lock (_gate)
        {
            _state.Suggestions.Add(ids);
            if (_state.Suggestions.Count > RememberedRefreshes)
                _state.Suggestions.RemoveAt(0);
        }

        Save();
    }

    /// <summary>Deletes all local listening history, for example on disconnect.</summary>
    public void Clear()
    {
        lock (_gate)
            _state = new State();

        Save();
    }

    private void Load()
    {
        if (_path is null || !File.Exists(_path))
            return;

        try
        {
            _state = JsonSerializer.Deserialize<State>(File.ReadAllText(_path)) ?? new State();
        }
        catch (Exception error) when (error is IOException or JsonException)
        {
            _state = new State();
        }
    }

    /// <summary>Waits for pending writes, for example when the app closes.</summary>
    public void Flush(TimeSpan timeout)
    {
        Task writer;
        lock (_gate)
            writer = _writer;

        writer.Wait(timeout);
    }

    /// <summary>
    /// Schedules a write without blocking the caller (it runs on the UI thread at every song end).
    /// Bursts coalesce: one write in flight, and at most one more queued behind it that takes the latest state.
    /// </summary>
    private void Save()
    {
        if (_path is null)
            return;

        lock (_gate)
        {
            if (_writePending)
                return;

            _writePending = true;
            _writer = _writer.ContinueWith(_ => WriteLatest(), CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default);
        }
    }

    private void WriteLatest()
    {
        string json;
        lock (_gate)
        {
            _writePending = false;
            json = JsonSerializer.Serialize(_state);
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
            // History improves recommendations but isn't essential; keep working in memory.
        }
    }

    private sealed class State
    {
        public List<ListeningEvent> Events { get; init; } = [];

        public List<string[]> Suggestions { get; init; } = [];
    }
}
