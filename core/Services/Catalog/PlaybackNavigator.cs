using Cadenza.Core.Models;

namespace Cadenza.Core.Services.Catalog;

/// <summary>
/// Decides what Next and Previous play. Next plays the listening queue first, then carries on through the
/// list the current track was started from (<see cref="PlaybackContext"/>). Previous goes back through
/// the tracks played this session. State only changes once a track has loaded, so a failed load leaves
/// everything as it was.
/// </summary>
public sealed class PlaybackNavigator
{
    /// <summary>Most tracks Previous can go back through.</summary>
    public const int HistoryLimit = 50;

    private readonly ListeningQueue _queue;
    private readonly List<Track> _history = [];

    public PlaybackNavigator(ListeningQueue queue)
    {
        _queue = queue;
    }

    /// <summary>The list playback is going through, or null before anything has played.</summary>
    public PlaybackContext? Context { get; private set; }

    /// <summary>The track that last loaded through this navigator.</summary>
    public Track? Current { get; private set; }

    public bool CanGoBack => _history.Count > 0;

    /// <summary>Songs played before <see cref="Current"/>, oldest first (at most <see cref="HistoryLimit"/>).</summary>
    public IReadOnlyList<Track> History => _history;

    /// <summary>Plays <paramref name="context"/>'s current track and makes it the list Next continues through.</summary>
    public async Task PlayAsync(PlaybackContext context, Func<Track, CancellationToken, Task> load, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(load);
        await load(context.Current, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        Context = context;
        MoveTo(context.Current);
    }

    /// <summary>Plays the queue entry at <paramref name="index"/>; the list underneath carries on afterwards.</summary>
    /// <returns><see langword="false"/> if <paramref name="index"/> is out of range.</returns>
    public async Task<bool> PlayQueueEntryAsync(int index, Func<Track, CancellationToken, Task> load, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(load);
        Track? played = null;
        var controller = new QueuePlaybackController(_queue);
        var started = await controller.PlayAsync(
            index,
            async (track, ct) =>
            {
                await load(track, ct);
                played = track;
            },
            cancellationToken);
        if (started && played is not null)
            MoveTo(played);

        return started;
    }

    /// <summary>Plays the next queue entry, else the next track in <see cref="Context"/>.</summary>
    /// <remarks>
    /// A track that fails to load (not a cancellation) is stepped over before the error is rethrown, so the
    /// next Next moves on instead of retrying the same broken track forever. Current and history stay put.
    /// </remarks>
    /// <returns><see langword="false"/> when there is nothing left to play.</returns>
    public async Task<bool> NextAsync(Func<Track, CancellationToken, Task> load, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(load);
        if (_queue.Entries.Count > 0)
        {
            var head = _queue.Entries[0];
            try
            {
                return await PlayQueueEntryAsync(0, load, cancellationToken);
            }
            catch (Exception error) when (error is not OperationCanceledException)
            {
                _queue.Consume(head.Id);
                throw;
            }
        }

        if (Context?.PeekNext is not { } next)
            return false;

        try
        {
            await load(next, cancellationToken);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            Context.Advance();
            throw;
        }

        cancellationToken.ThrowIfCancellationRequested();
        Context.Advance();
        MoveTo(next);

        return true;
    }

    /// <summary>Plays the track before the current one.</summary>
    /// <returns><see langword="false"/> when nothing has played before it.</returns>
    public async Task<bool> PreviousAsync(Func<Track, CancellationToken, Task> load, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(load);
        if (_history.Count == 0)
            return false;

        var previous = _history[^1];
        await load(previous, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        _history.RemoveAt(_history.Count - 1);
        Context?.StepBackTo(previous);
        Current = previous;

        return true;
    }

    /// <summary>Forgets the list and history, for example when the user disconnects.</summary>
    public void Reset()
    {
        Context = null;
        Current = null;
        _history.Clear();
    }

    private void MoveTo(Track track)
    {
        // Replaying the song that's already on shouldn't make Previous go "back" to the same song.
        if (Current is not null && !ReferenceEquals(Current, track))
        {
            _history.Add(Current);
            if (_history.Count > HistoryLimit)
                _history.RemoveAt(0);
        }

        Current = track;
    }
}
