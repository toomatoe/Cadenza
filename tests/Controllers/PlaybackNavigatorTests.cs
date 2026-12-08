using Cadenza.Core.Models;
using Cadenza.Core.Services.Catalog;
using static Cadenza.UnitTests.Fixtures.TestData;

namespace Cadenza.UnitTests.Controllers;

[TestClass]
public sealed class PlaybackNavigatorTests
{
    private const string ContextName = "Playlist";

    private static readonly Func<Track, CancellationToken, Task> _noOp = (_, _) => Task.CompletedTask;

    private static readonly Func<Track, CancellationToken, Task> _failingLoad =
        (_, _) => Task.FromException(new InvalidOperationException("load failed"));

    private static readonly Func<Track, CancellationToken, Task> _mustNotLoad =
        (_, _) => throw new AssertFailedException("must not load");

    [TestMethod]
    public async Task NextPlaysQueueEntriesFirstThenResumesTheContextAfterItsTrack()
    {
        var tracks = Songs(3);
        var queued = new[] { Song("q1", "queue"), Song("q2", "queue") };
        var queue = new ListeningQueue();
        var navigator = new PlaybackNavigator(queue);
        var loaded = new List<Track>();
        await navigator.PlayAsync(new PlaybackContext(ContextName, tracks, 0), Record(loaded), CancellationToken.None);
        queue.AddRange(queued);

        for (var step = 0; step < 4; step++)
            Assert.IsTrue(await navigator.NextAsync(Record(loaded), CancellationToken.None), "Next plays while tracks remain");

        CollectionAssert.AreEqual(
            new[] { tracks[0], queued[0], queued[1], tracks[1], tracks[2] },
            loaded,
            "Queue first, then the context after its track");
        Assert.IsEmpty(queue.Entries, "Played queue entries are consumed");
        Assert.AreSame(tracks[2], navigator.Current, "Current is the last track played");
    }

    [TestMethod]
    public async Task NextWalksTheContextAndReturnsFalseAtTheEndWithoutChangingState()
    {
        var tracks = Songs(2);
        var navigator = new PlaybackNavigator(new ListeningQueue());
        await navigator.PlayAsync(new PlaybackContext(ContextName, tracks, 0), _noOp, CancellationToken.None);

        Assert.IsTrue(await navigator.NextAsync(_noOp, CancellationToken.None), "Next moves to the second track");
        var context = navigator.Context!;
        var finished = await navigator.NextAsync(_mustNotLoad, CancellationToken.None);

        Assert.IsFalse(finished, "Next returns false at the end of the context");
        Assert.AreSame(tracks[1], navigator.Current, "Current is unchanged at the end");
        Assert.AreSame(context, navigator.Context, "Context is unchanged at the end");
        Assert.AreEqual(1, context.Index, "Context index is unchanged at the end");
        Assert.AreSame(tracks[0], await PeekPreviousAsync(navigator), "History is unchanged at the end");
    }

    [TestMethod]
    public async Task NextReturnsFalseBeforeAnythingHasPlayed()
    {
        var navigator = new PlaybackNavigator(new ListeningQueue());

        Assert.IsFalse(await navigator.NextAsync(_mustNotLoad, CancellationToken.None), "Nothing to play without a context or queue");
    }

    [TestMethod]
    public async Task FailedPlayLeavesStateUnchanged()
    {
        var (navigator, queue, tracks) = await StartedNavigatorAsync();
        var before = Snapshot(navigator, queue);

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => navigator.PlayAsync(new PlaybackContext("Other", Songs(2), 1), _failingLoad, CancellationToken.None),
            "Failed play reports the error");

