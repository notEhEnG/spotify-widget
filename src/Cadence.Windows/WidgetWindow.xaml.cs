using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Cadence.Core;
using Forms = System.Windows.Forms;

namespace Cadence.Windows;

public partial class WidgetWindow : Window
{
    private readonly bool _demo, _verify;
    private readonly string[] _arguments;
    private readonly SettingsJournal _journal = new(Path.Combine(AppContext.BaseDirectory, "data", "settings.jsonl"));
    private readonly MediaBridge _media = new();
    private readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(7) };
    private readonly LyricsClient _lyrics;
    private readonly PlaybackClock _clock = new();
    private readonly Stopwatch _watch = Stopwatch.StartNew();
    private readonly DispatcherTimer _tick = new(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(33) };
    private readonly DispatcherTimer _saveTimer = new() { Interval = TimeSpan.FromMilliseconds(600) };
    private readonly List<TextBlock> _lyricLines = new();
    private WidgetSettings _settings;
    private MediaSnapshot _snapshot = MediaSnapshot.Empty("Open Spotify desktop and play a song.");
    private LyricDocument? _document;
    private CancellationTokenSource? _lyricRequest;
    private string _trackKey = "";
    private int _activeLine = int.MinValue;
    private byte[]? _artBytes;
    private Forms.NotifyIcon? _tray;
    private HwndSource? _source;
    private bool _hotkeyRegistered, _allowClose, _seeking, _commandBusy, _disposed;
    private string _hotkeyLabel = "Ctrl+Alt+M";
    private int _primaryHotkeyError;
    private int _demoCommands;
    private int _timerTicks;
    private bool _nativeGlassApplied;
    private Window? _settingsWindow;
    private bool SettingsOpen
    {
        get => _settingsWindow?.IsVisible == true;
        set
        {
            if (!value) { _settingsWindow?.Hide(); SettingsClosed(this, EventArgs.Empty); return; }
            if (_settingsWindow is null)
            {
                SettingsHost.Child = null;
                _settingsWindow = new Window
                {
                    Title = "Cadence settings", Content = SettingsPanel, Owner = this, ShowInTaskbar = false,
                    WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, AllowsTransparency = true,
                    Background = Brushes.Transparent, SizeToContent = SizeToContent.WidthAndHeight,
                    ShowActivated = !_verify, WindowStartupLocation = WindowStartupLocation.Manual
                };
                _settingsWindow.Deactivated += (_, _) => SettingsOpen = false;
                _settingsWindow.Closing += (_, args) => { if (!_allowClose) { args.Cancel = true; SettingsOpen = false; } };
            }
            var area = SystemParameters.WorkArea;
            SettingsPanel.MaxHeight = Math.Min(640, area.Height - 24);
            SettingsScroll.MaxHeight = SettingsPanel.MaxHeight - 36;
            SettingsPanel.Measure(new Size(342, SettingsPanel.MaxHeight));
            _settingsWindow.Left = _verify ? -20000 : Math.Clamp(Left + ActualWidth - 362, area.Left + 12, Math.Max(area.Left + 12, area.Right - 354));
            _settingsWindow.Top = _verify ? -20000 : Math.Clamp(Top + 62, area.Top + 12, Math.Max(area.Top + 12, area.Bottom - SettingsPanel.DesiredSize.Height - 12));
            _settingsWindow.Show();
            var dpi = VisualTreeHelper.GetDpi(_settingsWindow);
            var pixels = Forms.Screen.FromHandle(new WindowInteropHelper(_settingsWindow).Handle).WorkingArea;
            SettingsPanel.MaxHeight = Math.Min(640, (pixels.Height - 24) / dpi.DpiScaleY);
            SettingsScroll.MaxHeight = SettingsPanel.MaxHeight - 36;
            _settingsWindow.UpdateLayout();
            if (!_verify) NativeGlass.KeepVisible(_settingsWindow);
            SettingsOpened(this, EventArgs.Empty);
            SettingsButton.Background = new SolidColorBrush(Color.FromArgb(40, 255, 255, 255));
        }
    }
    private readonly List<string> _checks = new();

    public WidgetWindow(bool demo, bool verify, string[] arguments)
    {
        _demo = demo; _verify = verify; _arguments = arguments;
        _lyrics = new(_http);
        _settings = demo || arguments.Contains("--probe") ? new() : _journal.Load();
        InitializeComponent();
        Width = _settings.Width;
        Topmost = _settings.AlwaysOnTop;
        OnlineMenu.IsChecked = _settings.OnlineLyrics;
        AllAppsMenu.IsChecked = _settings.AllMediaApps;
        ReducedMotionMenu.IsChecked = _settings.ReducedMotion;
        UpdatePin();
        ApplyMode(_settings.Mode, false);
        BuildLyricLines();
        _tick.Interval = TimeSpan.FromMilliseconds(_settings.ReducedMotion ? 200 : 33);
        if (_verify || arguments.Contains("--probe")) { ShowActivated = false; Left = -20000; Top = -20000; }
        _tick.Tick += (_, _) => { _timerTicks++; RenderPosition(); };
        _saveTimer.Tick += async (_, _) => { _saveTimer.Stop(); await SaveSettingsAsync(); };
        _media.Changed += snapshot => Dispatcher.BeginInvoke(() => { if (!_disposed) ApplySnapshot(snapshot); });
        Loaded += OnLoaded;
        IsVisibleChanged += (_, _) => { if (IsVisible && !_disposed) _tick.Start(); else _tick.Stop(); };
        LocationChanged += (_, _) => ScheduleSave();
        SizeChanged += (_, _) => ScheduleSave();
        SizeChanged += (_, _) => { UpdateSurfaceClip(); UpdateDensity(); };
        Closing += OnClosing;
    }
    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        var handle = new WindowInteropHelper(this).Handle;
        _source = HwndSource.FromHwnd(handle);
        _source?.AddHook(WindowProc);
        if (!_verify && !_arguments.Contains("--probe")) RegisterShortcut();
        int corners = 2;
        _ = DwmSetWindowAttribute(handle, 33, ref corners, sizeof(int));
        ApplyNativeGlass();
    }
    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (_verify || _arguments.Contains("--probe")) { ShowActivated = false; Left = -20000; Top = -20000; }
        else
        {
            var work = SystemParameters.WorkArea;
            Left = _settings.Left ?? work.Right - Width - 28;
            Top = _settings.Top ?? work.Bottom - Height - 28;
            KeepOnScreen();
            CreateTray();
        }
        _tick.Start();
        if (_demo) ApplyDemo(); else _media.Start(_settings.AllMediaApps);
        if (!_hotkeyRegistered && !_verify && !_arguments.Contains("--probe")) ShortcutLabel.Text = "Restore from the tray icon";
        if (_verify)
        {
            try { await VerifyUiAsync(); }
            catch (Exception error) { WriteVerificationFailure(error); await QuitAsync(1); }
        }
        else if (_arguments.Contains("--probe")) await ProbeAsync();
        else if (_arguments.Contains("--verify-drag"))
        {
            try { await VerifyDesktopDragAsync(); }
            catch (Exception error) { WriteVerificationFailure(error); await QuitAsync(1); }
        }
    }
    private void KeepOnScreen()
    {
        var virtualBounds = new Rect(SystemParameters.VirtualScreenLeft, SystemParameters.VirtualScreenTop, SystemParameters.VirtualScreenWidth, SystemParameters.VirtualScreenHeight);
        if (!virtualBounds.IntersectsWith(new Rect(Left, Top, Width, Height)))
        {
            var area = SystemParameters.WorkArea;
            Left = area.Right - Width - 28; Top = area.Bottom - Height - 28;
        }
        // Always leave the drag strip accessible on the virtual desktop.
        Left = Math.Clamp(Left, virtualBounds.Left - Width + 100, virtualBounds.Right - 100);
        Top = Math.Clamp(Top, virtualBounds.Top, virtualBounds.Bottom - 40);
    }
    private void BuildLyricLines()
    {
        for (int i = 0; i < 7; i++)
        {
            var text = new TextBlock { TextWrapping = TextWrapping.Wrap, TextTrimming = TextTrimming.CharacterEllipsis, Height = i == 3 ? 60 : 26,
                FontSize = i == 3 ? 23 : 14, FontWeight = i == 3 ? FontWeights.SemiBold : FontWeights.Normal,
                Foreground = Brushes.White, Opacity = i == 3 ? 1 : i is 2 or 4 ? 0.48 : 0.23,
                Margin = new Thickness(2, 3, 2, 3), VerticalAlignment = VerticalAlignment.Center };
            _lyricLines.Add(text); SyncedLines.Children.Add(text);
        }
    }
    private void ApplySnapshot(MediaSnapshot snapshot)
    {
        _snapshot = snapshot;
        _clock.Update(snapshot.Position, snapshot.Duration, snapshot.Playing, _watch.Elapsed.TotalSeconds);
        TrackTitle.Text = snapshot.HasTrack ? snapshot.Title : "Your music, within reach.";
        TrackTitle.ToolTip = TrackTitle.Text;
        ArtistName.Text = snapshot.HasTrack ? snapshot.Artist : snapshot.Message;
        ArtistName.ToolTip = snapshot.Artist;
        AlbumName.Text = snapshot.Album;
        AlbumName.ToolTip = snapshot.Album;
        SourceLabel.Text = _demo ? "DEMO" : snapshot.Source.Contains("spotify", StringComparison.OrdinalIgnoreCase) ? "SPOTIFY" : _settings.AllMediaApps && snapshot.HasTrack ? "MEDIA" : "SPOTIFY";
        PreviousButton.IsEnabled = snapshot.CanPrevious;
        NextButton.IsEnabled = snapshot.CanNext;
        PlayButton.IsEnabled = snapshot.CanToggle;
        ProgressSlider.IsEnabled = snapshot.CanSeek;
        PlayGlyph.Data = Geometry.Parse(snapshot.Playing ? "M7,4 H11 V20 H7 Z M15,4 H19 V20 H15 Z" : "M8,4 L21,12 L8,20 Z");
        AutomationProperties.SetName(PlayButton, snapshot.Playing ? "Pause" : "Play");
        if (!ReferenceEquals(_artBytes, snapshot.Artwork))
        {
            _artBytes = snapshot.Artwork;
            BitmapImage? art = null;
            if (_artBytes is { Length: > 0 })
            {
                try
                {
                    using var stream = new MemoryStream(_artBytes);
                    art = new BitmapImage(); art.BeginInit(); art.CacheOption = BitmapCacheOption.OnLoad; art.DecodePixelWidth = 512;
                    art.StreamSource = stream; art.EndInit(); art.Freeze();
                }
                catch (Exception error) when (error is NotSupportedException or ArgumentException or IOException or FileFormatException) { art = null; }
            }
            SmallArtwork.Source = LargeArtwork.Source = BackdropArtwork.Source = art;
            UpdateBackdrop();
            if (art is not null && !_settings.ReducedMotion && IsVisible)
            {
                var fade = new DoubleAnimation(0.35, 1, TimeSpan.FromMilliseconds(180));
                SmallArtwork.BeginAnimation(OpacityProperty, fade); LargeArtwork.BeginAnimation(OpacityProperty, fade);
            }
        }
        var track = new TrackIdentity(snapshot.Title, snapshot.Artist, snapshot.Album, snapshot.Duration);
        if (track.Key != _trackKey)
        {
            _trackKey = track.Key;
            _document = null;
            _activeLine = int.MinValue;
            _lyricRequest?.Cancel();
            _lyricRequest?.Dispose(); _lyricRequest = null;
            ShowLyricsEmpty(snapshot.HasTrack ? "A little closer to the song." : "Waiting for your music.", snapshot.HasTrack ? "Enable lyrics in settings or open a local LRC file." : snapshot.Message);
            if (_settings.OnlineLyrics && snapshot.HasTrack && IsVisible && !_demo) _ = LoadOnlineLyricsAsync(track);
        }
        StatusText.Text = "";
        StatusText.Visibility = Visibility.Collapsed;
        RenderPosition();
    }
    private void RenderPosition()
    {
        double position = _clock.Position(_watch.Elapsed.TotalSeconds);
        if (!_seeking) { ProgressSlider.Maximum = Math.Max(1, _clock.Duration); ProgressSlider.Value = position; }
        ElapsedText.Text = PlaybackClock.Format(_seeking ? ProgressSlider.Value : position);
        DurationText.Text = PlaybackClock.Format(_clock.Duration);
        OffsetLabel.Text = _settings.LyricOffsetSeconds.ToString("+0.0;-0.0;0.0", System.Globalization.CultureInfo.InvariantCulture) + "s";
        if (_document?.IsSynced == true && LyricsArea.Visibility == Visibility.Visible)
        {
            int active = _document.ActiveIndex(position - _settings.LyricOffsetSeconds);
            if (active != _activeLine)
            {
                _activeLine = active;
                int center = Math.Max(0, active);
                for (int i = 0; i < 7; i++)
                {
                    int index = center + i - 3;
                    _lyricLines[i].Text = index >= 0 && index < _document.Lines.Count ? (string.IsNullOrWhiteSpace(_document.Lines[index].Text) ? "♪" : _document.Lines[index].Text) : "";
                    if (i == 3) _lyricLines[i].Opacity = active < 0 ? 0.48 : 1;
                }
                if (!_settings.ReducedMotion && IsVisible)
                {
                    var translate = new TranslateTransform(); SyncedLines.RenderTransform = translate;
                    translate.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(8, 0, TimeSpan.FromMilliseconds(170)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
                }
            }
        }
    }
    private async Task LoadOnlineLyricsAsync(TrackIdentity track)
    {
        if (!_settings.OnlineLyrics || _demo) return;
        _lyricRequest?.Cancel(); _lyricRequest?.Dispose();
        var cancellation = _lyricRequest = new CancellationTokenSource();
        ShowLyricsEmpty("Finding the words…", "Looking for a matching recording on LRCLIB.");
        LyricSource.Text = "Connecting to LRCLIB…";
        try
        {
            var result = await _lyrics.GetAsync(track, cancellation.Token);
            if (cancellation.IsCancellationRequested || track.Key != _trackKey || !_settings.OnlineLyrics || _disposed) return;
            SetDocument(result.Document, result.Status);
        }
        catch (OperationCanceledException) { }
    }
    private void ShowLyricsEmpty(string title, string description)
    {
        SyncedLines.Visibility = PlainScroll.Visibility = Visibility.Collapsed;
        LyricsEmpty.Visibility = Visibility.Visible;
        LyricsEmptyTitle.Text = title; LyricsEmptyDescription.Text = description;
        EnableLyricsButton.Visibility = _settings.OnlineLyrics || !_snapshot.HasTrack || _demo ? Visibility.Collapsed : Visibility.Visible;
        LyricSource.Text = _settings.OnlineLyrics ? "LRCLIB · optional lyrics source" : "Online lyrics are off";
    }
    private void SetDocument(LyricDocument? document, string status)
    {
        _document = document; _activeLine = int.MinValue; LyricSource.Text = status;
        if (document?.IsSynced == true)
        {
            LyricsEmpty.Visibility = PlainScroll.Visibility = Visibility.Collapsed;
            SyncedLines.Visibility = Visibility.Visible;
        }
        else if (!string.IsNullOrWhiteSpace(document?.PlainText))
        {
            LyricsEmpty.Visibility = SyncedLines.Visibility = Visibility.Collapsed;
            PlainScroll.Visibility = Visibility.Visible; PlainLyrics.Text = document.PlainText; PlainScroll.ScrollToTop();
        }
        else ShowLyricsEmpty(document?.Instrumental == true ? "Just the music." : "Lyrics aren’t available.", status);
        LyricSource.Text = status;
        RenderPosition();
    }
    private async void LoadLocalLyrics(object sender, RoutedEventArgs e)
    {
        var picker = new Microsoft.Win32.OpenFileDialog { Filter = "Lyrics|*.lrc;*.txt|All files|*.*", CheckFileExists = true };
        if (picker.ShowDialog(this) != true) return;
        string key = _trackKey;
        try
        {
            if (new FileInfo(picker.FileName).Length > 1_000_000) { ShowNotice("Choose a lyrics file smaller than 1 MB."); return; }
            string text = await File.ReadAllTextAsync(picker.FileName);
            if (key != _trackKey) { ShowNotice("The song changed. Load the lyrics again for this track."); return; }
            _lyricRequest?.Cancel(); SetDocument(LrcParser.Parse(text), "Local lyrics · this track only");
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { ShowNotice("Couldn’t read that lyrics file."); }
    }
    private void ApplyMode(string mode, bool save = true)
    {
        _settings = _settings with { Mode = mode };
        bool mini = mode == "Mini", artwork = mode == "Artwork";
        LyricsArea.Visibility = mode == "Lyrics" ? Visibility.Visible : Visibility.Collapsed;
        LargeArtBorder.Visibility = artwork ? Visibility.Visible : Visibility.Collapsed;
        ModesBorder.Visibility = Visibility.Collapsed;
        ModesRow.Height = new GridLength(0);
        SmallArtColumn.Width = new GridLength(artwork ? 0 : mini && Width < 440 ? 86 : 112);
        SmallArtBorder.Visibility = artwork ? Visibility.Collapsed : Visibility.Visible;
        SmallArtBorder.Width = SmallArtBorder.Height = mini && Width < 440 ? 72 : 90;
        SmallArtwork.Clip = new RectangleGeometry(new Rect(0, 0, SmallArtBorder.Width, SmallArtBorder.Height), 15, 15);
        LargeArtwork.Clip = new RectangleGeometry(new Rect(0, 0, 250, 250), 18, 18);
        MetadataGrid.Height = mini && Width < 440 ? 74 : 94;
        MetadataGrid.Margin = mini ? new Thickness(0, 20, 0, 16) : new Thickness(0, 20, 0, 18);
        TrackTitle.FontSize = mini && Width < 440 ? 21 : 27;
        ArtistName.FontSize = mini && Width < 440 ? 15 : 18;
        AlbumName.Visibility = mini ? Visibility.Collapsed : Visibility.Visible;
        MiniModeButton.Background = mode == "Mini" ? new SolidColorBrush(Color.FromArgb(36, 255, 255, 255)) : Brushes.Transparent;
        ArtworkModeButton.Background = artwork ? new SolidColorBrush(Color.FromArgb(36, 255, 255, 255)) : Brushes.Transparent;
        LyricsModeButton.Background = mode == "Lyrics" ? new SolidColorBrush(Color.FromArgb(36, 255, 255, 255)) : Brushes.Transparent;
        SettingsMiniButton.Background = MiniModeButton.Background;
        SettingsArtworkButton.Background = ArtworkModeButton.Background;
        SettingsLyricsButton.Background = LyricsModeButton.Background;
        MinHeight = mini ? 350 : artwork ? 740 : 700;
        Height = MinHeight;
        UpdateDensity();
        UpdateBackdrop();
        if (IsLoaded && !_verify && !_arguments.Contains("--probe")) KeepOnScreen();
        _activeLine = int.MinValue;
        RenderPosition();
        if (save) ScheduleSave();
    }
    private void UpdateDensity()
    {
        if (SmallArtBorder is null) return;
        bool mini = _settings.Mode == "Mini", narrow = Width < 440;
        SmallArtColumn.Width = new GridLength(_settings.Mode == "Artwork" ? 0 : mini && narrow ? 86 : 112);
        SmallArtBorder.Width = SmallArtBorder.Height = mini && narrow ? 72 : 90;
        SmallArtwork.Clip = new RectangleGeometry(new Rect(0, 0, SmallArtBorder.Width, SmallArtBorder.Height), 15, 15);
        MetadataGrid.Height = mini && narrow ? 74 : 94;
        TrackTitle.FontSize = mini && narrow ? 21 : 27;
        ArtistName.FontSize = mini && narrow ? 15 : 18;
        ContentGrid.Margin = new Thickness(narrow ? 20 : 26, 15, narrow ? 20 : 26, 19);
        SourceLabel.Visibility = narrow ? Visibility.Collapsed : Visibility.Visible;
    }
    private void UpdateSurfaceClip()
    {
        if (GlassSurface is not null) GlassSurface.Clip = new RectangleGeometry(new Rect(0, 0, Math.Max(0, FrameBorder.ActualWidth - 2), Math.Max(0, FrameBorder.ActualHeight - 2)), 21, 21);
    }
    private void ApplyNativeGlass()
    {
        _nativeGlassApplied = NativeGlass.Apply(this);
        GlassTint.Opacity = _nativeGlassApplied ? 0.82 : 1;
    }
    private void BackgroundClicked(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is not string style) return;
        _settings = _settings with { BackgroundStyle = style };
        UpdateBackdrop(); ScheduleSave();
    }
    private void UpdateBackdrop()
    {
        BackdropArtwork.Visibility = _settings.BackgroundStyle == "Album" && BackdropArtwork.Source is not null ? Visibility.Visible : Visibility.Collapsed;
        BackgroundGlassButton.Background = _settings.BackgroundStyle == "Glass" ? new SolidColorBrush(Color.FromArgb(40, 255, 255, 255)) : Brushes.Transparent;
        BackgroundAlbumButton.Background = _settings.BackgroundStyle == "Album" ? new SolidColorBrush(Color.FromArgb(40, 255, 255, 255)) : Brushes.Transparent;
    }
    private void ShowNotice(string message) { StatusText.Text = message; StatusText.Visibility = Visibility.Visible; }
    private void ModeClicked(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is string mode) ApplyMode(mode);
    }
    private void UpdatePin()
    {
        PinButton.Content = "\uE718";
        PinButton.Background = _settings.AlwaysOnTop ? new SolidColorBrush(Color.FromArgb(55, 155, 239, 181)) : Brushes.Transparent;
        PinButton.Foreground = _settings.AlwaysOnTop ? (Brush)FindResource("AccentBrush") : (Brush)FindResource("MutedBrush");
    }
    private void TogglePin(object sender, RoutedEventArgs e)
    {
        _settings = _settings with { AlwaysOnTop = !_settings.AlwaysOnTop }; Topmost = _settings.AlwaysOnTop; UpdatePin(); ScheduleSave();
    }
    private void OpenSettings(object sender, RoutedEventArgs e)
    {
        SettingsOpen = true;
    }
    private void CloseSettings(object sender, RoutedEventArgs e) => SettingsOpen = false;
    private void SettingsClosed(object? sender, EventArgs e) { SettingsButton.Background = Brushes.Transparent; }
    private void SettingsOpened(object? sender, EventArgs e)
    {
        SettingsPanel.MoveFocus(new TraversalRequest(FocusNavigationDirection.First));
        if (!_settings.ReducedMotion) SettingsPanel.BeginAnimation(OpacityProperty, new DoubleAnimation(0.9, 1, TimeSpan.FromMilliseconds(120)));
    }
    private void SettingsKeyDown(object sender, KeyEventArgs e) { if (e.Key == Key.Escape) { SettingsOpen = false; SettingsButton.Focus(); e.Handled = true; } }
    private void OnlineChanged(object sender, RoutedEventArgs e)
    {
        _settings = _settings with { OnlineLyrics = OnlineMenu.IsChecked == true };
        _lyricRequest?.Cancel();
        if (_settings.OnlineLyrics && _snapshot.HasTrack) _ = LoadOnlineLyricsAsync(CurrentTrack());
        else { _document = null; ShowLyricsEmpty("A little closer to the song.", "Online lyrics are off. Load your own LRC file from settings."); }
        ScheduleSave();
    }
    private void EnableLyricsClicked(object sender, RoutedEventArgs e) { SettingsOpen = true; OnlineMenu.Focus(); }
    private void RetryLyrics(object sender, RoutedEventArgs e) { if (_snapshot.HasTrack && _settings.OnlineLyrics) _ = LoadOnlineLyricsAsync(CurrentTrack()); }
    private TrackIdentity CurrentTrack() => new(_snapshot.Title, _snapshot.Artist, _snapshot.Album, _snapshot.Duration);
    private void AllAppsChanged(object sender, RoutedEventArgs e) { _settings = _settings with { AllMediaApps = AllAppsMenu.IsChecked == true }; if (!_demo) _media.SetAllMedia(_settings.AllMediaApps); ScheduleSave(); }
    private void ReducedMotionChanged(object sender, RoutedEventArgs e)
    {
        _settings = _settings with { ReducedMotion = ReducedMotionMenu.IsChecked == true };
        _tick.Interval = TimeSpan.FromMilliseconds(_settings.ReducedMotion ? 200 : 33);
        if (_settings.ReducedMotion) { SmallArtwork.BeginAnimation(OpacityProperty, null); LargeArtwork.BeginAnimation(OpacityProperty, null); SyncedLines.RenderTransform = Transform.Identity; }
        ScheduleSave();
    }
    private void OffsetEarlier(object sender, RoutedEventArgs e) => AdjustOffset(-0.5);
    private void OffsetLater(object sender, RoutedEventArgs e) => AdjustOffset(0.5);
    private void AdjustOffset(double amount) { _settings = (_settings with { LyricOffsetSeconds = _settings.LyricOffsetSeconds + amount }).Sanitize(); _activeLine = int.MinValue; RenderPosition(); ScheduleSave(); }
    private async Task SendCommandAsync(string command, double seconds = 0)
    {
        if (_commandBusy) return;
        _commandBusy = true;
        try
        {
            if (_demo)
            {
                _demoCommands++;
                if (command == "toggle") ApplySnapshot(_snapshot with { Playing = !_snapshot.Playing, Position = _clock.Position(_watch.Elapsed.TotalSeconds) });
                if (command == "seek") ApplySnapshot(_snapshot with { Position = seconds });
            }
            else if (!await _media.CommandAsync(command, seconds)) ShowNotice("The media app didn’t accept that control. Try again.");
        }
        finally { _commandBusy = false; }
    }
    private async void PlayClicked(object sender, RoutedEventArgs e) => await SendCommandAsync("toggle");
    private async void NextClicked(object sender, RoutedEventArgs e) => await SendCommandAsync("next");
    private async void PreviousClicked(object sender, RoutedEventArgs e) => await SendCommandAsync("previous");
    private void SeekStarted(object sender, MouseButtonEventArgs e) { _seeking = true; }
    private async void SeekEnded(object sender, MouseButtonEventArgs e) => await FinishSeekAsync();
    private async void SeekCaptureLost(object sender, MouseEventArgs e) => await FinishSeekAsync();
    private async Task FinishSeekAsync() { if (!_seeking) return; _seeking = false; if (_snapshot.CanSeek) await SendCommandAsync("seek", ProgressSlider.Value); }
    private async void SeekKeyDown(object sender, KeyEventArgs e)
    {
        if (!_snapshot.CanSeek || e.Key is not (Key.Left or Key.Right or Key.Home or Key.End)) return;
        e.Handled = true;
        double position = _clock.Position(_watch.Elapsed.TotalSeconds);
        double next = e.Key switch { Key.Home => 0, Key.End => _clock.Duration, Key.Left => position - 5, _ => position + 5 };
        await SendCommandAsync("seek", Math.Clamp(next, 0, _clock.Duration));
    }
    private async void WindowKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape) { if (SettingsOpen) SettingsOpen = false; else HideWidget(); e.Handled = true; }
        else if (e.Key == Key.Space && Keyboard.FocusedElement is not Slider && Keyboard.FocusedElement is not System.Windows.Controls.Primitives.ButtonBase && _snapshot.CanToggle) { await SendCommandAsync("toggle"); e.Handled = true; }
        else if (e.Key == Key.L && Keyboard.Modifiers == ModifierKeys.Control) { ApplyMode("Lyrics"); e.Handled = true; }
    }
    private void DragHeader(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Left || SettingsOpen || e.OriginalSource is DependencyObject target && FindButtonParent(target)) return;
        e.Handled = true;
        try { DragMove(); } catch (InvalidOperationException) { }
    }
    private static bool FindButtonParent(DependencyObject target)
    {
        for (DependencyObject? node = target; node is not null; node = node is Visual ? VisualTreeHelper.GetParent(node) : LogicalTreeHelper.GetParent(node))
            if (node is System.Windows.Controls.Primitives.ButtonBase or Slider or ScrollViewer or TextBox or System.Windows.Controls.Primitives.Thumb) return true;
        return false;
    }
    private void HideClicked(object sender, RoutedEventArgs e) => HideWidget();
    private void HideWidget() { SettingsOpen = false; _lyricRequest?.Cancel(); Hide(); _tick.Stop(); }
    private void RestoreWidget()
    {
        Show(); if (!_verify && !_arguments.Contains("--probe")) { KeepOnScreen(); Activate(); } _tick.Start();
        if (_document is null && _settings.OnlineLyrics && _snapshot.HasTrack && !_demo) _ = LoadOnlineLyricsAsync(CurrentTrack());
    }
    private void CreateTray()
    {
        var menu = new Forms.ContextMenuStrip();
        menu.Items.Add("Show / hide Cadence", null, (_, _) => { if (IsVisible) HideWidget(); else RestoreWidget(); });
        foreach (string mode in new[] { "Mini", "Artwork", "Lyrics" }) menu.Items.Add(mode + " view", null, (_, _) => { ApplyMode(mode); RestoreWidget(); });
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add("Quit", null, async (_, _) => await QuitAsync());
        var iconStream = GetType().Assembly.GetManifestResourceStream("Cadence.Windows.Assets.Cadence.ico");
        var icon = iconStream is null ? System.Drawing.SystemIcons.Application : new System.Drawing.Icon(iconStream);
        _tray = new Forms.NotifyIcon { Text = "Cadence · " + (_hotkeyRegistered ? _hotkeyLabel : "restore from tray"), Icon = icon, Visible = true, ContextMenuStrip = menu };
        _tray.DoubleClick += (_, _) => RestoreWidget();
    }
    private void RegisterShortcut()
    {
        foreach (var candidate in new[] { (Modifiers: 0x4003u, Label: "Ctrl+Alt+M"), (Modifiers: 0x4007u, Label: "Ctrl+Alt+Shift+M") })
        {
            _hotkeyRegistered = RegisterHotKey(new WindowInteropHelper(this).Handle, 801, candidate.Modifiers, 0x4D);
            if (_hotkeyRegistered) { _hotkeyLabel = candidate.Label; break; }
            if (candidate.Modifiers == 0x4003u) _primaryHotkeyError = Marshal.GetLastWin32Error();
        }
        HideButton.ToolTip = _hotkeyRegistered ? "Hide to tray · " + _hotkeyLabel + " restores" : "Hide to tray · double-click the tray icon to restore";
        ShortcutLabel.Text = _hotkeyRegistered ? _hotkeyLabel : "Restore from the tray icon";
    }
    private IntPtr WindowProc(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (message == 0x0312 && wParam.ToInt32() == 801) { if (IsVisible) HideWidget(); else RestoreWidget(); handled = true; }
        return IntPtr.Zero;
    }
    private void ScheduleSave() { if (_demo || _disposed || !IsLoaded || _arguments.Contains("--probe")) return; _saveTimer.Stop(); _saveTimer.Start(); }
    private async Task SaveSettingsAsync()
    {
        if (_demo || _arguments.Contains("--probe")) return;
        _settings = _settings with { Left = Left, Top = Top, Width = Width };
        try { await _journal.SaveAsync(_settings); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { ShowNotice("Preferences could not be saved. Widget controls still work."); }
    }
    private void OnClosing(object? sender, CancelEventArgs e) { if (!_allowClose) { e.Cancel = true; HideWidget(); } }
    private async void QuitClicked(object sender, RoutedEventArgs e) => await QuitAsync();
    private async Task QuitAsync(int exit = 0)
    {
        if (_disposed) return;
        _disposed = true; _tick.Stop(); _saveTimer.Stop(); _lyricRequest?.Cancel();
        if (!_demo && !_arguments.Contains("--probe")) await SaveSettingsAsync();
        if (_hotkeyRegistered) UnregisterHotKey(new WindowInteropHelper(this).Handle, 801);
        _source?.RemoveHook(WindowProc); _tray?.Dispose();
        await _media.DisposeAsync(); _http.Dispose(); _lyricRequest?.Dispose();
        _allowClose = true; Close(); Application.Current.Shutdown(exit);
    }
    private void ApplyDemo()
    {
        var visual = new DrawingVisual();
        using (var draw = visual.RenderOpen())
        {
            draw.DrawRectangle(new LinearGradientBrush(Color.FromRgb(45, 66, 93), Color.FromRgb(192, 130, 110), 45), null, new Rect(0, 0, 512, 512));
            draw.DrawEllipse(new SolidColorBrush(Color.FromRgb(221, 187, 142)), null, new Point(340, 162), 86, 86);
            draw.DrawEllipse(new SolidColorBrush(Color.FromArgb(220, 44, 60, 77)), null, new Point(188, 540), 390, 262);
            draw.DrawEllipse(new SolidColorBrush(Color.FromArgb(200, 24, 39, 55)), null, new Point(488, 580), 350, 290);
        }
        var bitmap = new RenderTargetBitmap(512, 512, 96, 96, PixelFormats.Pbgra32); bitmap.Render(visual);
        var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = new MemoryStream(); encoder.Save(stream);
        ApplySnapshot(new("The quiet between", "Cadence demo", "A room for listening", "Demo", 24, 186, true, true, true, true, true, stream.ToArray(), ""));
        SetDocument(LrcParser.Parse("[00:00.00]Let the room slow down\n[00:08.00]Leave the rush outside\n[00:16.00]In the quiet between\n[00:24.00]There is time to breathe\n[00:32.00]One small moment stays\n[00:40.00]As the daylight fades\n[00:48.00]Let the music find its way"), "Original demo lyrics · local preview");
    }
    private string VerificationDirectory()
    {
        int flag = Array.IndexOf(_arguments, "--output");
        string folder = flag >= 0 && flag + 1 < _arguments.Length ? _arguments[flag + 1] : Path.Combine(AppContext.BaseDirectory, "output", "qa-" + DateTime.UtcNow.ToString("yyyyMMdd-HHmmss"));
        Directory.CreateDirectory(folder); return folder;
    }
    private void Screenshot(string directory, string name)
    {
        UpdateLayout();
        var bitmap = new RenderTargetBitmap((int)Math.Ceiling(ActualWidth), (int)Math.Ceiling(ActualHeight), 96, 96, PixelFormats.Pbgra32); bitmap.Render(this);
        var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var file = new FileStream(Path.Combine(directory, name + ".png"), FileMode.CreateNew); encoder.Save(file);
    }
    private static void ScreenshotElement(FrameworkElement element, string directory, string name)
    {
        element.UpdateLayout();
        var bitmap = new RenderTargetBitmap((int)Math.Ceiling(element.ActualWidth), (int)Math.Ceiling(element.ActualHeight), 96, 96, PixelFormats.Pbgra32); bitmap.Render(element);
        var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var file = new FileStream(Path.Combine(directory, name + ".png"), FileMode.CreateNew); encoder.Save(file);
    }
    private void Require(bool condition, string description)
    {
        if (!condition) throw new InvalidOperationException(description);
        _checks.Add(description);
    }
    private async Task VerifyUiAsync()
    {
        string directory = VerificationDirectory();
        await Task.Delay(220);
        ApplyMode("Lyrics"); await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.Render);
        Screenshot(directory, "01-lyrics"); Require(SyncedLines.IsVisible, "Synced lyrics visible");
        Require(TrackTitle.Text == "The quiet between", "Fixture track displayed");
        Require(_lyricLines[3].Text == "There is time to breathe", "Current lyric matches interpolated time");
        Require(PlayButton.IsEnabled && NextButton.IsEnabled && PreviousButton.IsEnabled, "Available controls enabled");
        await SendCommandAsync("toggle"); Require(!_snapshot.Playing, "Pause updates demo playback state");
        await SendCommandAsync("seek", 42); Require(Math.Abs(_clock.Position(_watch.Elapsed.TotalSeconds) - 42) < 0.2, "Seek updates demo position");
        Require(_lyricLines[3].Text == "As the daylight fades", "Lyrics follow seek");
        await SendCommandAsync("toggle"); Require(_snapshot.Playing, "Play resumes demo clock");
        ApplyMode("Artwork"); await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.Render);
        Screenshot(directory, "02-artwork"); Require(LargeArtBorder.IsVisible && !LyricsArea.IsVisible, "Artwork mode switches content");
        Require(DurationText.TransformToAncestor(this).Transform(new Point(0, DurationText.ActualHeight)).Y <= ActualHeight - 10, "Artwork timeline remains inside window");
        ApplyMode("Mini"); await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.Render);
        Screenshot(directory, "03-mini"); Require(ActualHeight <= 350 && !LyricsArea.IsVisible && !LargeArtBorder.IsVisible, "Mini mode stays compact");
        Require(DurationText.TransformToAncestor(this).Transform(new Point(0, DurationText.ActualHeight)).Y <= ActualHeight - 10, "Mini timeline remains inside window");
        Require(StatusText.Visibility == Visibility.Collapsed && string.IsNullOrEmpty(StatusText.Text), "Playback and shortcut footer removed");
        Require(BackdropArtwork.IsVisible && ReferenceEquals(BackdropArtwork.Source, SmallArtwork.Source), "Background reuses current Spotify artwork");
        BackgroundGlassButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Require(!BackdropArtwork.IsVisible && _settings.BackgroundStyle == "Glass", "Glass background hides album wallpaper");
        Screenshot(directory, "06-mini-glass");
        BackgroundAlbumButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Require(BackdropArtwork.IsVisible, "Album background restores wallpaper");
        Width = 340; await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.Render);
        Screenshot(directory, "07-mini-narrow");
        Require(SourceLabel.Visibility == Visibility.Collapsed && SmallArtBorder.Width == 72, "Narrow mini view adapts without crowding the header");
        Require(DurationText.TransformToAncestor(this).Transform(new Point(0, DurationText.ActualHeight)).Y < ActualHeight - 10, "Narrow mini timeline remains visible");
        Width = 560; await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.Render);
        OpenSettings(this, new()); await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.Render);
        Require(SettingsOpen && SettingsPanel.ActualWidth > 300, "Styled settings panel opens in Mini view");
        ScreenshotElement(SettingsPanel, directory, "08-settings");
        ReducedMotionMenu.IsChecked = true; ReducedMotionMenu.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        Require(_settings.ReducedMotion && _tick.Interval.TotalMilliseconds == 200, "Reduce motion switch updates timer");
        AllAppsMenu.IsChecked = true; AllAppsMenu.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        Require(_settings.AllMediaApps, "Other media apps switch updates preference");
        AllAppsMenu.IsChecked = false; AllAppsMenu.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        OnlineMenu.IsChecked = true; OnlineMenu.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        Require(_settings.OnlineLyrics, "Online lyrics switch updates explicit opt-in preference");
        OnlineMenu.IsChecked = false; OnlineMenu.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        ReducedMotionMenu.IsChecked = false; ReducedMotionMenu.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        CloseSettings(this, new()); Require(!SettingsOpen, "Settings panel closes without hiding widget");
        Require(!FindButtonParent(SmallArtwork) && !FindButtonParent(TrackTitle) && !FindButtonParent(ArtistName), "Mini artwork and song details accept dragging");
        Require(!FindButtonParent(GlassSurface), "Empty glass surface accepts dragging");
        Require(FindButtonParent(PlayGlyph) && FindButtonParent(ProgressSlider), "Dragging excludes playback buttons and seeking");
        Require(FindButtonParent(OnlineMenu), "Dragging excludes settings switches");
        HideWidget(); Require(!IsVisible && !_tick.IsEnabled, "Hiding stops animation timer");
        RestoreWidget(); Require(IsVisible && _tick.IsEnabled, "Restore restarts animation timer");
        bool top = Topmost; TogglePin(this, new()); Require(Topmost != top, "Always-on-top toggles");
        ApplyMode("Lyrics"); SetDocument(new([], "Original unsynced demo line.\nThe words stay readable without timestamps."), "Local plain-text fixture");
        await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.Render); Screenshot(directory, "04-plain-lyrics");
        Require(PlainScroll.IsVisible && !SyncedLines.IsVisible, "Unsynced lyrics fall back to readable text");
        SetDocument(new([], Instrumental: true), "Instrumental fixture"); Require(LyricsEmptyTitle.Text == "Just the music.", "Instrumental state is explicit");
        ApplySnapshot(MediaSnapshot.Empty("Open Spotify desktop and play a song."));
        await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.Render); Screenshot(directory, "05-waiting");
        Require(!PlayButton.IsEnabled && !NextButton.IsEnabled && !ProgressSlider.IsEnabled, "No-session controls disabled");
        Require(SmallArtwork.Source is null && LargeArtwork.Source is null && BackdropArtwork.Source is null && !BackdropArtwork.IsVisible, "Stale artwork and wallpaper cleared on disconnect");
        Require(_document is null, "Stale lyrics cleared on track change");
        ApplyDemo(); _settings = _settings with { ReducedMotion = true }; _activeLine = int.MinValue; RenderPosition();
        Require(_demoCommands == 3, "All verification commands stay in the fake provider");
        Require(!_settings.OnlineLyrics, "Online lyrics off by default");
        Require(!FindButtonParent(new System.Windows.Documents.Run("Header text")), "Header drag accepts non-visual text content");
        foreach (var button in new[] { PlayButton, NextButton, PreviousButton, HideButton, SettingsButton, PinButton })
            Require(!string.IsNullOrWhiteSpace(AutomationProperties.GetName(button)), "Accessible button: " + button.Name);
        Require(StatusText.Visibility == Visibility.Collapsed, "Routine status footer stays hidden");
        Require(ElapsedText.TransformToAncestor(this).Transform(new Point(0, 0)).Y < ActualHeight, "Progress remains visible");
        await File.WriteAllTextAsync(Path.Combine(directory, "ui-verification.json"), JsonSerializer.Serialize(new { status = "PASS", checks = _checks, screenshotMethod = "Actual WPF visual rendered offscreen", liveSpotifyCommandsSent = 0, networkLyricsRequestsSent = 0 }, new JsonSerializerOptions { WriteIndented = true }));
        await QuitAsync();
    }
    private async Task ProbeAsync()
    {
        string directory = VerificationDirectory();
        for (int i = 0; i < 16 && !_snapshot.HasTrack; i++) await Task.Delay(500);
        if (_snapshot.HasTrack) await Task.Delay(500); // Allow asynchronous artwork to complete after text.
        RegisterShortcut();
        CreateTray();
        bool trayVisible = _tray?.Visible == true;
        var trayItem = _tray?.ContextMenuStrip?.Items[0] as Forms.ToolStripMenuItem;
        trayItem?.PerformClick();
        bool trayHideWorked = !IsVisible && !_tick.IsEnabled;
        int beforeHidden = _timerTicks;
        await Task.Delay(250);
        bool hiddenTimerStopped = _timerTicks == beforeHidden;
        trayItem?.PerformClick();
        bool trayRestoreWorked = IsVisible && _tick.IsEnabled;
        bool hotkeyHideWorked = false, hotkeyRestoreWorked = false;
        if (_hotkeyRegistered)
        {
            PostMessage(new WindowInteropHelper(this).Handle, 0x0312, new IntPtr(801), IntPtr.Zero);
            await Task.Delay(100); hotkeyHideWorked = !IsVisible;
            PostMessage(new WindowInteropHelper(this).Handle, 0x0312, new IntPtr(801), IntPtr.Zero);
            await Task.Delay(100); hotkeyRestoreWorked = IsVisible;
        }
        await File.WriteAllTextAsync(Path.Combine(directory, "live-probe.json"), JsonSerializer.Serialize(new { connected = _snapshot.HasTrack, source = _snapshot.Source,
            hasArtist = !string.IsNullOrWhiteSpace(_snapshot.Artist), hasAlbum = !string.IsNullOrWhiteSpace(_snapshot.Album), hasArtwork = _snapshot.Artwork is { Length: > 0 },
            durationPositive = _snapshot.Duration > 0, positionInBounds = _snapshot.Position >= 0 && _snapshot.Position <= _snapshot.Duration,
            _snapshot.Playing, _snapshot.CanToggle, _snapshot.CanNext, _snapshot.CanPrevious, _snapshot.CanSeek,
            message = _snapshot.Message, liveCommandsSent = 0, networkLyricsRequestsSent = 0,
            trayVisible, trayHideWorked, hiddenTimerStopped, trayRestoreWorked,
            hotkeyRegistered = _hotkeyRegistered, hotkeyLabel = _hotkeyLabel, primaryHotkeyError = _primaryHotkeyError, hotkeyHideWorked, hotkeyRestoreWorked,
            workingSetMiB = Math.Round(Process.GetCurrentProcess().WorkingSet64 / 1048576d, 1) }, new JsonSerializerOptions { WriteIndented = true }));
        await QuitAsync(_snapshot.HasTrack ? 0 : 2);
    }
    private async Task VerifyDesktopDragAsync()
    {
        string directory = VerificationDirectory();
        ApplyMode("Mini"); Width = 560;
        Left = SystemParameters.WorkArea.Left + 70; Top = SystemParameters.WorkArea.Top + 70;
        Activate(); Topmost = true; await Task.Delay(500);
        Require(await DesktopDragProbe.DragAsync(this, SmallArtwork), "Actual mouse drag moves Mini window from album artwork");
        Require(await DesktopDragProbe.DragAsync(this, TrackTitle), "Actual mouse drag moves Mini window from track title");
        Require(await DesktopDragProbe.DragAsync(this, GlassSurface, 0.96, 0.48), "Actual mouse drag moves Mini window from empty glass");
        await DesktopDragProbe.ClickAsync(SettingsButton);
        Require(SettingsOpen, "Actual gear click opens settings");
        DesktopDragProbe.CaptureWindow(SettingsPanel, Path.Combine(directory, "desktop-settings.png"));
        await DesktopDragProbe.ClickAsync(BackgroundGlassButton);
        Require(_settings.BackgroundStyle == "Glass" && !BackdropArtwork.IsVisible, $"Actual settings click selects Glass (style={_settings.BackgroundStyle}, open={SettingsOpen}, visible={BackdropArtwork.IsVisible}, {DesktopDragProbe.LastClick})");
        await DesktopDragProbe.ClickAsync(BackgroundAlbumButton);
        Require(_settings.BackgroundStyle == "Album" && BackdropArtwork.IsVisible, "Actual settings click selects Album blur");
        await DesktopDragProbe.ClickAsync(CloseSettingsButton);
        Require(!SettingsOpen, "Actual close button dismisses settings");
        {
            var topLeft = PointToScreen(new Point());
            var bottomRight = PointToScreen(new Point(ActualWidth, ActualHeight));
            using var scaled = new System.Drawing.Bitmap((int)Math.Round(bottomRight.X - topLeft.X), (int)Math.Round(bottomRight.Y - topLeft.Y));
            using (var screen = System.Drawing.Graphics.FromImage(scaled)) screen.CopyFromScreen((int)topLeft.X, (int)topLeft.Y, 0, 0, scaled.Size);
            scaled.Save(Path.Combine(directory, "desktop-mini.png"), System.Drawing.Imaging.ImageFormat.Png);
        }
        await File.WriteAllTextAsync(Path.Combine(directory, "drag-verification.json"), JsonSerializer.Serialize(new { status = "PASS", checks = _checks, nativeGlassApplied = _nativeGlassApplied, liveSpotifyCommandsSent = 0, networkLyricsRequestsSent = 0 }, new JsonSerializerOptions { WriteIndented = true }));
        await QuitAsync();
    }
    private void WriteVerificationFailure(Exception error)
    {
        File.WriteAllText(Path.Combine(VerificationDirectory(), "failure-" + DateTime.UtcNow.Ticks + ".txt"), error.ToString());
    }
    [DllImport("user32.dll", SetLastError = true)] private static extern bool RegisterHotKey(IntPtr hwnd, int id, uint modifiers, uint key);
    [DllImport("user32.dll")] private static extern bool UnregisterHotKey(IntPtr hwnd, int id);
    [DllImport("user32.dll")] private static extern bool PostMessage(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam);
    [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);
}
