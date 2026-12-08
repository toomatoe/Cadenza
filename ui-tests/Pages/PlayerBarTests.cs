using System.Windows.Automation;
using Cadenza.UI.Tests.Infrastructure;

namespace Cadenza.UI.Tests.Pages;

[TestClass]
public sealed class PlayerBarTests : UiTestBase
{
    [TestMethod]
    public void PlayerBarHasOnePlayPauseButtonBetweenPreviousAndNext()
    {
        var names = App.Names();

        Assert.IsTrue(App.Exists("PreviousButton"), "Previous button");
        Assert.IsTrue(App.Exists("PlayPauseButton"), "Play/pause button");
        Assert.IsTrue(App.Exists("NextButton"), "Next button");
        Assert.DoesNotContain("Stop", names, "There is no separate Stop button");
    }

    [TestMethod]
    public void ScoreButtonIsOfferedButNotRequired()
    {
        var score = App.ById("ScoreButton");

        Assert.AreEqual("Score current track", score.Current.Name);
        Assert.IsFalse(score.Current.IsEnabled, "Nothing is playing, so there's nothing to score yet");
    }

    [TestMethod]
    public void LikedSongsCardOpensTheLikedSongsPage()
    {
        App.Navigate("Library", "Your library");
        var card = App.ByName("Open Liked songs", ControlType.Button);

        CadenzaApp.Click(card);
        try
        {
            App.WaitUntil(() => App.PageTitle == "In the collection", "the Liked songs page");

            Assert.AreEqual("Liked songs", App.ById("PlaylistHeroTitle").Current.Name);
        }
        finally
        {
            App.Navigate("Library", "Your library");
        }
    }
}
