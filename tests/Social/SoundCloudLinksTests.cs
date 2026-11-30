using Cadenza.Core.Services.Social;

namespace Cadenza.UnitTests.Social;

[TestClass]
public sealed class SoundCloudLinksTests
{
    private const string NightDrive = "https://soundcloud.com/neon-owls/night-drive";

    [TestMethod]
    [DataRow("https://soundcloud.com/neon-owls/night-drive")]
    [DataRow("http://www.soundcloud.com/Neon-Owls/Night-Drive")]
    [DataRow("https://m.soundcloud.com/neon-owls/night-drive?utm_source=clipboard#t=0:30")]
    [DataRow("soundcloud.com/neon-owls/night-drive/")]
    [DataRow("  https://soundcloud.com/neon-owls/night-drive/recommended  ")]
    public void TrackLinksAreTidied(string link) =>
        Assert.AreEqual(NightDrive, SoundCloudLinks.Normalize(link));

    [TestMethod]
    public void PrivateTrackLinksKeepTheirSecretToken() =>
        Assert.AreEqual(NightDrive + "/s-AbC123", SoundCloudLinks.Normalize("https://soundcloud.com/Neon-Owls/night-drive/s-AbC123?si=1"));

    [TestMethod]
    public void ShortLinksAreKept() =>
        Assert.AreEqual("https://on.soundcloud.com/AbC123", SoundCloudLinks.Normalize("https://on.soundcloud.com/AbC123?x=1"));

    [TestMethod]
    [DataRow("")]
    [DataRow("night drive")]
    [DataRow("https://soundcloud.com/neon-owls")]
    [DataRow("https://soundcloud.com/neon-owls/sets/summer")]
    [DataRow("https://soundcloud.com/neon-owls/likes")]
    [DataRow("https://soundcloud.com/discover/sets")]
    [DataRow("https://soundcloud.com.evil.example/neon-owls/night-drive")]
    [DataRow("https://evil.example/soundcloud.com/neon-owls/night-drive")]
    [DataRow("ftp://soundcloud.com/neon-owls/night-drive")]
    [DataRow("https://user@soundcloud.com/neon-owls/night-drive")]
    [DataRow("https://soundcloud.com:8443/neon-owls/night-drive")]
    public void OtherLinksAreRefused(string link) =>
        Assert.IsNull(SoundCloudLinks.Normalize(link));

    [TestMethod]
    public void OnlyTidyLinksCountAsNormalized()
    {
        Assert.IsTrue(SoundCloudLinks.IsNormalized(NightDrive), "A tidy link counts");
        Assert.IsFalse(SoundCloudLinks.IsNormalized(NightDrive + "?si=1"), "A link with a query doesn't");
    }

    [TestMethod]
    public void TheSlugIsTheTrackPart()
    {
        Assert.AreEqual("night-drive", SoundCloudLinks.Slug(NightDrive), "The slug is the track part");
        Assert.AreEqual("", SoundCloudLinks.Slug("https://on.soundcloud.com/AbC123"), "Short links have no slug");
    }
}
