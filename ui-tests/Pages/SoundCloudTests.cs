using System.Windows.Automation;
using Cadenza.UI.Tests.Infrastructure;

namespace Cadenza.UI.Tests.Pages;

[TestClass]
public sealed class SoundCloudTests : UiTestBase
{
    [TestMethod]
    public void SoundCloudOffersBothImportActionsAndKeepsLibraryImportsAvailable()
    {
        App.Navigate("SoundCloud", "SoundCloud");

        Assert.IsNotNull(App.ByName("Add from SoundCloud links", ControlType.Button));
        Assert.IsNotNull(App.ByName("Import SoundCloud downloads", ControlType.Button));

        App.Navigate("Library", "Your library");
        Assert.IsNotNull(App.ByName("Add songs to the shared library", ControlType.Button));
    }
}