        await AssertUnchangedAsync(before, navigator, queue, tracks);
    }

    [TestMethod]
    public async Task FailedNextFromTheContextStepsOverTheBrokenTrack()
    {
        var tracks = Songs(4);
        var queue = new ListeningQueue();
        var navigator = await TwoTracksInAsync(tracks, queue);
        var current = navigator.Current;

        await Assert.ThrowsAsync<InvalidOperationException>(() => navigator.NextAsync(_failingLoad, CancellationToken.None), "Failed next reports the error");
        var loaded = new List<Track>();
        var played = await navigator.NextAsync(Record(loaded), CancellationToken.None);

        Assert.AreSame(tracks[1], current, "Two tracks in, the second is playing");
        Assert.IsTrue(played, "The next Next plays the track after the broken one");
        CollectionAssert.AreEqual(new[] { tracks[3] }, loaded, "The broken track is not retried");
        Assert.AreSame(tracks[1], await PeekPreviousAsync(navigator), "The broken track never enters history");
    }

    [TestMethod]
    public async Task FailedNextFromTheQueueDropsTheBrokenEntryAndKeepsTheTrackPlaying()
    {
        var (navigator, queue, _) = await StartedNavigatorAsync();
        var current = navigator.Current;
        var head = queue.Entries[0].Id;

        await Assert.ThrowsAsync<InvalidOperationException>(() => navigator.NextAsync(_failingLoad, CancellationToken.None), "Failed next reports the error");

        Assert.IsFalse(queue.Entries.Any(entry => entry.Id == head), "The broken queue entry is dropped so Next can move on");
        Assert.AreSame(current, navigator.Current, "Current is unchanged");
    }

    [TestMethod]
    public async Task ReplayingTheCurrentTrackDoesNotAddItToHistory()
    {
        var tracks = Songs(3);
        var navigator = new PlaybackNavigator(new ListeningQueue());
        await navigator.PlayAsync(new PlaybackContext(ContextName, tracks, 0), _noOp, CancellationToken.None);
        await navigator.PlayAsync(new PlaybackContext(ContextName, tracks, 1), _noOp, CancellationToken.None);

        await navigator.PlayAsync(new PlaybackContext(ContextName, tracks, 1), _noOp, CancellationToken.None);

        Assert.AreSame(tracks[0], await PeekPreviousAsync(navigator), "Previous goes to the song before, not the same song again");
    }

    [TestMethod]
    public async Task FailedPreviousLeavesStateUnchanged()
    {
        var (navigator, queue, tracks) = await StartedNavigatorAsync();
        var before = Snapshot(navigator, queue);

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => navigator.PreviousAsync(_failingLoad, CancellationToken.None),
            "Failed previous reports the error");

        await AssertUnchangedAsync(before, navigator, queue, tracks);
    }

    [TestMethod]
    public async Task FailedQueueEntryLeavesStateUnchanged()
    {
        var (navigator, queue, tracks) = await StartedNavigatorAsync();
        var before = Snapshot(navigator, queue);

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => navigator.PlayQueueEntryAsync(0, _failingLoad, CancellationToken.None),
            "Failed queue entry reports the error");

        await AssertUnchangedAsync(before, navigator, queue, tracks);
    }

    [TestMethod]
    public async Task CancellationAfterLoadDoesNotCommitAnyMove()
    {
        var (navigator, queue, tracks) = await StartedNavigatorAsync();
        var before = Snapshot(navigator, queue);
        var moves = new Func<Func<Track, CancellationToken, Task>, CancellationToken, Task>[]
        {
            (load, ct) => navigator.PlayAsync(new PlaybackContext("Other", Songs(2), 1), load, ct),
            (load, ct) => navigator.NextAsync(load, ct),
            (load, ct) => navigator.PreviousAsync(load, ct),
            (load, ct) => navigator.PlayQueueEntryAsync(0, load, ct),
        };

        foreach (var move in moves)
        {
            using var cancellation = new CancellationTokenSource();
            await Assert.ThrowsAsync<OperationCanceledException>(
                () => move(async (_, _) => await cancellation.CancelAsync(), cancellation.Token),
                "Cancellation after load is reported");

            await AssertUnchangedAsync(before, navigator, queue, tracks);
        }
    }

    [TestMethod]
    public async Task CancellationAfterLoadingFromTheContextDoesNotCommit()
    {
        var tracks = Songs(3);
        var queue = new ListeningQueue();
        var navigator = await TwoTracksInAsync(tracks, queue);
        var before = Snapshot(navigator, queue);
        using var cancellation = new CancellationTokenSource();

        await Assert.ThrowsAsync<OperationCanceledException>(
            () => navigator.NextAsync(async (_, _) => await cancellation.CancelAsync(), cancellation.Token),
            "Cancellation after load is reported");

        await AssertUnchangedAsync(before, navigator, queue, tracks);
    }

    [TestMethod]
    public async Task PreviousWalksBackThroughHistoryAndNextReplaysTheRightTrack()
    {
        var tracks = Songs(4);
        var navigator = new PlaybackNavigator(new ListeningQueue());
        await navigator.PlayAsync(new PlaybackContext(ContextName, tracks, 0), _noOp, CancellationToken.None);
        for (var step = 0; step < 3; step++)
            await navigator.NextAsync(_noOp, CancellationToken.None);

        Assert.IsTrue(await navigator.PreviousAsync(_noOp, CancellationToken.None), "Previous goes back one");
        Assert.AreSame(tracks[2], navigator.Current, "Previous plays the track before");
        Assert.AreEqual(2, navigator.Context!.Index, "Context steps back with history");
        Assert.IsTrue(await navigator.PreviousAsync(_noOp, CancellationToken.None), "Previous goes back again");
        Assert.AreSame(tracks[1], navigator.Current, "Previous walks further back");
        Assert.AreEqual(1, navigator.Context.Index, "Context steps back again");

        var loaded = new List<Track>();
        await navigator.NextAsync(Record(loaded), CancellationToken.None);

        Assert.AreSame(tracks[2], loaded.Single(), "Next after Previous replays the track after it");
    }

    [TestMethod]
    public async Task PreviousToAQueueTrackKeepsTheContextIndex()
    {
        var tracks = Songs(3);
        var queued = Song("q", "queue");
        var queue = new ListeningQueue();
        var navigator = new PlaybackNavigator(queue);
        await navigator.PlayAsync(new PlaybackContext(ContextName, tracks, 0), _noOp, CancellationToken.None);
        queue.Add(queued);
        await navigator.NextAsync(_noOp, CancellationToken.None);
        await navigator.NextAsync(_noOp, CancellationToken.None);

        Assert.IsTrue(await navigator.PreviousAsync(_noOp, CancellationToken.None), "Previous goes back to the queue track");
        Assert.AreSame(queued, navigator.Current, "Previous plays the queue track");
        Assert.AreEqual(1, navigator.Context!.Index, "Context stays put for a track outside it");

        var loaded = new List<Track>();
        await navigator.NextAsync(Record(loaded), CancellationToken.None);

        Assert.AreSame(tracks[2], loaded.Single(), "Next carries on after the context's track");
    }

    [TestMethod]
    public async Task PreviousOverAQueueTrackKeepsTheContextOnTheTrackThatWasPlaying()
    {
        var tracks = Songs(3);
        var queue = new ListeningQueue();
        var navigator = new PlaybackNavigator(queue);
        await navigator.PlayAsync(new PlaybackContext(ContextName, tracks, 0), _noOp, CancellationToken.None);
        queue.Add(Song("q", "queue"));
        await navigator.NextAsync(_noOp, CancellationToken.None);

        await navigator.PreviousAsync(_noOp, CancellationToken.None);

        Assert.AreSame(tracks[0], navigator.Current, "Previous plays the context track");
        Assert.AreEqual(0, navigator.Context!.Index, "Context index stays on the track that was playing");

        var loaded = new List<Track>();
        await navigator.NextAsync(Record(loaded), CancellationToken.None);

        Assert.AreSame(tracks[1], loaded.Single(), "Next plays the track after it");
    }

    [TestMethod]
    public async Task PreviousReturnsFalseWithNoHistory()
    {
        var navigator = new PlaybackNavigator(new ListeningQueue());
        await navigator.PlayAsync(new PlaybackContext(ContextName, Songs(2), 1), _noOp, CancellationToken.None);

        var wentBack = await navigator.PreviousAsync(_mustNotLoad, CancellationToken.None);

        Assert.IsFalse(wentBack, "Previous returns false without history");
        Assert.IsFalse(navigator.CanGoBack, "Nothing to go back to");
        Assert.AreEqual(1, navigator.Context!.Index, "Context is unchanged");
    }

    [TestMethod]
    public async Task HistoryIsCappedAtHistoryLimit()
    {
        const int Extra = 5;
        var tracks = Songs(PlaybackNavigator.HistoryLimit + Extra + 1);
        var navigator = new PlaybackNavigator(new ListeningQueue());
        await navigator.PlayAsync(new PlaybackContext(ContextName, tracks, 0), _noOp, CancellationToken.None);
        var forward = 0;
        while (await navigator.NextAsync(_noOp, CancellationToken.None))
            forward++;

        var back = 0;
        while (await navigator.PreviousAsync(_noOp, CancellationToken.None))
            back++;

        Assert.AreEqual(tracks.Length - 1, forward, "Next walks the whole context");
        Assert.AreEqual(PlaybackNavigator.HistoryLimit, back, "Previous goes back at most HistoryLimit tracks");
        Assert.AreSame(tracks[Extra], navigator.Current, "The oldest tracks were dropped");
    }

    [TestMethod]
    public async Task ResetClearsContextCurrentAndHistory()
    {
        var (navigator, _, _) = await StartedNavigatorAsync();

        navigator.Reset();

        Assert.IsNull(navigator.Context, "Reset clears the context");
        Assert.IsNull(navigator.Current, "Reset clears the current track");
        Assert.IsFalse(navigator.CanGoBack, "Reset clears history");
        Assert.IsFalse(await navigator.PreviousAsync(_mustNotLoad, CancellationToken.None), "Previous has nothing after reset");
    }

    /// <summary>A navigator two tracks into a four-track context, with one entry waiting in the queue.</summary>
    private static async Task<(PlaybackNavigator Navigator, ListeningQueue Queue, Track[] Tracks)> StartedNavigatorAsync()
    {
        var tracks = Songs(4);
        var queue = new ListeningQueue();
        var navigator = await TwoTracksInAsync(tracks, queue);
        queue.Add(Song("q", "queue"));

        return (navigator, queue, tracks);
    }

    /// <summary>A navigator that has played the first two of <paramref name="tracks"/>.</summary>
    private static async Task<PlaybackNavigator> TwoTracksInAsync(Track[] tracks, ListeningQueue queue)
    {
        var navigator = new PlaybackNavigator(queue);
        await navigator.PlayAsync(new PlaybackContext(ContextName, tracks, 0), _noOp, CancellationToken.None);
        await navigator.NextAsync(_noOp, CancellationToken.None);

        return navigator;
    }

    private static State Snapshot(PlaybackNavigator navigator, ListeningQueue queue) =>
        new(navigator.Current, navigator.Context, navigator.Context?.Index ?? -1, [.. queue.Entries.Select(e => e.Id)]);

    /// <summary>Checks Current, Context and the queue match <paramref name="before"/>, and that Previous still goes to the first track.</summary>
    private static async Task AssertUnchangedAsync(State before, PlaybackNavigator navigator, ListeningQueue queue, Track[] tracks)
    {
        Assert.AreSame(before.Current, navigator.Current, "Current is unchanged");
        Assert.AreSame(before.Context, navigator.Context, "Context is unchanged");
        Assert.AreEqual(before.Index, navigator.Context?.Index ?? -1, "Context index is unchanged");
        CollectionAssert.AreEqual(before.QueueIds, queue.Entries.Select(e => e.Id).ToArray(), "Queue is unchanged");
        Assert.AreSame(tracks[0], await PeekPreviousAsync(navigator), "History is unchanged");
    }

    /// <summary>Reads the track Previous would play, without changing anything (the load is canceled).</summary>
    private static async Task<Track?> PeekPreviousAsync(PlaybackNavigator navigator)
    {
        Track? previous = null;
        await Assert.ThrowsAsync<OperationCanceledException>(
            () => navigator.PreviousAsync(
                (track, _) =>
                {
                    previous = track;

                    return Task.FromException(new OperationCanceledException());
                },
                CancellationToken.None),
            "Peeking never commits");

        return previous;
    }

    private static Track[] Songs(int count) => [.. Enumerable.Range(0, count).Select(i => Song(i, "artist"))];

    private static Func<Track, CancellationToken, Task> Record(List<Track> loaded) =>
        (track, _) =>
        {
            loaded.Add(track);

            return Task.CompletedTask;
        };

    private sealed record State(Track? Current, PlaybackContext? Context, int Index, Guid[] QueueIds);
}
