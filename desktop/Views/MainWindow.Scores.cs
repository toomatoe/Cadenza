using System.Globalization;
using Cadenza.Core.Models;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace Cadenza.Desktop.Views;

/// <summary>
/// Optional 1–10 song scores. The player bar's score button shows the playing song's score; Cadenza never
/// asks for one and nothing waits on it.
/// </summary>
public sealed partial class MainWindow
{
    private const string NoScoreLabel = "☆";

    private void InitializeScores()
    {
        for (var score = SavedSong.MinScore; score <= SavedSong.MaxScore; score++)
        {
            var label = score.ToString(CultureInfo.CurrentCulture);
            var choice = new Button
            {
                Content = label,
                Tag = score,
                Width = 46,
                Height = 36,
                Padding = new Thickness(0),
                CornerRadius = new CornerRadius(18)
            };
            AutomationProperties.SetName(choice, $"Score {label} out of {SavedSong.MaxScore}");
            choice.Click += ScoreChoice_Click;
            ScoreChoices.Children.Add(choice);
        }

        RefreshScore();
    }

    private void ScoreChoice_Click(object sender, RoutedEventArgs e)
    {
        if (_playingTrack is null || ((Button)sender).Tag is not int score)
            return;

        _songs.SetScore(_playingTrack, score);
        ScoreFlyout.Hide();
        RefreshScore();
    }

    private void ClearScore_Click(object sender, RoutedEventArgs e)
    {
        if (_playingTrack is not null)
            _songs.SetScore(_playingTrack, null);

        ScoreFlyout.Hide();
        RefreshScore();
    }

    /// <summary>Shows the playing song's score on the button and highlights it in the flyout.</summary>
    private void RefreshScore()
    {
        var score = _playingTrack is null ? null : _songs.ScoreOf(_playingTrack.Id);
        ScoreButton.IsEnabled = _playingTrack is not null;
        ScoreLabel.Text = score?.ToString(CultureInfo.CurrentCulture) ?? NoScoreLabel;
        ScoreButton.Foreground = AppearanceBrush(score is null ? "MutedText" : "Accent");
        AutomationProperties.SetName(ScoreButton, score is null
            ? "Score current track"
            : $"Current track scored {score} out of {SavedSong.MaxScore}. Change score");
        ClearScoreButton.IsEnabled = score is not null;
        foreach (var child in ScoreChoices.Children)
        {
            if (child is Button { Tag: int value } choice)
                choice.Style = value == score ? (Style)Application.Current.Resources["AccentButtonStyle"] : null;
        }
    }
}
