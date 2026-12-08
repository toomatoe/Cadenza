using Cadenza.Core.Services.Spotify;

namespace Cadenza.UnitTests.Spotify;

[TestClass]
public sealed class SpotifyClientIdTests
{
    [TestMethod]
    [DataRow(null)]
    [DataRow("")]
    [DataRow("   ")]
    public void NoOwnClientIdUsesCadenzasApp(string? own)
    {
        Assert.AreEqual(SpotifyAuth.DefaultClientId, SpotifyAuth.EffectiveClientId(own), "Without an own Client ID, Cadenza's app is used");
    }

    [TestMethod]
    public void AnOwnClientIdIsUsedTrimmed()
    {
        var own = "0123456789abcdef0123456789abcdef";

        Assert.AreEqual(own, SpotifyAuth.EffectiveClientId($"  {own} "), "An own Client ID replaces Cadenza's");
    }

    [TestMethod]
    public void AnInvalidOwnClientIdIsRejected()
    {
        Assert.ThrowsExactly<ArgumentException>(() => SpotifyAuth.EffectiveClientId("not-a-client-id"));
    }

    [TestMethod]
    public void CadenzasClientIdIsValid()
    {
        Assert.AreEqual(SpotifyAuth.DefaultClientId, SpotifyAuth.ValidateClientId(SpotifyAuth.DefaultClientId), "The built-in ID passes validation");
    }
}
