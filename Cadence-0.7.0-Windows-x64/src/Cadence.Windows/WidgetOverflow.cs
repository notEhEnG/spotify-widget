using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Windows.Media;

namespace Cadence.Windows;

public partial class WidgetWindow
{
    private const string SoundSettingsUri = "ms-settings:sound";
    private Window? _overflowWindow;
    private Button? _overflowTrigger;
    private readonly List<(string Label, Button Control)> _overflowRows = [];
    private sealed record Option(string Label, string Glyph, Action Invoke, bool? Selected = null, bool Close = true, Brush? Swatch = null);
    private bool WaveEnabled => _settings.AnimatedWaveform && _settings.WaveIntensity != "Off";

    private void OpenOverflow(object sender, RoutedEventArgs e)
    {
        if (_overflowWindow is not null) { CloseOverflow(true); return; }
        _overflowTrigger = MoreButton;
        ShowMainOptions();
    }
    private void ShowMainOptions()
    {
        var playback = new List<Option> { new("Immersive lyrics", "\uE740", OpenImmersive) };
        if (_snapshot.RepeatMode is { } mode)
        {
            string selection = mode == MediaPlaybackAutoRepeatMode.Track ? "One" : mode == MediaPlaybackAutoRepeatMode.List ? "All" : "Off";
            playback.Add(new("Repeat: " + selection, "\uE8EE", () => ShowOptions("Repeat", [
                [new("Back", "\uE72B", ShowMainOptions, Close: false)],
                [CommandOption("Off", "\uE711", "repeat", 0, mode == MediaPlaybackAutoRepeatMode.None),
                 CommandOption("All", "\uE8EE", "repeat", 2, mode == MediaPlaybackAutoRepeatMode.List),
                 CommandOption("One", "\uE8ED", "repeat", 1, mode == MediaPlaybackAutoRepeatMode.Track)]
            ]), Close: false));
        }
        if (_snapshot.ShuffleActive is bool shuffle)
            playback.Add(CommandOption("Shuffle", "\uE8B1", "shuffle", selected: shuffle));
        if (_snapshot.CanSeek)
            playback.Add(CommandOption("Restart track", "\uE72C", "seek"));
        if (_snapshot.CanSetRate)
            playback.Add(new("Playback speed", "\uE916", () => ShowOptions("Playback speed", [
                [new("Back", "\uE72B", ShowMainOptions, Close: false)],
                new[] { 0.75, 1, 1.25, 1.5, 2 }.Select(rate =>
                    CommandOption($"{rate:0.##}×", "\uE916", "rate", rate, _snapshot.PlaybackRate == rate)).ToArray()
            ]), Close: false));
        var appearance = new List<Option>
        {
            new("Waveform", "\uE9E9", () => SetWaveEnabled(!WaveEnabled), WaveEnabled),
            new("Audio-reactive wave", "\uE995", () => { AudioReactiveMenu.IsChecked = !_settings.AudioReactiveWave; AudioReactiveChanged(this, new RoutedEventArgs()); }, _settings.AudioReactiveWave),
            new("Album background", "\uE93C", () => SetBackground(_settings.BackgroundStyle == "Album" ? "Glass" : "Album"), _settings.BackgroundStyle == "Album"),
            new("Wave colors", "\uE9E9", ShowWaveColorMenu, Close: false, Swatch: WavePaletteBrush(_settings.WaveColors, CurrentAccent))
        };
        if (_settings.Mode == "Mini")
            appearance.Add(new("Compact player", "\uE73F", () => SetCompact(!_settings.CompactPlayer), _settings.CompactPlayer));
        appearance.Add(new("Reduce motion", "\uE769", () => SetReducedEffects(!_settings.ReducedMotion), _settings.ReducedMotion));
        appearance.Add(new("Always on top", "\uE718", () => TogglePin(this, new RoutedEventArgs()), Topmost));
        appearance.Add(new("Ghost mode (click-through)", "\uED1A", () => SetGhostMode(!_settings.GhostMode), _settings.GhostMode));
        var actions = new List<Option>();
        if (_snapshot.HasTrack) actions.Add(new("Copy track information", "\uE8C8", CopyTrack));
        actions.Add(new("Settings", "\uE713", () => SettingsOpen = true));
        actions.Add(new("Hide to tray", "\uE921", HideWidget));
        ShowOptions("More options", [playback, appearance, actions], quickViews: true);
    }
    private Option CommandOption(string label, string glyph, string command, double value = 0, bool? selected = null) =>
        new(label, glyph, () => _ = SendCommandAsync(command, value), selected);
    private void ShowOptions(string title, IReadOnlyList<Option>[] groups, bool quickViews = false)
    {
        _overflowRows.Clear();
        var rows = new StackPanel();
        var heading = new TextBlock { Text = title, FontSize = 13, FontWeight = FontWeights.SemiBold,
            Foreground = Brushes.White, Margin = new Thickness(10, 6, 10, 8) };
        rows.Children.Add(heading);
        var activeView = quickViews ? AddQuickViews(rows) : null;
        foreach (var group in groups.Where(items => items.Count > 0))
        {
            if (rows.Children.Count > 1)
                rows.Children.Add(new Border { Height = 1, Margin = new Thickness(9, 4, 9, 4),
                    Background = (Brush)FindResource("MenuDividerBrush") });
            foreach (var option in group) AddOptionButton(rows, option);
        }
        var scroll = new ScrollViewer { Content = rows, MaxHeight = quickViews ? 440 : 386,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false };
        var surface = new Border
        {
            Style = (Style)FindResource("WidgetMenuSurface"), Padding = new Thickness(5), Child = scroll
        };
        if (_overflowWindow is null)
        {
            var window = new Window
            {
                Owner = this, WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize,
                AllowsTransparency = true, Background = Brushes.Transparent, ShowInTaskbar = false,
                Title = "Player options", Width = 244, SizeToContent = SizeToContent.Height, Topmost = Topmost,
                Left = Left, Top = Top, ShowActivated = !_verify
            };
            window.Deactivated += (_, _) => CloseOverflow(false);
            window.PreviewKeyDown += OverflowKeyDown;
            _overflowWindow = window;
        }
        var popup = _overflowWindow;
        popup.Width = quickViews ? 320 : 244;
        popup.Content = surface;
        if (!popup.IsVisible) popup.Show();
        popup.UpdateLayout();
        var trigger = _overflowTrigger ?? MoreButton;
        if (!_verify) NativeGlass.AnchorPopover(popup, trigger, scroll);
        trigger.SetResourceReference(Control.BackgroundProperty, "MenuHoverBrush");
        AutomationProperties.SetItemStatus(trigger, "Expanded");
        (activeView ?? _overflowRows.FirstOrDefault().Control)?.Focus();
    }

