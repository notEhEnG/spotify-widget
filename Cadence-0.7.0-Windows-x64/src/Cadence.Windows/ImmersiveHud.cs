using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Cadence.Core;

namespace Cadence.Windows;

internal sealed partial class ImmersiveWindow
{
    private readonly WidgetWindow _owner;
    internal ImmersiveLibraryDrawer Library { get; }
    private static readonly Brush Glass = new SolidColorBrush(Color.FromArgb(222, 13, 17, 28));
    private static readonly Brush Mint = new SolidColorBrush(Color.FromRgb(163, 241, 204));
    private static readonly Brush Muted = new SolidColorBrush(Color.FromRgb(188, 197, 218));
    private static readonly Brush Rim = new SolidColorBrush(Color.FromArgb(50, 255, 255, 255));
    private readonly Border _dim = new() { Background = Brushes.Black, IsHitTestVisible = false, Opacity = 0 };
    private readonly StackPanel _tools = new()
    {
        Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right,
        VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 24, 79, 0)
    };
    private readonly StackPanel _utilities = new() { VerticalAlignment = VerticalAlignment.Top,
        HorizontalAlignment = HorizontalAlignment.Center };
    private readonly TextBlock _source = Copy(13, Mint);
    private readonly TextBlock _offset = Copy(13, Brushes.White);
    private readonly Button _earlier = Chip("−0.5s", "Lyrics earlier", "[");
    private readonly Button _later = Chip("+0.5s", "Lyrics later", "]");
    private readonly Button _retry = Chip("Retry", "Retry lyrics search");
    private readonly Button _load = Chip("Load .lrc", "Load a lyrics file");
    private readonly Button _pin = Chip("\uE718", "Pin playback controls", "H", true);
    private readonly Button _monitor = Chip("\uE7F4", "Switch monitor", "Shift+M", true);
    private readonly Button _shortcuts = Chip("?", "Keyboard shortcuts", "F1");
    internal Button SleepBadge { get; } = Chip("Sleep", "Cancel sleep timer");
    internal Button LoopBadge { get; } = Chip("A–B", "Clear A–B loop");
    internal string SourceLabel => _source.Text;
    internal string OffsetText => _offset.Text;
    internal bool UtilityFits => _utilities.IsVisible && _source.IsVisible && _offset.IsVisible &&
        _utilities.ActualWidth <= ActualWidth && _utilities.ActualHeight > 0 &&
        _utilities.TranslatePoint(new Point(), this).Y + _utilities.ActualHeight < ActualHeight - Player.Height;
    internal bool MissingActions => _retry.IsEnabled && _load.IsEnabled && !_earlier.IsEnabled && !_later.IsEnabled;
    internal bool HelpOpen => _help.Visibility == Visibility.Visible;
    internal bool HoldControls => _owner.ImmersivePreferences.PinHud || HelpOpen || Picker.IsOpen || Library.IsOpen ||
        Player.IsMouseOver || _tools.IsMouseOver || _utilities.IsMouseOver || ExitButton.IsMouseOver || Picker.IsMouseOver;
    private readonly Grid _help = new() { Background = new SolidColorBrush(Color.FromArgb(169, 3, 6, 15)),
        Visibility = Visibility.Collapsed };
    private readonly UniformGrid _bindings = new() { Columns = 2 };
    private readonly ScrollViewer _helpScroll = new() { VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, PanningMode = PanningMode.VerticalOnly, Focusable = false };
    private readonly Button _closeHelp = Chip("Done", "Close keyboard shortcuts", "Esc");
    private IInputElement? _beforeHelp;
    private readonly Border _actionToast = Toast();
    private readonly Border _playingToast = Toast();
    private readonly TextBlock _notice = Copy(14, Brushes.White);
    private readonly TextBlock _nowTitle = Copy(16, Brushes.White);
    private readonly TextBlock _nowArtist = Copy(13, Muted);
    private readonly Border _cover = new() { Width = 50, Height = 50, CornerRadius = new CornerRadius(8),
        Margin = new Thickness(0, 0, 12, 0) };
    private readonly DispatcherTimer _noticeTimer = new() { Interval = TimeSpan.FromMilliseconds(1800) };
    private readonly DispatcherTimer _trackTimer = new() { Interval = TimeSpan.FromMilliseconds(3500) };
    private MediaSnapshot? _lastSong;
    private (string Status, bool Present, bool Synced, bool Track, double Offset)? _lyricInfo;
    private (string Scale, double Dim, bool Pinned)? _options;
    private (int Seconds, bool Loop, bool End)? _badges;
    internal bool ShowingTrack => _trackTimer.IsEnabled;

    private static TextBlock Copy(double size, Brush color, string text = "") => new()
    {
        Text = text, FontSize = size, Foreground = color, FontWeight = FontWeights.SemiBold,
        TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center
    };

    private static Button Chip(string text, string title, string key = "", bool icon = false)
    {
        var button = new Button
        {
            Content = text, MinWidth = 34, MinHeight = 34, Padding = new Thickness(9, 5, 9, 5),
            Background = Brushes.Transparent, FontSize = icon ? 16 : 13,
            FontWeight = FontWeights.SemiBold, FocusVisualStyle = null,
            Style = (Style)Application.Current.FindResource("ImmersiveChoice"),
            ToolTip = key.Length == 0 ? title : $"{title} ({key})"
        };
        if (icon) button.FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets");
        AutomationProperties.SetName(button, title);
        AutomationProperties.SetAcceleratorKey(button, key);
        return button;
    }

    private static Border Toast() => new()
    {
        CornerRadius = new CornerRadius(18), BorderBrush = Rim, BorderThickness = new Thickness(1),
        Background = Glass, Padding = new Thickness(16, 10, 16, 10), IsHitTestVisible = false,
        VerticalAlignment = VerticalAlignment.Top, HorizontalAlignment = HorizontalAlignment.Center, Opacity = 0
    };

    private void BuildHud()
    {
        Picker.Dimmer.Template = _owner.ProgressSlider.Template;
        Picker.Dimmer.Resources["PlayedTrackBrush"] = Mint;
        Picker.Dimmer.Resources["CardAccentBrush"] = Mint;
        Picker.Dimmer.Resources["CardAccentColor"] = Colors.Aquamarine;
        Picker.Dimmer.Resources["CardPlayheadGlowOpacity"] = 0d;
        Picker.Dimmer.Cursor = Cursors.Hand;
        Picker.Smaller.Click += (_, _) => _owner.ResizeLyrics(-1);
        Picker.Larger.Click += (_, _) => _owner.ResizeLyrics(1);
        Picker.DimChanged += _owner.DimScene;
        _earlier.Click += (_, _) => _owner.MoveLyrics(-.5);
        _later.Click += (_, _) => _owner.MoveLyrics(.5);
        _retry.Click += async (_, _) => await _owner.RetryImmersiveAsync();
        _load.Click += async (_, _) => await _owner.LoadImmersiveFileAsync(this);
        _pin.Click += (_, _) => _owner.PinImmersive();
        _shortcuts.Click += (_, _) => ToggleHelp();
        _monitor.Click += (_, _) => SwitchMonitor();
        SleepBadge.Click += (_, _) => _owner.CancelImmersiveTool(true);
        LoopBadge.Click += (_, _) => _owner.CancelImmersiveTool(false);
        _source.Margin = new Thickness(9, 0, 10, 0);
        _offset.Width = 48;
        _offset.TextAlignment = TextAlignment.Center;
        AutomationProperties.SetName(_offset, "Lyric timing offset");
        _load.Foreground = Mint;
        _load.Margin = new Thickness(4, 0, 0, 0);
        _offset.Foreground = Mint;
        _offset.FontWeight = FontWeights.Bold;
        var strip = new StackPanel { Orientation = Orientation.Horizontal,
            Children = { _source, Divider(), _earlier, _offset, _later, Divider(), _retry, _load } };
        var pill = new Border { CornerRadius = new CornerRadius(17), Padding = new Thickness(5, 4, 5, 4),
            Background = Glass, BorderBrush = Rim, BorderThickness = new Thickness(1), Child = strip };
        _utilities.Children.Add(new Viewbox { StretchDirection = StretchDirection.DownOnly, Child = pill });
        var badges = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
        foreach (Button badge in new[] { SleepBadge, LoopBadge })
        {
            badge.Margin = new Thickness(3, 5, 3, 0);
            badge.Foreground = Mint;
            badge.Background = Glass;
            badge.Visibility = Visibility.Collapsed;
            badges.Children.Add(badge);
        }
        _utilities.Children.Add(badges);
        _chrome.Children.Add(_utilities);
        foreach (Button tool in new[] { PhraseButton, _pin, _shortcuts, _monitor })
        {
            tool.Height = 40;
            tool.Background = Glass;
            tool.Margin = new Thickness(5, 0, 0, 0);
            _tools.Children.Add(tool);
        }
        _chrome.Children.Add(_tools);
        _notice.TextWrapping = TextWrapping.Wrap;
        _notice.TextAlignment = TextAlignment.Center;
        _actionToast.Child = _notice;
        AutomationProperties.SetLiveSetting(_actionToast, AutomationLiveSetting.Polite);
        _playingToast.HorizontalAlignment = HorizontalAlignment.Left;
        _playingToast.VerticalAlignment = VerticalAlignment.Bottom;
        _playingToast.Margin = new Thickness(22, 0, 0, 24);
        var now = Copy(10, Mint, "NOW PLAYING");
        _playingToast.Child = new DockPanel { Children = { _cover,
            new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { now, _nowTitle, _nowArtist } } } };
        _noticeTimer.Tick += (_, _) => { _noticeTimer.Stop(); Fade(_actionToast, 0); };
        _trackTimer.Tick += (_, _) => { _trackTimer.Stop(); Fade(_playingToast, 0); };
        BuildHelp();

        static Border Divider() => new() { Width = 1, Height = 18, Background = Rim, Margin = new Thickness(3, 0, 3, 0) };
    }

    private void FitHud()
    {
        bool stacked = ActualWidth < 1040;
        bool covering = Picker.IsOpen || Library.IsOpen;
        _utilities.Visibility = covering ? Visibility.Collapsed : Visibility.Visible;
        _tools.Visibility = Library.IsOpen || (Picker.IsOpen && ActualWidth < 760) ? Visibility.Collapsed : Visibility.Visible;
        _utilities.Margin = new Thickness(0, stacked ? 77 : 22, 0, 0);
        _utilities.MaxWidth = Math.Max(100, ActualWidth - 24);
        bool compactHelp = ActualWidth < 695;
        _bindings.Columns = compactHelp ? 1 : 2;
        foreach (DockPanel row in _bindings.Children)
        {
            row.Margin = new Thickness(4, compactHelp ? 2 : 5, 8, compactHelp ? 2 : 5);
            ((Border)row.Children[0]).Padding = compactHelp ? new Thickness(3, 2, 3, 2) : new Thickness(3, 6, 3, 6);
        }
        _helpScroll.MaxHeight = Math.Max(80, ActualHeight - 160);
        _actionToast.MaxWidth = Math.Max(100, Math.Min(560, ActualWidth - (covering ? 172 : 44)));
        _actionToast.Margin = new Thickness(0, Math.Min(ActualHeight * .31, covering ? 22 : stacked ? 165 : 115), 0, 0);
        _playingToast.MaxWidth = Math.Max(110, Math.Min(370, ActualWidth - 44));
    }

    internal void UpdateHud(WidgetSettings settings, MediaSnapshot song, ImageSource? art, string status,
        LyricDocument? lyrics, double offset, int sleepSeconds, bool abLoop, bool endSet)
    {
        if (!ReferenceEquals(_lastSong, song))
        {
            if (!_hidden || !song.HasTrack) _trackTimer.Stop();
            if (_hidden && song.HasTrack && _lastSong != null && (!song.IsSameTrack(_lastSong) || ShowingTrack))
            {
                bool changed = !song.IsSameTrack(_lastSong);
                _nowTitle.Text = song.Title;
                _nowArtist.Text = song.Artist;
                _cover.Background = art == null ? null : new ImageBrush(art) { Stretch = Stretch.UniformToFill };
                _cover.Visibility = art == null ? Visibility.Collapsed : Visibility.Visible;
                if (changed)
                {
                    Fade(_playingToast, 1);
                    _trackTimer.Stop();
                    _trackTimer.Start();
                }
            }
            if (!song.HasTrack) Fade(_playingToast, 0);
            _lastSong = song;
        }
        var options = (settings.LyricScale, settings.BackgroundDim, settings.PinHud);
        if (_options != options)
        {
            _options = options;
            _dim.Opacity = settings.BackgroundDim;
            Picker.SetReadability(settings.LyricScale, settings.BackgroundDim);
            _pin.Foreground = settings.PinHud ? Mint : Brushes.White;
            _pin.Background = settings.PinHud ? new SolidColorBrush(Color.FromRgb(16, 65, 65)) : Glass;
            _pin.ToolTip = settings.PinHud ? "Unpin controls (H)" : "Pin playback controls (H)";
            AutomationProperties.SetItemStatus(_pin, settings.PinHud ? "Pinned" : "Auto-hide");
            if (settings.PinHud) RevealControls();
        }
        bool present = lyrics?.IsSynced == true || !string.IsNullOrWhiteSpace(lyrics?.PlainText);
        var info = (status, present, lyrics?.IsSynced == true, song.HasTrack, offset);
        if (_lyricInfo != info)
        {
            _lyricInfo = info;
            _source.Text = ImmersiveRules.Provider(status, present);
            _source.ToolTip = status;
            _offset.Text = offset.ToString("+0.0;-0.0;0.0", System.Globalization.CultureInfo.InvariantCulture) + "s";
            _earlier.IsEnabled = info.Item3 && offset > -10;
            _later.IsEnabled = info.Item3 && offset < 10;
            _load.IsEnabled = song.HasTrack;
            _retry.IsEnabled = song.HasTrack && _source.Text != "Searching";
            _retry.Background = _load.Background = present ? Brushes.Transparent : new SolidColorBrush(Color.FromRgb(27, 68, 65));
        }
        var badges = (sleepSeconds, abLoop, endSet);
        if (_badges == badges) return;
        _badges = badges;
        SleepBadge.Visibility = sleepSeconds >= 0 ? Visibility.Visible : Visibility.Collapsed;
        SleepBadge.Content = $"Sleep  {PlaybackClock.Format(Math.Max(0, sleepSeconds))}   ×";
        LoopBadge.Visibility = abLoop ? Visibility.Visible : Visibility.Collapsed;
        LoopBadge.Content = endSet ? "A–B loop   ×" : "A set   ×";
    }

    internal void Notify(string message)
    {
        if (!IsVisible) return;
        _notice.Text = message;
        AutomationProperties.SetName(_actionToast, message);
        Fade(_actionToast, 1);
        _noticeTimer.Stop();
        _noticeTimer.Start();
    }

    internal void ClearNotice()
    {
        _noticeTimer.Stop();
        _actionToast.BeginAnimation(OpacityProperty, null);
        _actionToast.Opacity = 0;
    }

    private void SwitchMonitor()
    {
        var displays = System.Windows.Forms.Screen.AllScreens;
        if (displays.Length < 2) { Notify("No other display connected"); return; }
        var current = System.Windows.Forms.Screen.FromHandle(new System.Windows.Interop.WindowInteropHelper(this).Handle);
        int next = (Array.FindIndex(displays, item => item.DeviceName == current.DeviceName) + 1) % displays.Length;
        _owner.PreferMonitor(displays[next].DeviceName);
        FillMonitor();
        Notify($"Switched monitor  ·  {next + 1} of {displays.Length}");
    }
}
