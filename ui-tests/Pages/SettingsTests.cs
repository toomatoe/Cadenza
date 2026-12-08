using System.Windows.Automation;
using Cadenza.UI.Tests.Infrastructure;

namespace Cadenza.UI.Tests.Pages;

/// <summary>Reads the Settings page without changing anything.</summary>
[TestClass]
public sealed class SettingsTests : UiTestBase
{
    private static readonly string[] _animals = ["Cat", "Fox", "Frog", "Bunny", "Chick", "Axolotl", "Panda"];

    [TestInitialize]
    public void OpenSettings() => App.Navigate("Settings", "Settings");

    [TestMethod]
    public void SettingsOffersOnDemandUpdates()
    {
        Assert.IsNotNull(App.ById("AppVersionLabel"));
        Assert.IsNotNull(App.ById("CheckUpdateButton"));
        Assert.IsNotNull(App.ById("PreviewUpdates"));
    }

    [TestMethod]
    public void SettingsShowsTheProfileEditor()
    {
        App.WaitUntil(() => App.Names().Contains("Profile"), "the Profile card");
        Assert.IsNotNull(App.ById("SpeciesBox"));
    }

    [TestMethod]
    public void SpotifyConnectsWithoutADeveloperClientId()
    {
        Assert.IsNotNull(App.ById("ConnectButton"), "Connect Spotify is on the page");
        var ownApp = App.ById("OwnSpotifyAppExpander");
        var expand = (ExpandCollapsePattern)ownApp.GetCurrentPattern(ExpandCollapsePattern.Pattern);

        Assert.AreEqual(ExpandCollapseState.Collapsed, expand.Current.ExpandCollapseState, "Own developer app settings are tucked away by default");
    }

    [TestMethod]
    public void RadioWhenAListEndsIsOnByDefault()
    {
        var radio = App.ById("AutoplayRadioSwitch");
        var toggle = (TogglePattern)radio.GetCurrentPattern(TogglePattern.Pattern);

        Assert.AreEqual(ToggleState.On, toggle.Current.ToggleState, "Similar-song radio is on unless turned off");
    }

    [TestMethod]
    public void CompanionListIncludesEveryAnimal()
    {
        var species = App.ById("SpeciesBox");
        var expand = (ExpandCollapsePattern)species.GetCurrentPattern(ExpandCollapsePattern.Pattern);
        expand.Expand();
        try
        {
            App.WaitUntil(() => species.FindAll(TreeScope.Descendants, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.ListItem)).Count > 0,
                "the companion list to open");
            var animals = species.FindAll(TreeScope.Descendants, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.ListItem))
                .Cast<AutomationElement>()
                .Select(item => item.Current.Name)
                .ToArray();

            CollectionAssert.IsSubsetOf(_animals, animals);
        }
        finally
        {
            expand.Collapse();
        }
    }
}
