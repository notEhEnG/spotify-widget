using System;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace Cadence.Windows;

public partial class WidgetWindow
{
    private static readonly string[] WavePalettes = ["Album", "Sunset", "Aurora", "Prism"];
    private Color CurrentAccent => Resources["CardAccentColor"] is Color color ? color : ArtworkPalette.DefaultAccent;

    private void BuildWaveColorChoices()
    {
        foreach (string palette in WavePalettes)
        {
            var swatch = new Border
            {
                Height = 6, Width = 30, CornerRadius = new CornerRadius(3),
                Margin = new Thickness(0, 1, 0, 4)
            };
            var content = new StackPanel();
            content.Children.Add(swatch);
            content.Children.Add(new TextBlock { Text = palette, FontSize = 11, HorizontalAlignment = HorizontalAlignment.Center });
            var button = new Button
            {
                Tag = palette, Content = content, Padding = new Thickness(2, 5, 2, 4),
                Style = (Style)FindResource("SettingsChoiceButton")
            };
            AutomationProperties.SetName(button, "Wave colors, " + palette);
            button.Click += (_, _) => SetWaveColors(palette);
            WaveColorChoices.Children.Add(button);
        }
    }

    private void ShowWaveColorMenu()
    {
        var options = WavePalettes.Select(palette =>
            new Option(palette, "", () => SetWaveColors(palette), _settings.WaveColors == palette,
                Swatch: WavePaletteBrush(palette, CurrentAccent))).ToArray();
        ShowOptions("Wave colors", [[new("Back", "\uE72B", ShowMainOptions, Close: false)], options]);
    }

    private void SetWaveColors(string palette)
    {
        _settings = _settings with { WaveColors = palette };
        UpdateWaveColors();
        ScheduleSave();
    }

    private void UpdateWaveColors()
    {
        var accent = CurrentAccent;
        var palette = _settings.WaveColors;
        var front = WavePaletteBrush(palette, accent);
        var accentBrush = (Brush)Resources["CardAccentBrush"];
        PlaybackWave.Fill = front;
        WaveBackLayer.Fill = palette == "Album" ? accentBrush : front;
        Resources["PlayedTrackBrush"] = WaveEnabled && palette != "Album" ? front : accentBrush;

        foreach (Button button in WaveColorChoices.Children)
        {
            var name = (string)button.Tag;
            var swatch = (Border)((StackPanel)button.Content).Children[0];
            swatch.Background = WavePaletteBrush(name, accent);
            UpdateSettingsChoice(button, name == palette);
        }
    }

    private static LinearGradientBrush WavePaletteBrush(string palette, Color accent)
    {
        // Brighten the gradient stops for use on a narrow timeline over dark or shaded artwork.
        var colors = palette switch
        {
            "Sunset" => new[] { Color.FromRgb(255, 218, 138), Color.FromRgb(255, 142, 115), Color.FromRgb(255, 122, 173) },
            "Aurora" => new[] { Color.FromRgb(126, 244, 183), Color.FromRgb(105, 224, 247), Color.FromRgb(178, 151, 255) },
            "Prism" => new[] { Color.FromRgb(179, 152, 255), Color.FromRgb(244, 128, 223), Color.FromRgb(255, 195, 170) },
            _ => new[] { ArtworkPalette.Blend(accent, Colors.White, 0.55), accent }
        };
        var gradient = new LinearGradientBrush { EndPoint = palette == "Album" ? new Point(0, 1) : new Point(1, 0) };
        gradient.StartPoint = new Point(0, 0);
        for (int i = 0; i < colors.Length; i++)
            gradient.GradientStops.Add(new GradientStop(colors[i], (double)i / (colors.Length - 1)));
        gradient.Freeze();
        return gradient;
    }
}