    private Button? AddQuickViews(StackPanel rows)
    {
        rows.Children.Add(new TextBlock { Text = "View", Style = (Style)FindResource("SettingsLabel"),
            Margin = new Thickness(10, 0, 10, 4) });
        var choices = new UniformGrid { Rows = 1 };
        rows.Children.Add(new Border { Background = new SolidColorBrush(Color.FromRgb(41, 45, 60)),
            CornerRadius = new CornerRadius(8), Padding = new Thickness(2),
            Margin = new Thickness(3, 0, 3, 1), Child = choices });
        Button? active = null;
        foreach (var (mode, glyph) in new[] { ("Mini", "\uE73F"), ("Artwork", "\uE91B"), ("Lyrics", "\uE90A"), ("Strip", "\uE8C4") })
        {
            var label = new StackPanel { Orientation = Orientation.Horizontal };
            label.Children.Add(new TextBlock { Text = glyph, Width = 17, Style = (Style)FindResource("MenuGlyph") });
            label.Children.Add(new TextBlock { Text = mode, VerticalAlignment = VerticalAlignment.Center });
            var button = new Button { Content = label, Style = (Style)FindResource("SettingsChoiceButton"),
                Padding = new Thickness(3, 4, 3, 4) };
            AutomationProperties.SetName(button, mode);
            bool selected = _settings.Mode == mode;
            UpdateSettingsChoice(button, selected);
            if (selected) active = button;
            button.Click += (_, _) =>
            {
                CloseOverflow(true);
                if (_settings.Mode != mode) ApplyMode(mode);
            };
            choices.Children.Add(button);
            _overflowRows.Add((mode, button));
        }
        return active;
    }

