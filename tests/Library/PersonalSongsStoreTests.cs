using Cadenza.Core.Models;
using Cadenza.Core.Services.Library;

namespace Cadenza.UnitTests.Library;

[TestClass]
public sealed class PersonalSongsStoreTests
{
    private readonly ManualClock _clock = new();
    private string _directory = "";

    [TestInitialize]
    public void CreateDirectory()
    {
        _directory = Path.Combine(Path.GetTempPath(), "cadenza-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_directory);
    }

    [TestCleanup]
    public void DeleteDirectory()
    {
        if (Directory.Exists(_directory))
            Directory.Delete(_directory, recursive: true);
    }

    private string FilePath => Path.Combine(_directory, "personal-songs.json");

    [TestMethod]
    public void LikedSongsAreNewestFirst()
    {
        var store = new PersonalSongsStore(path: null, _clock);

        Like(store, "a");
        Like(store, "b");
        Like(store, "c");

        Assert.AreEqual("c,b,a", LikedIds(store), "Liked songs are newest first");
        Assert.IsTrue(store.IsLiked("b"), "Liked songs report as liked");
    }

    [TestMethod]
    public void TogglingTwiceUnlikesAndRemovesAnUnscoredSong()
    {
        var store = new PersonalSongsStore(path: null, _clock);

        var likedFirst = store.ToggleLike(Song("a"));
        var likedSecond = store.ToggleLike(Song("a"));

        Assert.IsTrue(likedFirst, "The first toggle likes the song");
        Assert.IsFalse(likedSecond, "The second toggle unlikes the song");
        Assert.IsEmpty(store.Liked, "An unliked song leaves Liked");
        Assert.IsEmpty(store.All, "An unliked song without a score is removed");
    }

    [TestMethod]
    public void UnlikingKeepsTheScore()
    {
        var store = new PersonalSongsStore(path: null, _clock);
        store.ToggleLike(Song("a"));
        store.SetScore(Song("a"), 7);

        store.ToggleLike(Song("a"));

        Assert.IsFalse(store.IsLiked("a"), "The song is unliked");
        Assert.AreEqual(7, store.ScoreOf("a"), "Unliking keeps the score");
        Assert.HasCount(1, store.All, "A scored song stays after unliking");
    }

    [TestMethod]
    public void ReLikingMovesTheSongToTheTopAndRefreshesItsDetails()
    {
        var store = new PersonalSongsStore(path: null, _clock);
        Like(store, "a");
        Like(store, "b");
        store.ToggleLike(Song("a"));
        _clock.Advance();

        store.ToggleLike(Song("a", name: "Renamed"));

        Assert.AreEqual("a", store.Liked[0].Id, "A re-liked song is newest");
        Assert.AreEqual("Renamed", store.Liked[0].Name, "Re-liking refreshes the stored details");
    }

    [TestMethod]
    public void ScoresCanBeSetChangedAndCleared()
    {
        var store = new PersonalSongsStore(path: null, _clock);

        store.SetScore(Song("a"), SavedSong.MinScore);
        store.SetScore(Song("a", name: "Renamed"), SavedSong.MaxScore);

        Assert.AreEqual(SavedSong.MaxScore, store.ScoreOf("a"), "A score can be changed");
        Assert.AreEqual("Renamed", store.All[0].Name, "Re-scoring refreshes the stored details");
        Assert.IsFalse(store.IsLiked("a"), "Scoring doesn't like the song");

        store.SetScore(Song("a"), null);

        Assert.IsNull(store.ScoreOf("a"), "A score can be cleared");
        Assert.IsEmpty(store.All, "Clearing the score of an unliked song removes it");
    }

    [TestMethod]
    public void ClearingTheScoreOfALikedSongKeepsTheLike()
    {
        var store = new PersonalSongsStore(path: null, _clock);
        store.ToggleLike(Song("a"));
        store.SetScore(Song("a"), 4);

        store.SetScore(Song("a"), null);

        Assert.IsNull(store.ScoreOf("a"), "The score is cleared");
        Assert.IsTrue(store.IsLiked("a"), "The like stays");
    }

    [TestMethod]
    public void ScoresOutsideTheRangeAreRejected()
    {
        var store = new PersonalSongsStore(path: null, _clock);

        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => store.SetScore(Song("a"), SavedSong.MinScore - 1));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => store.SetScore(Song("a"), SavedSong.MaxScore + 1));
        Assert.IsEmpty(store.All, "A rejected score changes nothing");
    }

    [TestMethod]
    public void TheStoreIsBoundedAndDropsUnlikedSongsFirst()
    {
        var store = new PersonalSongsStore(path: null, _clock);
        store.SetScore(Song("scored-old"), 5);
        _clock.Advance();
        for (var i = 0; i < PersonalSongsStore.MaxSongs; i++)
            Like(store, $"t{i}");

        Assert.HasCount(PersonalSongsStore.MaxSongs, store.All, "The store is bounded");
        Assert.IsNull(store.ScoreOf("scored-old"), "A scored, unliked song is dropped before liked ones");

        store.ToggleLike(Song("newest"));

        Assert.HasCount(PersonalSongsStore.MaxSongs, store.All, "The store stays bounded");
        Assert.IsFalse(store.IsLiked("t0"), "The oldest liked song is dropped when no unliked one is left");
        Assert.IsTrue(store.IsLiked("newest"), "The new song is kept");
    }

    [TestMethod]
    public async Task SongsRoundTripThroughTheFile()
    {
        var store = new PersonalSongsStore(FilePath, _clock);
        store.ToggleLike(Song("spotify"));
        _clock.Advance();
        var librarySong = Song("library", source: MusicSource.Library, origin: MusicOrigin.SoundCloud);
        store.ToggleLike(librarySong);
        store.SetScore(librarySong, 9);
        store.SetScore(Song("scored"), 3);

        await store.FlushAsync();
        var reloaded = new PersonalSongsStore(FilePath, _clock);

        Assert.AreEqual("library,spotify", LikedIds(reloaded), "Likes and their order are read back");
        Assert.AreEqual(9, reloaded.ScoreOf("library"), "Scores are read back");
        Assert.AreEqual(3, reloaded.ScoreOf("scored"), "Score-only songs are read back");
        Assert.AreEqual(MusicSource.Library, reloaded.Liked[0].Source, "A library song keeps its source");
        Assert.AreEqual(MusicOrigin.SoundCloud, reloaded.Liked[0].Origin, "A library song keeps its origin");
        Assert.AreEqual("Song library", reloaded.Liked[0].Name, "Track details are read back");
    }

    [TestMethod]
    public void ACorruptFileStartsEmpty()
    {
        File.WriteAllText(FilePath, "{ not json");

        var store = new PersonalSongsStore(FilePath, _clock);

        Assert.IsEmpty(store.All, "A corrupt file starts empty");
        Assert.IsFalse(File.Exists(FilePath), "The unreadable file is moved out of the way");
        Assert.HasCount(1, Directory.GetFiles(_directory, "personal-songs.json.unreadable-*"), "The unreadable file is kept for recovery");
    }

    [TestMethod]
    public void UnchangedLikedSongsKeepTheSameTrackObjects()
    {
        var store = new PersonalSongsStore(path: null, _clock);
        Like(store, "a");
        Like(store, "b");
        var before = store.Liked;

        Like(store, "c");
        var after = store.Liked;

        Assert.AreSame(before[0], after[1], "Song b is the same object after another like");
        Assert.AreSame(before[1], after[2], "Song a is the same object after another like");
    }

    [TestMethod]
    public void AMissingFileStartsEmpty()
    {
        var store = new PersonalSongsStore(FilePath, _clock);

        Assert.IsEmpty(store.All, "A missing file starts empty");
    }

    [TestMethod]
    public async Task ClearEmptiesTheStoreAndDeletesTheFile()
    {
        var store = new PersonalSongsStore(FilePath, _clock);
        store.ToggleLike(Song("a"));
        await store.FlushAsync();
        Assert.IsTrue(File.Exists(FilePath), "Changes are written to the file");

        store.Clear();
        await store.FlushAsync();

        Assert.IsEmpty(store.All, "Clear empties the store");
        Assert.IsFalse(File.Exists(FilePath), "Clear deletes the file");
    }

    [TestMethod]
    public async Task ManyRapidChangesEndWithTheLastStateOnDisk()
    {
        var store = new PersonalSongsStore(FilePath, _clock);

        for (var i = 0; i < 500; i++)
        {
            store.ToggleLike(Song($"t{i % 7}"));
            store.SetScore(Song("scored"), (i % SavedSong.MaxScore) + 1);
        }

        await store.FlushAsync();
        var reloaded = new PersonalSongsStore(FilePath, _clock);

        // 500 toggles over 7 songs: t0–t2 are toggled 72 times (unliked), t3–t6 71 times (liked).
        Assert.AreEqual("t3,t4,t5,t6", string.Join(",", reloaded.Liked.Select(track => track.Id).Order(StringComparer.Ordinal)), "The last set of likes is on disk");
        Assert.AreEqual(store.ScoreOf("scored"), reloaded.ScoreOf("scored"), "The last score is on disk");
        Assert.IsFalse(File.Exists(FilePath + ".tmp"), "No temporary file is left behind");
    }

    private static string LikedIds(PersonalSongsStore store) => string.Join(",", store.Liked.Select(track => track.Id));

    private void Like(PersonalSongsStore store, string id)
    {
        store.ToggleLike(Song(id));
        _clock.Advance();
    }

    private static Track Song(
        string id,
        string? name = null,
        MusicSource source = MusicSource.Spotify,
        MusicOrigin origin = MusicOrigin.Upload) =>
        new(id, name ?? $"Song {id}", "Artist", "artist-1", "Album", 180_000, "", false, source: source, origin: origin);

    private sealed class ManualClock : TimeProvider
    {
        private DateTimeOffset _now = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

        public void Advance() => _now = _now.AddMinutes(1);

        public override DateTimeOffset GetUtcNow() => _now;
    }
}
