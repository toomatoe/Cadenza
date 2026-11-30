using Cadenza.Core.Models.Social;
using Microsoft.UI.Xaml;

namespace Cadenza.Desktop.Converters;

/// <summary>Small functions for <c>x:Bind</c> function bindings, so simple cases need no converter classes.</summary>
public static class BindingHelpers
{
    private const double DimmedOpacity = 0.5;

    /// <summary>Visible when <paramref name="value"/> is true.</summary>
    public static Visibility VisibleWhen(bool value) => value ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>Visible when <paramref name="value"/> is false.</summary>
    public static Visibility VisibleWhenFalse(bool value) => value ? Visibility.Collapsed : Visibility.Visible;

    /// <summary>Full opacity when enabled, dimmed otherwise.</summary>
    public static double OpacityFor(bool enabled) => enabled ? 1 : DimmedOpacity;

    /// <summary>Tooltip for a track's open-page button.</summary>
    public static string OpenPageLabel(bool soundCloud) => soundCloud ? "Open on SoundCloud" : "Open on Spotify";

    /// <summary>Accessible name for a track's open-page button.</summary>
    public static string OpenPageName(bool soundCloud) => soundCloud ? "Open track on SoundCloud" : "Open track on Spotify";

    /// <summary>A pasted SoundCloud link's status in the import panel.</summary>
    public static string ImportStateLabel(SoundCloudImportState state, string fileName) => state switch
    {
        SoundCloudImportState.Waiting => "Waiting for the download…",
        SoundCloudImportState.Uploading => $"Adding {fileName}…",
        SoundCloudImportState.Added => "Added",
        SoundCloudImportState.Failed => "Couldn't add it",
        _ => "No download arrived",
    };

    /// <summary>Tooltip with the file name and any reason.</summary>
    public static string ImportStateDetail(SoundCloudImportState state, string fileName, string detail) =>
        string.Join(" · ", new[] { ImportStateLabel(state, fileName), fileName, detail }.Where(part => part.Length > 0).Distinct());
}