    private void AddOptionButton(StackPanel panel, Option option)
    {
        var line = new Grid();
        line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(24) });
        line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(19) });
        if (option.Swatch is { } swatch)
            line.Children.Add(new Border { Width = 16, Height = 7, CornerRadius = new CornerRadius(2),
                Background = swatch, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center });
        else
            line.Children.Add(new TextBlock { Text = option.Glyph, Style = (Style)FindResource("MenuGlyph") });
        var label = new TextBlock { Text = option.Label, VerticalAlignment = VerticalAlignment.Center };
        Grid.SetColumn(label, 1);
        line.Children.Add(label);
        if (option.Selected.HasValue)
        {
            var marker = new Border { Width = 12, Height = 12, CornerRadius = new CornerRadius(6),
                BorderThickness = new Thickness(1), BorderBrush = new SolidColorBrush(Color.FromRgb(130, 143, 171)),
                Background = option.Selected == true ? (Brush)Resources["CardAccentBrush"] : Brushes.Transparent,
                HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(marker, 2);
            line.Children.Add(marker);
        }
        else if (option.Invoke == OpenImmersive)
        {
            var shortcut = new TextBlock { Text = "F11", FontSize = 10,
                Foreground = (Brush)FindResource("MutedBrush"), VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(shortcut, 2);
            line.Children.Add(shortcut);
            AutomationProperties.SetAcceleratorKey(line, "F11");
        }
        else if (!option.Close && option.Label != "Back")
        {
            var arrow = new TextBlock { FontFamily = new FontFamily("Segoe Fluent Icons"),
                FontSize = 10, Foreground = new SolidColorBrush(Color.FromRgb(171, 181, 202)),
                Text = "\uE76C",
                HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(arrow, 2);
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
        if (args.Key == Key.F11 && Keyboard.Modifiers == ModifierKeys.None)
        {
            args.Handled = true;
            if (!args.IsRepeat) OpenImmersive();
            return;
        }
        if (args.Key == Key.Escape) { CloseOverflow(true); args.Handled = true; return; }
        if (_overflowRows.Count == 0) return;
        int current = _overflowRows.FindIndex(row => row.Control.IsKeyboardFocusWithin);
        if ((args.Key is Key.Left or Key.Right) && current >= 0 && _overflowRows[current].Control.Parent is UniformGrid choices)
        {
            int choice = choices.Children.IndexOf(_overflowRows[current].Control);
            int nextChoice = (choice + (args.Key == Key.Right ? 1 : -1) + choices.Children.Count) % choices.Children.Count;
            var button = (Button)choices.Children[nextChoice];
            button.Focus();
            button.BringIntoView();
            args.Handled = true;
            return;
        }
        if (args.Key is not (Key.Up or Key.Down)) return;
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
        var trigger = _overflowTrigger ?? MoreButton;
        _overflowTrigger = null;
        trigger.ClearValue(Control.BackgroundProperty);
        AutomationProperties.SetItemStatus(trigger, "Collapsed");
        popup.Close();
        if (returnFocus && IsVisible && !_verify) { Activate(); trigger.Focus(); }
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
        if (SpotifyMarkBusy || MarkKey is not { } key) return;
        bool marked = SpotifyMarkActive || _settings.MarkedTracks.Contains(key, StringComparer.Ordinal);
        _settings = _settings with
        {
            MarkedTracks = marked
                ? _settings.MarkedTracks.Where(track => track != key).ToArray()
                : [.. _settings.MarkedTracks, key]
        };
        UpdateTrackMark();
        ScheduleSave();
        OnLocalMarkChanged(!marked);
    }

    private void UpdateTrackMark()
    {
        var key = MarkKey;
        MarkButton.IsEnabled = key is not null && !SpotifyMarkBusy;
        bool liked = key is not null && SpotifyMarkActive;
        bool marked = key is not null && (liked || _settings.MarkedTracks.Contains(key, StringComparer.Ordinal));
        _immersiveMarked = marked;
        if (liked) MarkCircle.Background = Brushes.SpringGreen;
        else if (marked) MarkCircle.SetResourceReference(Border.BackgroundProperty, "CardAccentBrush");
        else MarkCircle.ClearValue(Border.BackgroundProperty);
        MarkGlyph.Text = marked ? "\uE73E" : "\uE710";
        MarkGlyph.Foreground = marked ? Brushes.Black : Brushes.White;
        string label = SpotifyMarkBusy ? "Updating Spotify…" : liked ? "Liked on Spotify" :
            marked ? "Unmark track on this PC" : "Mark track on this PC";
        MarkButton.ToolTip = label;
        AutomationProperties.SetName(MarkButton, label);
        AutomationProperties.SetItemStatus(MarkButton, liked ? "Liked on Spotify" : marked ? "Marked on this PC" : "Unmarked");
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
        WaveMenu.IsChecked = WaveEnabled;
        UpdateSettingsChoice(WaveOffButton, _settings.WaveIntensity == "Off");
        UpdateSettingsChoice(WaveSubtleButton, _settings.WaveIntensity == "Subtle");
        UpdateSettingsChoice(WaveNormalButton, _settings.WaveIntensity == "Normal");
    }
    private void IntensityChanged(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string intensity }) return;
        _settings = _settings with { WaveIntensity = intensity, AnimatedWaveform = intensity != "Off" };
        SyncWaveControls();
        RefreshWavePreference();
    }
    private void RefreshWavePreference()
    {
        PlaybackWave.Data = WaveBackLayer.Data = null;
        _waveFrame = null;
        UpdateWaveColors();
        UpdateTickInterval();
        RefreshAudioCaptureState();
        if (_immersive != null || _dockLayout == DockLayout.TopPlayer) RenderPosition();
        else RenderPlaybackWave();
        ScheduleSave();
    }
    private void StartHiddenChanged(object sender, RoutedEventArgs e)
    {
        _settings = _settings with { StartHidden = StartHiddenMenu.IsChecked == true };
        ScheduleSave();
    }
    private void PinSettingClicked(object sender, RoutedEventArgs e) => TogglePin(this, e);
}
