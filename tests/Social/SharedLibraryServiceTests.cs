using Cadenza.Core.Exceptions;
using Cadenza.Core.Interfaces;
using Cadenza.Core.Models;
using Cadenza.Core.Models.Social;
using Cadenza.Core.Services.Social;
using Cadenza.UnitTests.Fixtures;
using Moq;

namespace Cadenza.UnitTests.Social;

[TestClass]
public sealed class SharedLibraryServiceTests
{
    private DirectoryInfo _folder = null!;

    [TestInitialize]
    public void CreateFolder() => _folder = Directory.CreateTempSubdirectory("cadenza-shared-library-");

    [TestCleanup]
    public void DeleteFolder() => _folder.Delete(recursive: true);

    [TestMethod]
    public async Task UploadsMusicAndSkipsFilesThatArentMusic()
    {
        var song = Write("Neon Owls - Night Drive.mp3", MusicSamples.Mp3("Night Drive", "Neon Owls"));
        var notes = Write("notes.mp3", "just text"u8.ToArray());
        var client = new Mock<ISocialClient>();
        client.Setup(c => c.UploadMusicAsync(song, It.Is<UploadMetadata>(m => m.Title == "Night Drive"), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new LibraryTrack("abc", "Night Drive", "Neon Owls", "", 26_122, "mp3", "owner"));
        var progress = new List<string>();

        var summary = await CreateService().UploadAsync(client.Object, [song, notes], MusicOrigin.Upload, new SyncProgress(progress), CancellationToken.None);

        Assert.AreEqual(1, summary.Added);
        Assert.HasCount(1, summary.Skipped);
        StringAssert.Contains(summary.Skipped[0], "notes.mp3");
        Assert.HasCount(2, progress);
    }

    [TestMethod]
    public async Task ServerRefusalsSkipTheFileButSignOutStopsTheUpload()
    {
        var first = Write("a.mp3", MusicSamples.Mp3("A", "Band"));
        var second = Write("b.mp3", MusicSamples.Mp3("B", "Band"));
        var client = new Mock<ISocialClient>();
        client.Setup(c => c.UploadMusicAsync(first, It.IsAny<UploadMetadata>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new SocialException(413, "Too big"));
        client.Setup(c => c.UploadMusicAsync(second, It.IsAny<UploadMetadata>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new SocialException(401, "Signed out"));

        await Assert.ThrowsExactlyAsync<SocialException>(() => CreateService().UploadAsync(client.Object, [first, second], MusicOrigin.Upload, null, CancellationToken.None));
    }

    [TestMethod]
    public async Task SearchResultsRememberTheirFormatForPlayback()
    {
        var client = new Mock<ISocialClient>();
        client.Setup(c => c.SearchMusicAsync("glass", It.IsAny<CancellationToken>()))
            .ReturnsAsync([new LibraryTrack("flac1", "Glass", "Ice Choir", "", 10_000, "flac", "owner")]);
        client.Setup(c => c.DownloadMusicAsync("flac1", It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Callback<string, string, CancellationToken>((_, destination, _) => File.WriteAllBytes(destination, [1, 2, 3]))
            .Returns(Task.CompletedTask);
        var service = CreateService();

        var found = await service.SearchAsync(client.Object, "glass", CancellationToken.None);
        var path = await service.GetPlayableFileAsync(client.Object, found[0], CancellationToken.None);

        Assert.AreEqual(MusicSource.Library, found[0].Source);
        Assert.EndsWith(".flac", path);
    }

    [TestMethod]
    public async Task ASoundCloudBatchLabelsEverySongButTaggedLinksAreKept()
    {
        var plain = Write("a.mp3", MusicSamples.Mp3("A", "Band"));
        var tagged = Write("b.mp3", MusicSamples.Mp3("B", "Band", url: "https://soundcloud.com/band/b"));
        var sent = new List<UploadMetadata>();
        var client = UploadingClient(sent);

        await CreateService().UploadAsync(client.Object, [plain, tagged], MusicOrigin.SoundCloud, null, CancellationToken.None);

        Assert.IsTrue(sent[0] is { Origin: MusicOrigin.SoundCloud, SourceUrl: "" }, "A SoundCloud batch labels songs without a link");
        Assert.IsTrue(sent[1] is { Origin: MusicOrigin.SoundCloud, SourceUrl: "https://soundcloud.com/band/b" }, "A link in the tags is kept");
    }

    [TestMethod]
    public async Task TheHourlyLimitStopsTheBatchAndCountsWhatWasntTried()
    {
        var paths = Enumerable.Range(0, 4).Select(i => Write($"{i}.mp3", MusicSamples.Mp3($"Song {i}", "Band"))).ToArray();
        var client = new Mock<ISocialClient>();
        client.SetupSequence(c => c.UploadMusicAsync(It.IsAny<string>(), It.IsAny<UploadMetadata>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new LibraryTrack("1", "Song 0", "Band", "", 0, "mp3", "owner"))
            .ThrowsAsync(new SocialException(429, "Slow down"));

        var summary = await CreateService().UploadAsync(client.Object, paths, MusicOrigin.Upload, null, CancellationToken.None);

        Assert.AreEqual(1, summary.Added, "Songs before the limit are added");
        Assert.AreEqual(3, summary.NotTried, "The refused file and the rest are left for later");
        client.Verify(c => c.UploadMusicAsync(It.IsAny<string>(), It.IsAny<UploadMetadata>(), It.IsAny<CancellationToken>()), Times.Exactly(2));
    }

    [TestMethod]
    public void FolderImportsFindMusicOneLevelDownOnly()
    {
        Write("top.mp3", [1]);
        Write("cover.jpg", [1]);
        Directory.CreateDirectory(Path.Combine(_folder.FullName, "album", "disc 2"));
        Write(Path.Combine("album", "track.WAV"), [1]);
        Write(Path.Combine("album", "disc 2", "deep.flac"), [1]);

        var found = SharedLibraryService.FindMusicFiles(_folder.FullName).Select(path => Path.GetRelativePath(_folder.FullName, path)).ToArray();

        CollectionAssert.AreEqual(new[] { Path.Combine("album", "track.WAV"), "top.mp3" }, found);
    }

    [TestMethod]
    public async Task ImportingAFolderUploadsItsMusic()
    {
        Write("a.mp3", MusicSamples.Mp3("A", "Band"));
        Write("b.wav", MusicSamples.Wav("B", "Band"));
        var sent = new List<UploadMetadata>();

        var summary = await CreateService().ImportFolderAsync(UploadingClient(sent).Object, _folder.FullName, MusicOrigin.Upload, null, CancellationToken.None);

        Assert.AreEqual(2, summary.Added);
        Assert.IsTrue(sent.Select(m => m.Title).SequenceEqual(["A", "B"]), "Both files are uploaded in order");
    }

    [TestMethod]
    public async Task SoundCloudFilesAreUploadedWithTheirTidyLink()
    {
        var song = Write("Night Drive.mp3", MusicSamples.Mp3("Night Drive", "Neon Owls"));
        var sent = new List<UploadMetadata>();

        await CreateService().UploadSoundCloudFileAsync(UploadingClient(sent).Object, song, "soundcloud.com/Neon-Owls/night-drive?si=1", CancellationToken.None);

        Assert.IsTrue(sent.Single() is { Origin: MusicOrigin.SoundCloud, SourceUrl: "https://soundcloud.com/neon-owls/night-drive" });
    }

    [TestMethod]
    public async Task SoundCloudFilesThatArentMusicAreRefused()
    {
        var notes = Write("notes.mp3", "text"u8.ToArray());

        var error = await Assert.ThrowsExactlyAsync<SocialException>(() =>
            CreateService().UploadSoundCloudFileAsync(new Mock<ISocialClient>().Object, notes, "https://soundcloud.com/a/b", CancellationToken.None));

        Assert.AreEqual(415, error.StatusCode);
    }

    private static Mock<ISocialClient> UploadingClient(List<UploadMetadata> sent)
    {
        var client = new Mock<ISocialClient>();
        client.Setup(c => c.UploadMusicAsync(It.IsAny<string>(), It.IsAny<UploadMetadata>(), It.IsAny<CancellationToken>()))
            .Callback<string, UploadMetadata, CancellationToken>((_, metadata, _) => sent.Add(metadata))
            .ReturnsAsync((string _, UploadMetadata m, CancellationToken _) =>
                new LibraryTrack(Guid.NewGuid().ToString("N"), m.Title, m.Artist, m.Album, m.DurationMs, "mp3", "owner", m.Origin, m.SourceUrl));

        return client;
    }

    private SharedLibraryService CreateService() => new(Path.Combine(_folder.FullName, "cache"));

    private string Write(string name, byte[] bytes)
    {
        var path = Path.Combine(_folder.FullName, name);
        File.WriteAllBytes(path, bytes);

        return path;
    }

    /// <summary>Reports synchronously (<see cref="Progress{T}"/> posts to a context, which tests don't have).</summary>
    private sealed class SyncProgress : IProgress<string>
    {
        private readonly List<string> _items;

        public SyncProgress(List<string> items)
        {
            _items = items;
        }

        public void Report(string value) => _items.Add(value);
    }
}
