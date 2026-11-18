using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Windows.Media;

namespace Cadence.Windows;

public partial class WidgetWindow
{
    private const string SoundSettingsUri = "ms-settings:sound";
    private Window? _overflowWindow;
    private readonly List<(string Label, Button Control)> _overflowRows = [];
    private sealed record Option(string Label, Action Invoke, bool? Selected = null, bool Close = true);
    private bool WaveEnabled => !_settings.ReducedMotion && _settings.AnimatedWaveform && _settings.WaveIntensity != "Off";

    private void OpenOverflow(object sender, RoutedEventArgs e)
    {
        if (_overflowWindow is not null) { CloseOverflow(true); return; }
        ShowMainOptions();
    }
    private void ShowMainOptions()
    {
        var playback = new List<Option>();
        if (_snapshot.RepeatMode is { } mode)
        {
            string selection = mode == MediaPlaybackAutoRepeatMode.Track ? "One" : mode == MediaPlaybackAutoRepeatMode.List ? "All" : "Off";
            playback.Add(new("Repeat: " + selection, () => ShowOptions("Repeat", [
                [new("Back", ShowMainOptions, Close: false)],
                [CommandOption("Off", "repeat", 0, mode == MediaPlaybackAutoRepeatMode.None),
                 CommandOption("All", "repeat", 2, mode == MediaPlaybackAutoRepeatMode.List),
                 CommandOption("One", "repeat", 1, mode == MediaPlaybackAutoRepeatMode.Track)]
            ]), Close: false));
        }
        if (_snapshot.ShuffleActive is bool shuffle)
            playback.Add(CommandOption("Shuffle", "shuffle", selected: shuffle));
        if (_snapshot.CanSeek)
            playback.Add(CommandOption("Restart track", "seek"));
        if (_snapshot.CanSetRate)
            playback.Add(new("Playback speed", () => ShowOptions("Playback speed", [
                [new("Back", ShowMainOptions, Close: false)],
                new[] { 0.75, 1, 1.25, 1.5, 2 }.Select(rate =>
                    CommandOption($"{rate:0.##}×", "rate", rate, _snapshot.PlaybackRate == rate)).ToArray()
            ]), Close: false));
        var appearance = new List<Option>
        {
            new("Animated waveform", () => SetWaveEnabled(!_settings.AnimatedWaveform), _settings.AnimatedWaveform),
            new("Album background", () => SetBackground(_settings.BackgroundStyle == "Album" ? "Glass" : "Album"), _settings.BackgroundStyle == "Album")
        };
        if (_settings.Mode == "Mini")
            appearance.Add(new("Compact player", () => SetCompact(!_settings.CompactPlayer), _settings.CompactPlayer));
        appearance.Add(new("Reduce effects", () => SetReducedEffects(!_settings.ReducedMotion), _settings.ReducedMotion));
        appearance.Add(new("Always on top", () => TogglePin(this, new RoutedEventArgs()), Topmost));
        var actions = new List<Option>();
        if (_snapshot.HasTrack) actions.Add(new("Copy track information", CopyTrack));
        actions.Add(new("Settings", () => SettingsOpen = true));
        actions.Add(new("Hide to tray", HideWidget));
        ShowOptions("More options", [playback, appearance, actions]);
    }
    private Option CommandOption(string label, string command, double value = 0, bool? selected = null) =>
        new(label, () => _ = SendCommandAsync(command, value), selected);
    private void ShowOptions(string title, IReadOnlyList<Option>[] groups)
    {
        _overflowRows.Clear();
        var rows = new StackPanel();
        var heading = new TextBlock { Text = title, FontSize = 13, FontWeight = FontWeights.SemiBold,
            Foreground = Brushes.White, Margin = new Thickness(10, 6, 10, 8) };
        rows.Children.Add(heading);
        foreach (var group in groups.Where(items => items.Count > 0))
        {
            if (rows.Children.Count > 1)
                rows.Children.Add(new Border { Height = 1, Margin = new Thickness(9, 4, 9, 4),
                    Background = new SolidColorBrush(Color.FromRgb(53, 55, 71)) });
            foreach (var option in group) AddOptionButton(rows, option);
        }
        var surface = new Border
        {
            Background = new SolidColorBrush(Color.FromRgb(33, 34, 47)),
            BorderBrush = new SolidColorBrush(Color.FromRgb(77, 84, 105)),
            BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(14), Padding = new Thickness(5),
            Child = new ScrollViewer { Content = rows, MaxHeight = Math.Min(386, SystemParameters.WorkArea.Height - 30),
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false }
        };
        if (_overflowWindow is null)
        {
            var window = new Window
            {
                Owner = this, WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize,
                AllowsTransparency = true, Background = Brushes.Transparent, ShowInTaskbar = false,
                Title = "Player options", Width = 224, SizeToContent = SizeToContent.Height, Topmost = Topmost,
                Left = Left, Top = Top
            };
            window.Deactivated += (_, _) => CloseOverflow(false);
            window.PreviewKeyDown += OverflowKeyDown;
            _overflowWindow = window;
        }
        var popup = _overflowWindow;
        popup.Content = surface;
        if (!popup.IsVisible) popup.Show();
        popup.UpdateLayout();
        NativeGlass.AnchorPopover(popup, MoreButton);
        _overflowRows.FirstOrDefault().Control?.Focus();
    }

