using Cadenza.Core.Exceptions;
using Cadenza.Core.Interfaces;
using Cadenza.Core.Models.Social;
using Cadenza.Core.Services.Social;
using Cadenza.UnitTests.Fixtures;
using Moq;

namespace Cadenza.UnitTests.Social;

/// <summary>The SoundCloud link import, with a temporary folder standing in for Downloads and a mocked library.</summary>
[TestClass]
public sealed class SoundCloudImportServiceTests
{
    private const string NightDrive = "https://soundcloud.com/neon-owls/night-drive";
    private const string Tide = "https://soundcloud.com/sea-fern/tide";
    private static readonly TimeSpan _shortWait = TimeSpan.FromSeconds(2);

    private readonly Mock<ISharedLibraryService> _library = new();
    private readonly List<(string Path, string Link)> _uploaded = [];
    private readonly List<string> _recycled = [];
    private DirectoryInfo _downloads = null!;

    public TestContext TestContext { get; set; } = null!;

    [TestInitialize]
    public void Setup()
    {
        _downloads = Directory.CreateTempSubdirectory("cadenza-downloads-");
        _library.Setup(l => l.UploadSoundCloudFileAsync(It.IsAny<ISocialClient>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Callback<ISocialClient, string, string, CancellationToken>((_, path, link, _) => _uploaded.Add((path, link)))
            .ReturnsAsync(new LibraryTrack("id", "t", "a", "", 0, "mp3", "owner"));
    }

    [TestCleanup]
    public void Cleanup() => _downloads.Delete(recursive: true);

    [TestMethod]
    public async Task DownloadsAreMatchedToTheirLinksByName()
    {
        // The second page's download lands first; names still match it to the right link.
        var opened = new List<string>();
        void Open(string link)
        {
            opened.Add(link);
            if (opened.Count == 2)
            {
                Download("Tide.mp3", MusicSamples.Mp3("Tide", "Sea Fern"));
                Download("Night Drive (1).mp3", MusicSamples.Mp3("Night Drive", "Neon Owls"));
            }
        }

        var results = await ImportAsync([NightDrive, Tide], Open);

        CollectionAssert.AreEqual(new[] { NightDrive, Tide }, opened, "Every page is opened");
        Assert.IsTrue(results.All(item => item.State == SoundCloudImportState.Added), "Both songs are added");
        Assert.AreEqual(Tide, _uploaded.Single(u => u.Path.EndsWith("Tide.mp3", StringComparison.Ordinal)).Link, "Tide.mp3 goes with the Tide link");
        Assert.AreEqual(NightDrive, _uploaded.Single(u => u.Path.EndsWith("Night Drive (1).mp3", StringComparison.Ordinal)).Link, "Night Drive (1).mp3 goes with the Night Drive link");
    }

    [TestMethod]
    public async Task FilesWithUnrelatedNamesGoToLinksInOrderAndNonMusicIsIgnored()
    {
        void Open(string link)
        {
            if (link != Tide)
                return;

            Download("readme.txt", "text"u8.ToArray());
            Download("not-really.mp3", "<html>"u8.ToArray());
            Download("ABC123.mp3", MusicSamples.Mp3("X", "Y"));
        }

        var results = await ImportAsync([NightDrive, Tide], Open);

        Assert.AreEqual(SoundCloudImportState.Added, results[0].State, "An unrelated name goes to the first waiting link");
        Assert.AreEqual("ABC123.mp3", results[0].FileName);
        Assert.AreEqual(SoundCloudImportState.NoDownload, results[1].State, "A link with no download is reported after the wait");
        Assert.HasCount(1, _uploaded, "Files that aren't music are ignored");
    }

    [TestMethod]
    public async Task ABrowserRenameToTheFinalNameCounts()
    {
        void Open(string link)
        {
            var partial = Path.Combine(_downloads.FullName, "night-drive.mp3.crdownload");
            File.WriteAllBytes(partial, MusicSamples.Mp3("Night Drive", "Neon Owls"));
            File.Move(partial, Path.Combine(_downloads.FullName, "night-drive.mp3"));
        }

        var results = await ImportAsync([NightDrive], Open);

        Assert.AreEqual(SoundCloudImportState.Added, results[0].State);
    }

    [TestMethod]
    public async Task AddedDownloadsCanBeMovedToTheRecycleBin()
    {
        var results = await ImportAsync([NightDrive], _ => Download("Night Drive.mp3", MusicSamples.Mp3("Night Drive", "Neon Owls")), removeAfterAdding: true);

        Assert.AreEqual(SoundCloudImportState.Added, results[0].State);
        Assert.HasCount(1, _recycled, "The download is recycled after it's added");
    }

    [TestMethod]
    public async Task ServerRefusalsMarkTheLinkFailed()
    {
        _library.Setup(l => l.UploadSoundCloudFileAsync(It.IsAny<ISocialClient>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new SocialException(413, "Too big"));

        var results = await ImportAsync([NightDrive], _ => Download("Night Drive.mp3", MusicSamples.Mp3("Night Drive", "Neon Owls")));

        Assert.IsTrue(results[0] is { State: SoundCloudImportState.Failed, Detail: "Too big" });
    }

    [TestMethod]
    public async Task LinksThatArentSoundCloudTracksAreRefusedBeforeAnythingOpens()
    {
        var opened = 0;

        await Assert.ThrowsExactlyAsync<ArgumentException>(() => ImportAsync(["https://example.com/a", "night drive"], _ => opened++));

        Assert.AreEqual(0, opened);
    }

    [TestMethod]
    public void MatchingPrefersNamesAndFallsBackToOrder()
    {
        SoundCloudImportItem[] items =
        [
            new(NightDrive, SoundCloudImportState.Added),
            new(Tide, SoundCloudImportState.Waiting),
            new("https://soundcloud.com/x/glass-house", SoundCloudImportState.Waiting),
        ];

        Assert.AreEqual(2, SoundCloudImportService.Match(items, "Glass House (2)"), "Names match without punctuation or copy numbers");
        Assert.AreEqual(1, SoundCloudImportService.Match(items, "track_0042"), "Unrelated names take the first waiting link");
        Assert.AreEqual(1, SoundCloudImportService.Match(items, "Night Drive"), "Links that are done aren't matched again");
    }

    private void Download(string name, byte[] bytes) => File.WriteAllBytes(Path.Combine(_downloads.FullName, name), bytes);

    private Task<IReadOnlyList<SoundCloudImportItem>> ImportAsync(string[] links, Action<string> open, bool removeAfterAdding = false)
    {
        var service = new SoundCloudImportService(_library.Object, _recycled.Add);
        var options = new SoundCloudImportOptions(_downloads.FullName, removeAfterAdding, _shortWait);

        return service.ImportAsync(new Mock<ISocialClient>().Object, links, options, open, null, TestContext.CancellationTokenSource.Token);
    }
}
