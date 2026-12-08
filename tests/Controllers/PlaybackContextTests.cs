using Cadenza.Core.Models;
using static Cadenza.UnitTests.Fixtures.TestData;

namespace Cadenza.UnitTests.Controllers;

[TestClass]
public sealed class PlaybackContextTests
{
    private const string ContextName = "Liked songs";

    [TestMethod]
    public void StartingAtFindsTheTrackByReference()
    {
        var tracks = Songs(3);

        var context = PlaybackContext.StartingAt(ContextName, tracks, tracks[1]);

        Assert.AreEqual(1, context.Index, "Starts at the track's position");
        Assert.AreSame(tracks[1], context.Current, "Current is the given track");
        Assert.HasCount(3, context.Tracks, "Keeps the whole list");
        Assert.AreEqual(ContextName, context.Name, "Keeps the name");
    }

    [TestMethod]
    public void StartingAtPicksTheExactOccurrenceAmongEqualTracks()
    {
        var tracks = new[] { Song("same", "a"), Song("same", "a") };

        var context = PlaybackContext.StartingAt(ContextName, tracks, tracks[1]);

        Assert.AreEqual(1, context.Index, "Matches by reference, not by value");
    }

    [TestMethod]
    public void StartingAtFallsBackToAOneTrackContext()
    {
        var tracks = Songs(3);
        var stranger = Song("elsewhere", "b");

        var context = PlaybackContext.StartingAt(ContextName, tracks, stranger);

        Assert.HasCount(1, context.Tracks, "Only the given track");
        Assert.AreSame(stranger, context.Current, "Current is the given track");
        Assert.IsFalse(context.HasNext, "Nothing follows it");
    }

    [TestMethod]
    public void StartingAtFallsBackWhenTheTrackIsBeyondCapacity()
    {
        var tracks = Songs(PlaybackContext.Capacity + 1);

        var context = PlaybackContext.StartingAt(ContextName, tracks, tracks[^1]);

        Assert.HasCount(1, context.Tracks, "A track past the kept range becomes a one-track context");
    }

    [TestMethod]
    public void ConstructorKeepsOnlyCapacityTracks()
    {
        var tracks = Songs(PlaybackContext.Capacity + 10);

        var context = new PlaybackContext(ContextName, tracks, PlaybackContext.Capacity - 1);

        Assert.HasCount(PlaybackContext.Capacity, context.Tracks, "Caps at Capacity");
        Assert.IsFalse(context.HasNext, "The last kept track has nothing after it");
    }

    [TestMethod]
    public void ConstructorRejectsAnIndexOutsideTheKeptTracks()
    {
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => new PlaybackContext(ContextName, Songs(2), -1), "Negative index");
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => new PlaybackContext(ContextName, Songs(2), 2), "Index past the end");
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => new PlaybackContext(ContextName, [], 0), "Empty list");
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(
            () => new PlaybackContext(ContextName, Songs(PlaybackContext.Capacity + 1), PlaybackContext.Capacity),
            "Index past Capacity");
    }

    [TestMethod]
    public void ConstructorCopiesTheList()
    {
        var tracks = new List<Track>(Songs(2));

        var context = new PlaybackContext(ContextName, tracks, 0);
        tracks.Clear();

        Assert.HasCount(2, context.Tracks, "Later changes to the source don't move playback");
    }

    [TestMethod]
    public void AdvanceStopsAtTheEnd()
    {
        var tracks = Songs(2);
        var context = new PlaybackContext(ContextName, tracks, 0);

        Assert.AreSame(tracks[1], context.PeekNext, "PeekNext is the following track");
        context.Advance();
        context.Advance();

        Assert.AreEqual(1, context.Index, "Advance never goes past the end");
        Assert.IsNull(context.PeekNext, "Nothing after the last track");
    }

    [TestMethod]
    public void StepBackToMovesOnlyForThePreviousTrack()
    {
        var tracks = Songs(3);
        var context = new PlaybackContext(ContextName, tracks, 2);

        context.StepBackTo(tracks[0]);
        Assert.AreEqual(2, context.Index, "A track that isn't the one before doesn't move the context");
        context.StepBackTo(Song("1", "artist"));
        Assert.AreEqual(2, context.Index, "An equal but different track doesn't move the context");
        context.StepBackTo(tracks[1]);
        Assert.AreEqual(1, context.Index, "The track before steps back one");
        context.StepBackTo(tracks[0]);
        context.StepBackTo(tracks[0]);

        Assert.AreEqual(0, context.Index, "Never steps before the start");
    }

    private static Track[] Songs(int count) => [.. Enumerable.Range(0, count).Select(i => Song(i, "artist"))];
}