    private void AddOptionButton(StackPanel panel, Option option)
    {
        var line = new Grid();
        line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(19) });
        line.Children.Add(new TextBlock { Text = option.Label, VerticalAlignment = VerticalAlignment.Center });
        if (option.Selected.HasValue)
        {
            var marker = new Border { Width = 12, Height = 12, CornerRadius = new CornerRadius(6),
                BorderThickness = new Thickness(1), BorderBrush = new SolidColorBrush(Color.FromRgb(130, 143, 171)),
                Background = option.Selected == true ? (Brush)Resources["CardAccentBrush"] : Brushes.Transparent,
                HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(marker, 1);
            line.Children.Add(marker);
        }
        else if (!option.Close)
        {
            var arrow = new TextBlock { FontFamily = new FontFamily("Segoe Fluent Icons"),
                FontSize = 10, Foreground = new SolidColorBrush(Color.FromRgb(171, 181, 202)),
                Text = option.Label == "Back" ? "\uE76B" : "\uE76C",
                HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(arrow, 1);
            line.Children.Add(arrow);
        }
        var button = new Button { Content = line, Style = (Style)FindResource("WidgetOptionButton"), MinHeight = 27 };
        AutomationProperties.SetName(button, option.Label);
        if (option.Selected.HasValue) AutomationProperties.SetItemStatus(button, option.Selected.Value ? "On" : "Off");
        button.Click += (_, _) =>
        {
            if (option.Close) CloseOverflow(true);
            option.Invoke();
        };
        panel.Children.Add(button);
        _overflowRows.Add((option.Label, button));
    }
    private void OverflowKeyDown(object sender, KeyEventArgs args)
    {
        if (args.Key == Key.Escape) { CloseOverflow(true); args.Handled = true; return; }
        if (_overflowRows.Count == 0 || args.Key is not (Key.Up or Key.Down)) return;
        int current = _overflowRows.FindIndex(row => row.Control.IsKeyboardFocusWithin);
        int next = (current + (args.Key == Key.Down ? 1 : -1) + _overflowRows.Count) % _overflowRows.Count;
        _overflowRows[next].Control.Focus();
        _overflowRows[next].Control.BringIntoView();
        args.Handled = true;
    }
    private void CloseOverflow(bool returnFocus)
    {
        var popup = _overflowWindow;
        if (popup is null) return;
        _overflowWindow = null;
        _overflowRows.Clear();
        popup.Close();
        if (returnFocus && IsVisible) { Activate(); MoreButton.Focus(); }
    }

    private void CopyTrack()
    {
        string line = string.IsNullOrWhiteSpace(_snapshot.Artist)
            ? _snapshot.Title : _snapshot.Title + " — " + _snapshot.Artist;
        try { Clipboard.SetText(line); ShowNotice("Track information copied"); }
        catch (ExternalException) { ShowNotice("Clipboard is busy. Try again."); }
    }

    private string? MarkKey => _snapshot.HasTrack ? string.Join("\u001F",
        _snapshot.Artist.Trim().ToUpperInvariant(), _snapshot.Title.Trim().ToUpperInvariant(),
        _snapshot.Album.Trim().ToUpperInvariant()) : null;

    private void ToggleTrackMark(object sender, RoutedEventArgs e)
    {
        if (MarkKey is not { } key) return;
        bool marked = _settings.MarkedTracks.Contains(key, StringComparer.Ordinal);
        _settings = _settings with
        {
            MarkedTracks = marked
                ? _settings.MarkedTracks.Where(track => track != key).ToArray()
                : [.. _settings.MarkedTracks, key]
        };
        UpdateTrackMark();
        ScheduleSave();
    }

    private void UpdateTrackMark()
    {
        var key = MarkKey;
        MarkButton.IsEnabled = key is not null;
        bool marked = key is not null && _settings.MarkedTracks.Contains(key, StringComparer.Ordinal);
        if (marked) MarkCircle.SetResourceReference(Border.BackgroundProperty, "CardAccentBrush");
        else MarkCircle.ClearValue(Border.BackgroundProperty);
        MarkGlyph.Foreground = marked ? Brushes.Black : Brushes.White;
        string label = marked ? "Unmark track on this PC" : "Mark track on this PC";
        MarkButton.ToolTip = label;
        AutomationProperties.SetName(MarkButton, label);
        AutomationProperties.SetItemStatus(MarkButton, marked ? "Marked on this PC" : "Unmarked");
    }

    private async void OpenSoundSettings(object sender, RoutedEventArgs e)
    {
        try
        {
            if (!await global::Windows.System.Launcher.LaunchUriAsync(new Uri(SoundSettingsUri)))
                ShowNotice("Windows sound settings are unavailable.");
        }
        catch (Exception error) when (error is COMException or InvalidOperationException)
        {
            ShowNotice("Windows sound settings are unavailable.");
        }
    }

    private void SetBackground(string style)
    {
        _settings = _settings with { BackgroundStyle = style };
        UpdateBackdrop();
        ScheduleSave();
    }

    private void SetCompact(bool compact)
    {
        _settings = _settings with { CompactPlayer = compact };
        CompactMenu.IsChecked = compact;
        if (_settings.Mode == "Mini") ApplyMode("Mini");
        else ScheduleSave();
    }
    private void CompactSettingClicked(object sender, RoutedEventArgs e) => SetCompact(CompactMenu.IsChecked == true);
    private void SetWaveEnabled(bool enabled)
    {
        _settings = _settings with { AnimatedWaveform = enabled };
        if (enabled && _settings.WaveIntensity == "Off") _settings = _settings with { WaveIntensity = "Normal" };
        SyncWaveControls();
        RefreshWavePreference();
    }
    private void WaveSettingClicked(object sender, RoutedEventArgs e) => SetWaveEnabled(WaveMenu.IsChecked == true);
    private void SyncWaveControls()
    {
        CompactMenu.IsChecked = _settings.CompactPlayer;
        WaveMenu.IsChecked = _settings.AnimatedWaveform;
        WaveIntensityMenu.SelectedIndex = _settings.WaveIntensity switch { "Off" => 0, "Subtle" => 1, _ => 2 };
    }
    private void IntensityChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!IsLoaded || WaveIntensityMenu.SelectedItem is not ComboBoxItem { Content: string intensity }) return;
        _settings = _settings with { WaveIntensity = intensity, AnimatedWaveform = intensity != "Off" };
        WaveMenu.IsChecked = _settings.AnimatedWaveform;
        RefreshWavePreference();
    }
    private void RefreshWavePreference()
    {
        PlaybackWave.Data = WaveBackLayer.Data = null;
        _waveFrame = null;
        UpdateTickInterval();
        RenderPlaybackWave();
        ScheduleSave();
    }
    private void StartHiddenChanged(object sender, RoutedEventArgs e)
    {
        _settings = _settings with { StartHidden = StartHiddenMenu.IsChecked == true };
        ScheduleSave();
    }
    private void PinSettingClicked(object sender, RoutedEventArgs e) => TogglePin(this, e);
}
