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
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Cadence.Core;
using Windows.Media;
using Forms = System.Windows.Forms;

namespace Cadence.Windows;

public partial class WidgetWindow : Window
{
    private readonly bool _demo, _verify;
    internal ModifierKeys? VerificationModifiers => _verify ? ModifierKeys.None : null;
    private readonly string[] _arguments;
    private readonly SettingsJournal _journal = new(Path.Combine(AppContext.BaseDirectory, "data", "settings.jsonl"));
    private readonly MediaBridge _media = new();
    private readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(7) };
    private readonly LocalLyricLibrary? _localLyrics;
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
    private System.Drawing.Icon? _trayIcon;
    private HwndSource? _source;
    private bool _hotkeyRegistered, _allowClose, _seeking, _commandBusy, _disposed;
    private (double Width, double Height, double Position, double Duration, bool ReducedMotion)? _waveFrame;
    private (System.Drawing.Point Pointer, System.Drawing.Point Window)? _dragOrigin;
    private System.Drawing.Point _lastDragPointer;
    private bool _cardMoving;
    private string _hotkeyLabel = "Ctrl+Alt+M";
    private int _primaryHotkeyError;
    private int _demoCommands;
    private bool _alternateDemoTrack;
    private int _timerTicks;
    private const double MiniHeight = 178;
    private const double CompactHeight = 156;
    private const double StripHeight = 68;
    private const double ArtworkHeight = 480;
    private const double LyricsHeight = 528;
    private const double SettingsMaxHeight = 570;
    private Window? _settingsWindow;
    private bool _settingsMoved;
    private bool SettingsOpen
    {
        get => _settingsWindow?.IsVisible == true;
        set
        {
            if (!value) { _settingsWindow?.Hide(); return; }
            if (SettingsOpen) { _settingsWindow!.Activate(); return; }
            RefreshStartupState();
            if (_settingsWindow is null)
            {
                SettingsHost.Child = null;
                _settingsWindow = new Window
                {
                    Title = "Cadence settings", Content = SettingsPanel, Owner = this, ShowInTaskbar = false,
                    WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, AllowsTransparency = true,
                    Background = Brushes.Transparent, SizeToContent = SizeToContent.WidthAndHeight,
                    ShowActivated = !_verify, WindowStartupLocation = WindowStartupLocation.Manual, Topmost = Topmost
                };
                _settingsWindow.Closing += (_, args) =>
                {
                    if (_allowClose) return;
                    args.Cancel = true;
                    Dispatcher.BeginInvoke(() => DismissSettings(true));
                };
            }
            if (!_settingsMoved)
            {
                _settingsWindow.Left = Left;
                _settingsWindow.Top = Top;
                FitSettingsToMonitor(this);
            }
            _settingsWindow.Show();
            FitSettingsToMonitor(_settingsWindow);
            if (!_verify && !_settingsMoved) NativeGlass.PlaceBesideOwner(_settingsWindow, this);
            else if (!_verify) NativeGlass.KeepVisible(_settingsWindow);
            if (!_verify) CloseSettingsButton.Focus();
            if (!_settings.ReducedMotion) SettingsPanel.BeginAnimation(OpacityProperty, new DoubleAnimation(0.9, 1, TimeSpan.FromMilliseconds(120)));
        }
    }
    private readonly List<string> _checks = new();

    public WidgetWindow(bool demo, bool verify, string[] arguments)
    {
        _demo = demo; _verify = verify; _arguments = arguments;
        bool useDiskCache = !demo && !verify && !arguments.Contains("--probe");
        var diskCache = useDiskCache ? new LyricDiskCache(Path.Combine(AppContext.BaseDirectory, "data", "lyrics-cache")) : null;
        _localLyrics = useDiskCache ? new LocalLyricLibrary(Path.Combine(AppContext.BaseDirectory, "data", "lyrics")) : null;
        _settings = demo || arguments.Contains("--probe") ? new() : _journal.Load();
        if (demo && arguments.Contains("--immersive")) _settings = _settings with { Visualizer = "Eclipse" };
        if (demo && arguments.Contains("--bilingual")) _settings = _settings with { Visualizer = "Midnight", LyricInk = "Album" };
        _lyrics = new(_http, diskCache, _localLyrics) { UseDiskCache = useDiskCache && _settings.PersistLyricCache };
        InitializeComponent();
        Title = $"Cadence {typeof(WidgetWindow).Assembly.GetName().Version?.ToString(3)}";
        Topmost = _settings.AlwaysOnTop;
        OnlineMenu.IsChecked = _settings.OnlineLyrics;
        PersistLyricCacheMenu.IsChecked = _settings.PersistLyricCache;
        AudioReactiveMenu.IsChecked = _settings.AudioReactiveWave;
        GhostModeMenu.IsChecked = _settings.GhostMode;
        TrackPeekMenu.IsChecked = _settings.TrackPeekWhenTucked;
        RememberDockMenu.IsChecked = _settings.RememberDock;
        AllAppsMenu.IsChecked = _settings.AllMediaApps;
        ReducedMotionMenu.IsChecked = _settings.ReducedMotion;
        PinMenu.IsChecked = _settings.AlwaysOnTop;
        StartHiddenMenu.IsChecked = _settings.StartHidden;
        InitializeV07Features();
        InitializeWidgetPreferences();
        AddSpotifySettings(SpotifySettingsPanel);
        SyncWaveControls();
        BuildWaveColorChoices();
        AutomationProperties.SetItemStatus(MoreButton, "Collapsed");
        ApplyArtworkAccent(null);
        UpdateTimeDisplayLabel();
        UpdatePin();
        ApplyMode(_settings.Mode, false);
        BuildLyricLines();
        if (_verify || arguments.Contains("--probe")) { ShowActivated = false; Left = -20000; Top = -20000; }
        else if (!_demo && _settings.StartHidden) ShowActivated = false;
        _tick.Tick += (_, _) => { _timerTicks++; RenderPosition(); };
        _saveTimer.Tick += async (_, _) => { _saveTimer.Stop(); await SaveSettingsAsync(); };
        _sleepTick.Tick += async (_, _) => await UpdateSleepTimerAsync(DateTimeOffset.UtcNow);
        _media.Changed += snapshot => Dispatcher.BeginInvoke(() => { if (!_disposed) ApplySnapshot(snapshot); });
        Loaded += OnLoaded;
        IsVisibleChanged += (_, _) => RefreshPlaybackTimer();
        LocationChanged += (_, _) => ScheduleSave();
        SizeChanged += (_, _) => ScheduleSave();
        SizeChanged += (_, _) => UpdateControlsWidth();
        Closing += OnClosing;
    }
    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        var handle = new WindowInteropHelper(this).Handle;
        _source = HwndSource.FromHwnd(handle);
        _source?.AddHook(WindowProc);
        if (!_verify && !_arguments.Contains("--probe") && !_arguments.Contains("--verify-dock"))
        {
            RegisterShortcut();
            RegisterGhostShortcut();
        }
        UpdateGhostWindowStyle();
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
            UpdateLayout();
            NativeGlass.KeepVisible(this);
            if (!_arguments.Contains("--verify-dock")) CreateTray();
        }
        _tick.Start();
        if (_demo) ApplyDemo(); else _media.Start(_settings.AllMediaApps);
        if (!_demo && !_verify && !_arguments.Contains("--probe") && !_arguments.Contains("--verify-dock"))
        {
            if (_settings.RememberDock && _settings.LastDock is "TopPlayer" or "RightTab" && _source is { } src)
            {
                _floatingBounds = new Rect(Left, Top, Width, Height);
                var work = Forms.Screen.FromHandle(src.Handle).WorkingArea;
                DockAt(_settings.LastDock == "TopPlayer" ? DockLayout.TopPlayer : DockLayout.RightTab, work, work.Top + work.Height / 2);
            }
            if (_settings.GhostMode) SetGhostMode(true, save: false);
        }
        if (!_demo && !_arguments.Contains("--probe") && _settings.StartHidden) HideWidget();
        if (!_hotkeyRegistered && !_verify && !_arguments.Contains("--probe")) ShortcutLabel.Text = "Restore from the tray icon";
        if (_verify)
        {
            try { await VerifyUiAsync(); }
            catch (Exception error) { WriteVerificationFailure(error); await QuitAsync(1); }
        }
        else if (_arguments.Contains("--probe")) await ProbeAsync();
        else if (_arguments.Contains("--verify-dock"))
        {
            try { await VerifyNativeDockingAsync(); }
            catch (Exception error) { WriteVerificationFailure(error); await QuitAsync(1); }
        }
        else if (_arguments.Contains("--verify-drag"))
        {
            try { await VerifyDesktopDragAsync(); }
            catch (Exception error) { WriteVerificationFailure(error); await QuitAsync(1); }
        }
        else if (_demo && _arguments.Contains("--immersive")) OpenImmersive();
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
    private void FitExpandedView()
    {
        if (_settings.Mode is "Mini" or "Strip") return;
        UpdateLayout();
        NativeGlass.KeepVisible(this);
    }
    private void BuildLyricLines()
    {
        for (int i = 0; i < 7; i++)
        {
            int slot = i;
            var text = new TextBlock
            {
                TextWrapping = TextWrapping.Wrap, TextTrimming = TextTrimming.CharacterEllipsis, Height = i == 3 ? 60 : 26,
                FontSize = i == 3 ? 23 : 14, FontWeight = i == 3 ? FontWeights.SemiBold : FontWeights.Normal,
                Foreground = Brushes.White, Opacity = i == 3 ? 1 : i is 2 or 4 ? 0.48 : 0.23,
                Margin = new Thickness(2, 3, 2, 3), VerticalAlignment = VerticalAlignment.Center,
                Cursor = Cursors.Hand
            };
            text.MouseEnter += (_, _) =>
            {
                if (text.Tag is int idx && _document?.IsSynced == true && idx >= 0 && idx < _document.Lines.Count && _snapshot.CanSeek)
                    text.Opacity = slot == 3 ? 1 : 0.85;
            };
            text.MouseLeave += (_, _) =>
            {
                text.Opacity = slot == 3 ? (_activeLine < 0 ? 0.48 : 1) : slot is 2 or 4 ? 0.48 : 0.23;
            };
            text.MouseLeftButtonUp += async (_, args) =>
            {
                if (text.Tag is int idx && await SeekToLyricLineAsync(idx)) args.Handled = true;
            };
            _lyricLines.Add(text); SyncedLines.Children.Add(text);
        }
    }

    private async Task<bool> SeekToLyricLineAsync(int lineIndex)
    {
        if (!_snapshot.CanSeek || _document?.IsSynced != true || lineIndex < 0 || lineIndex >= _document.Lines.Count)
            return false;
        double target = Math.Clamp(_document.Lines[lineIndex].Seconds + CurrentLyricOffset, 0, Math.Max(0, _clock.Duration));
        return await SendCommandAsync("seek", target);
    }

    private double CurrentLyricOffset => _settings.EffectiveLyricOffset(_trackKey);
    private void ApplySnapshot(MediaSnapshot snapshot)
    {
        bool playbackChanged = _snapshot.HasTrack && snapshot.HasTrack && _snapshot.Playing != snapshot.Playing;
        bool songChanged = !snapshot.IsSameTrack(_snapshot);
        bool artChanged = !ReferenceEquals(_artBytes, snapshot.Artwork);
        if (songChanged)
            BeginTrackTransition(snapshot.HasTrack && (_snapshot.Title != snapshot.Title || _snapshot.Artist != snapshot.Artist));
        if (songChanged || !snapshot.CanSeek || (_loop is { } activeLoop &&
            (activeLoop.End ?? activeLoop.Start + 2) > snapshot.Duration)) ClearLoop();
        if (_sleep is { } sleep && (!snapshot.HasTrack || sleep.Session.Source != snapshot.Source))
            CancelSleepTimer();
        if (songChanged || !snapshot.CanSeek || snapshot.Duration <= 0)
        {
            _seeking = false;
            if (ProgressSlider.IsMouseCaptured) ProgressSlider.ReleaseMouseCapture();
            SeekPreview.Visibility = Visibility.Collapsed;
        }
        _snapshot = snapshot;
        if (_dockLayout != DockLayout.Floating) RefreshPlaybackTimer();
        UpdateTickInterval();
        _clock.Update(snapshot.Position, snapshot.Duration, snapshot.Playing, _watch.Elapsed.TotalSeconds, snapshot.PlaybackRate);
        LargeArtwork.ToolTip = string.IsNullOrWhiteSpace(snapshot.Album) ? null : snapshot.Album;
        SourceLabel.Text = !snapshot.HasTrack ? "Waiting" : snapshot.Playing ? "Playing" : "Paused";
        PlaybackStatusDot.Opacity = snapshot.Playing && snapshot.HasTrack ? 1 : 0.45;
        AutomationProperties.SetName(SourceLabel, _demo ? "Demo playback: " + SourceLabel.Text : SourceLabel.Text);
        TrackTitle.Text = snapshot.HasTrack ? snapshot.Title : "Waiting for playback";
        TrackArtist.Text = snapshot.HasTrack && !string.IsNullOrWhiteSpace(snapshot.Artist) ? "  ·  " + snapshot.Artist : "";
        TrackLine.ToolTip = snapshot.HasTrack ? TrackTitle.Text + TrackArtist.Text : snapshot.Message;
        PreviousButton.IsEnabled = snapshot.CanPrevious;
        NextButton.IsEnabled = snapshot.CanNext;
        PlayButton.IsEnabled = snapshot.CanToggle;
        ShuffleButton.Visibility = snapshot.ShuffleActive.HasValue ? Visibility.Visible : Visibility.Hidden;
        if (snapshot.ShuffleActive == true) ShuffleButton.SetResourceReference(ForegroundProperty, "CardAccentBrush");
        else ShuffleButton.ClearValue(ForegroundProperty);
        AutomationProperties.SetItemStatus(ShuffleButton, snapshot.ShuffleActive == true ? "On" : "Off");
        UpdateTrackMark();
        ProgressSlider.IsEnabled = snapshot.CanSeek;
        PlayGlyph.Data = Geometry.Parse(snapshot.Playing
            ? "M7,4 H9 Q10,4 10,5 V19 Q10,20 9,20 H7 Q6,20 6,19 V5 Q6,4 7,4 Z M15,4 H17 Q18,4 18,5 V19 Q18,20 17,20 H15 Q14,20 14,19 V5 Q14,4 15,4 Z"
            : "M7,5 Q7,3.5 8.4,4.3 L19.4,11 Q21,12 19.4,13 L8.4,19.7 Q7,20.5 7,19 Z");
        if (playbackChanged && !_settings.ReducedMotion && IsVisible && !_cardMoving)
        {
            var scale = new ScaleTransform();
            PlayGlyphBox.RenderTransform = scale;
            var settle = new DoubleAnimation(0.78, 1, TimeSpan.FromMilliseconds(155))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
                FillBehavior = FillBehavior.Stop
            };
            scale.BeginAnimation(ScaleTransform.ScaleXProperty, settle);
            scale.BeginAnimation(ScaleTransform.ScaleYProperty, settle);
        }
        AutomationProperties.SetName(PlayButton, snapshot.Playing ? "Pause" : "Play");
        AutomationProperties.SetName(DockPlayButton, snapshot.Playing ? "Pause" : "Play");
        DockTrackArtist.Text = snapshot.HasTrack ? snapshot.Artist : "";
        DockTrackArtist.Visibility = string.IsNullOrWhiteSpace(DockTrackArtist.Text) ? Visibility.Collapsed : Visibility.Visible;
        if (artChanged)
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
            BeginArtworkTransition(art);
            LargeArtwork.Source = BackdropArtwork.Source = art;
            ApplyArtworkAccent(art);
            UpdateBackdrop();
        }
        var track = new TrackIdentity(snapshot.Title, snapshot.Artist, snapshot.Album, snapshot.Duration);
        if (track.Key != _trackKey)
        {
            _immersive?.Rhythm.Reset();
            _trackKey = track.Key;
            _document = null;
            _activeLine = int.MinValue;
            _lyricRequest?.Cancel();
            _lyricRequest?.Dispose(); _lyricRequest = null;
            if (!_demo && snapshot.HasTrack && _localLyrics?.TryLoad(track) is { Document: not null } localHit)
            {
                SetDocument(localHit.Document, localHit.Status);
            }
            else
            {
                ShowLyricsEmpty(snapshot.HasTrack ? "A little closer to the song." : "Waiting for your music.", snapshot.HasTrack ? "Enable lyrics in settings or open a local LRC file." : snapshot.Message);
                if (_settings.OnlineLyrics && snapshot.HasTrack && IsVisible && !_demo) _ = LoadOnlineLyricsAsync(track);
            }
        }
        if (songChanged) OnLibraryTrackChanged();
        else if (artChanged) OnLibraryArtworkChanged();
        if (songChanged && snapshot.HasTrack && _dockLayout == DockLayout.RightTab && _immersive is null)
            TriggerEdgePeekIfTucked();
        RefreshAudioCaptureState();
        StatusText.Text = "";
        StatusText.Visibility = Visibility.Collapsed;
        if (_loop is not null) RenderLoopMarkers();
        RenderPosition();
    }
    private void RenderPosition()
    {
        if (_cardMoving) return;
        double position = _clock.Position(_watch.Elapsed.TotalSeconds);
        if (_loop is not null)
        {
            _ = UpdateLoopAsync(position, _watch.Elapsed.TotalSeconds);
            position = _clock.Position(_watch.Elapsed.TotalSeconds);
        }
        if (_immersive is { } scene)
        {
            RenderImmersive(scene, position);
            return;
        }
        if (_dockLayout != DockLayout.Floating)
        {
            if (_dockLayout == DockLayout.TopPlayer)
            {
                RenderDockProgress(position);
            }
            return;
        }
        if (!_seeking) { ProgressSlider.Maximum = Math.Max(1, _clock.Duration); ProgressSlider.Value = position; }
        double shownPosition = _seeking ? ProgressSlider.Value : position;
        ElapsedText.Text = PlaybackClock.Format(shownPosition);
        DurationText.Text = _settings.ShowRemainingTime && _clock.Duration > 0
            ? "−" + PlaybackClock.Format(_clock.Duration - shownPosition)
            : PlaybackClock.Format(_clock.Duration);
        TimeDisplayButton.IsEnabled = _clock.Duration > 0;
        RenderPlaybackWave();
        double effectiveOffset = CurrentLyricOffset;
        OffsetLabel.Text = effectiveOffset.ToString("+0.0;-0.0;0.0", System.Globalization.CultureInfo.InvariantCulture) + "s";
        if (_settings.Mode == "Strip")
        {
            RenderStripContent(position, effectiveOffset);
        }
        if (_document?.IsSynced == true && LyricsArea.Visibility == Visibility.Visible)
        {
            int active = _document.ActiveIndex(position - effectiveOffset);
            if (active != _activeLine)
            {
                _activeLine = active;
                int center = Math.Max(0, active);
                for (int i = 0; i < 7; i++)
                {
                    int index = center + i - 3;
                    bool valid = index >= 0 && index < _document.Lines.Count;
                    _lyricLines[i].Text = valid ? (string.IsNullOrWhiteSpace(_document.Lines[index].Text) ? "♪" : _document.Lines[index].Text) : "";
                    _lyricLines[i].Tag = valid ? index : null;
                    _lyricLines[i].ToolTip = valid && _snapshot.CanSeek
                        ? "Jump to " + PlaybackClock.Format(Math.Clamp(_document.Lines[index].Seconds + effectiveOffset, 0, Math.Max(0, _clock.Duration)))
                        : null;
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

    private void RenderStripContent(double position, double effectiveOffset)
    {
        if (!_snapshot.HasTrack)
        {
            StripActiveLyric.Text = "Waiting for playback";
            StripSubLyric.Text = "Play a song in Spotify";
            StripSubLyric.Visibility = Visibility.Visible;
            return;
        }
        if (_document?.IsSynced == true)
        {
            int idx = _document.ActiveIndex(position - effectiveOffset);
            int shown = Math.Max(0, idx);
            string main = shown < _document.Lines.Count ? _document.Lines[shown].Text : "";
            string next = shown + 1 < _document.Lines.Count ? _document.Lines[shown + 1].Text : "";
            StripActiveLyric.Text = string.IsNullOrWhiteSpace(main) ? "♪  " + _snapshot.Title : main;
            StripSubLyric.Text = string.IsNullOrWhiteSpace(next) ? $"{_snapshot.Title} · {_snapshot.Artist}" : next;
            StripSubLyric.Visibility = Visibility.Visible;
        }
        else
        {
            StripActiveLyric.Text = _snapshot.Title;
            StripSubLyric.Text = _snapshot.Artist;
            StripSubLyric.Visibility = string.IsNullOrWhiteSpace(_snapshot.Artist) ? Visibility.Collapsed : Visibility.Visible;
        }
    }
    private async Task LoadOnlineLyricsAsync(TrackIdentity track, bool refresh = false)
    {
        if (!_settings.OnlineLyrics || _demo || _verify || _disposed) return;
        _lyricRequest?.Cancel(); _lyricRequest?.Dispose();
        var cancellation = _lyricRequest = new CancellationTokenSource();
        ShowLyricsEmpty("Finding the words…", "Searching LRCLIB, NetEase and Lyrics.ovh.");
        LyricSource.Text = "Searching lyrics…";
        try
        {
            var result = await _lyrics.GetAsync(track, cancellation.Token, refresh);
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
        LyricSource.Text = _settings.OnlineLyrics ? "LRCLIB · NetEase · Lyrics.ovh" : "Online lyrics are off";
    }
    private void SetDocument(LyricDocument? document, string status)
    {
        if (_loop is { IsPhrase: true } && !ReferenceEquals(document, _document)) ClearLoop();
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
        if (picker.ShowDialog(SettingsOpen ? _settingsWindow! : this) != true) return;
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
        if (_dockLayout != DockLayout.Floating) RestoreFloatingFromDock();
        bool changed = _settings.Mode != mode;
        if (save) RememberWidth();
        _settings = _settings with { Mode = mode };
        bool mini = mode == "Mini", artwork = mode == "Artwork", strip = mode == "Strip";
        GlassSurface.Visibility = strip ? Visibility.Collapsed : Visibility.Visible;
        StripSurface.Visibility = strip ? Visibility.Visible : Visibility.Collapsed;
        FrameBorder.CornerRadius = strip ? new CornerRadius(20) : new CornerRadius(26);
        LyricsArea.Visibility = mode == "Lyrics" ? Visibility.Visible : Visibility.Collapsed;
        LargeArtBorder.Visibility = artwork ? Visibility.Visible : Visibility.Collapsed;
        ModesBorder.Visibility = Visibility.Collapsed;
        ModesRow.Height = new GridLength(0);
        LargeArtwork.Clip = new RectangleGeometry(new Rect(0, 0, 250, 250), 18, 18);
        MiniModeButton.Background = mini ? new SolidColorBrush(Color.FromArgb(36, 255, 255, 255)) : Brushes.Transparent;
        ArtworkModeButton.Background = artwork ? new SolidColorBrush(Color.FromArgb(36, 255, 255, 255)) : Brushes.Transparent;
        LyricsModeButton.Background = mode == "Lyrics" ? new SolidColorBrush(Color.FromArgb(36, 255, 255, 255)) : Brushes.Transparent;
        UpdateSettingsChoice(SettingsMiniButton, mini);
        UpdateSettingsChoice(SettingsArtworkButton, artwork);
        UpdateSettingsChoice(SettingsLyricsButton, mode == "Lyrics");
        UpdateSettingsChoice(SettingsStripButton, strip);
        MinWidth = strip ? WidgetSettings.MinimumStripWidth : mini ? WidgetSettings.MinimumMiniWidth : 340;
        Width = strip ? _settings.StripWidth : mini ? _settings.MiniWidth : _settings.Width;
        MinHeight = strip ? StripHeight : mini ? (_settings.CompactPlayer ? CompactHeight : MiniHeight) : artwork ? ArtworkHeight : LyricsHeight;
        Height = MinHeight;
        UpdateDensity();
        UpdateBackdrop();
        UpdateTickInterval();
        RefreshAudioCaptureState();
        if (IsLoaded && !_verify && !_arguments.Contains("--probe"))
        {
            KeepOnScreen();
            FitExpandedView();
        }
        _activeLine = int.MinValue;
        RenderPosition();
        if (changed)
        {
            SeekPreview.Visibility = Visibility.Collapsed;
            RevealContent(strip ? StripSurface : artwork ? LargeArtBorder : mini ? (FrameworkElement)TrackLine : LyricsArea);
        }
        if (save) ScheduleSave();
    }
    private void RevealContent(FrameworkElement element)
    {
        if (_settings.ReducedMotion || !IsVisible || _cardMoving) return;
        var duration = TimeSpan.FromMilliseconds(175);
        var slide = new TranslateTransform();
        element.RenderTransform = slide;
        slide.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(5, 0, duration)
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
            FillBehavior = FillBehavior.Stop
        });
        element.BeginAnimation(OpacityProperty, new DoubleAnimation(0.55, 1, duration) { FillBehavior = FillBehavior.Stop });
    }

    private void RenderPlaybackWave()
    {
        var frame = (Width: ProgressSlider.ActualWidth, Height: ProgressSlider.ActualHeight,
            Position: ProgressSlider.Value, Duration: _clock.Duration, ReducedMotion: _settings.ReducedMotion);
        const double start = 9;
        if (!WaveEnabled || !_snapshot.HasTrack ||
            frame.Duration <= 0 || frame.Width <= 2 * start || frame.Height <= 4 || frame.Position <= 0)
        {
            if (_waveFrame is not null) { PlaybackWave.Data = null; WaveBackLayer.Data = null; }
            _waveFrame = null;
            return;
        }
        bool liveSpectrum = _settings.AudioReactiveWave && !_settings.ReducedMotion && !_demo && !_verify &&
            _snapshot.Playing && _spectrum.TryCopyBands(_spectrumBands, out _);
        if (!liveSpectrum && _waveFrame == frame) return;
        _waveFrame = liveSpectrum ? null : frame;

        // Align with the centers of the slider thumb at the start and the current position.
        double baseline = frame.Height / 2;
        double played = (frame.Width - 2 * start) * Math.Clamp(frame.Position / frame.Duration, 0, 1);
        RenderWaveLayers(WaveBackLayer, PlaybackWave, start, baseline, played, frame.Position, liveSpectrum ? _spectrumBands : null);
    }

    internal void RenderWaveLayers(System.Windows.Shapes.Path back, System.Windows.Shapes.Path front,
        double start, double baseline, double played, double position, double[]? bands = null)
    {
        double amplitude = Math.Min(baseline - 1, played / 6) * (_settings.WaveIntensity == "Subtle" ? 0.55 : 1);
        // Under Reduce motion the shape stays steady as the played segment grows.
        double profileWidth = _settings.ReducedMotion ? 132 : played;
        double phase = _settings.ReducedMotion ? 0 : position * 2.9;
        back.Data = BuildWave(start, baseline, played, amplitude, profileWidth, phase + 1.6, bands, 0.85);
        front.Data = BuildWave(start, baseline, played, amplitude * 0.78, profileWidth, phase, bands, 1.0);
    }
    private static StreamGeometry BuildWave(double start, double baseline, double played, double amplitude, double profileWidth, double phase,
        double[]? bands = null, double bandScale = 1.0)
    {
        var wave = new StreamGeometry();
        using (var path = wave.Open())
        {
            path.BeginFigure(new Point(start, baseline), isFilled: true, isClosed: true);
            for (int step = 1; step <= 40; step++)
            {
                double sample = step / 40d;
                double envelope = Math.Sin(sample * Math.PI);
                double crest = 0.64 + 0.27 * Math.Sin(sample * profileWidth / 30 - phase) +
                    0.09 * Math.Sin(sample * profileWidth / 15 + phase * 0.4);
                if (bands is { Length: > 0 })
                {
                    int bIdx = Math.Clamp((int)(sample * (bands.Length - 1)), 0, bands.Length - 1);
                    double audioLift = 0.35 + bands[bIdx] * 0.95 * bandScale;
                    crest = Math.Clamp(crest * 0.45 + audioLift * 0.65, 0.12, 1.25);
                }
                path.LineTo(new Point(start + sample * played, baseline - amplitude * envelope * crest), true, false);
            }
        }
        wave.Freeze();
        return wave;
    }
    private void UpdateDensity()
    {
        bool mini = _settings.Mode == "Mini";
        bool compact = mini && _settings.CompactPlayer;
        MetadataGrid.Height = compact ? 22 : mini ? 27 : 32;
        MetadataGrid.Margin = new Thickness(0, compact ? 3 : mini ? 4 : 8, 0, mini ? 2 : 3);
        TrackLine.FontSize = compact ? 13 : 15;
        ContentGrid.Margin = mini ? new Thickness(18, 4, 18, compact ? 7 : 8) : new Thickness(26, 9, 26, 19);
        HeaderRow.Height = new GridLength(compact ? 26 : mini ? 30 : 34);
        HeaderTint.Height = ContentGrid.Margin.Top + HeaderRow.Height.Value;
        UpdateControlsWidth();
        ControlsPanel.Margin = new Thickness(0, mini ? 1 : 3, 0, 0);
        PreviousButton.Width = NextButton.Width = PreviousButton.Height = NextButton.Height = compact ? 30 : mini ? 35 : 37;
        PreviousGlyph.Width = PreviousGlyph.Height = NextGlyph.Width = NextGlyph.Height = compact ? 16 : 19;
        PlayButton.Width = PlayButton.Height = compact ? 36 : mini ? 42 : 46;
        SeekRow.Height = new GridLength(compact ? 24 : mini ? 26 : 30);
        TimesRow.Height = new GridLength(compact ? 14 : mini ? 16 : 17);
        ElapsedText.FontSize = DurationText.FontSize = 11;
    }
    private void UpdateControlsWidth()
    {
        if (_dockLayout == DockLayout.Floating)
            ControlsPanel.Width = Math.Min(280, Width - (_settings.Mode == "Mini" ? 38 : 54));
    }
    private void SurfaceSizeChanged(object sender, SizeChangedEventArgs e)
    {
        var surface = (FrameworkElement)sender;
        surface.Clip = new RectangleGeometry(new Rect(e.NewSize), 25, 25);
    }
    private void ResizeCornerDragged(object sender, DragDeltaEventArgs e)
    {
        Width = Math.Clamp(Width + e.HorizontalChange, MinWidth, WidgetSettings.MaximumWidth);
        Height = Math.Clamp(Height + e.VerticalChange, MinHeight, Math.Max(MinHeight, SystemParameters.VirtualScreenHeight));
    }
    private void BackgroundClicked(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is not string style) return;
        SetBackground(style);
    }
    private void UpdateBackdrop()
    {
        CardBase.Opacity = ArtworkShade.Opacity = _settings.CardOpacity;
        BackdropArtwork.Visibility = _settings.BackgroundStyle == "Album" && BackdropArtwork.Source is not null ? Visibility.Visible : Visibility.Collapsed;
        BackdropArtwork.Opacity = _settings.Mode == "Mini" ? 1 : 0.76;
        ArtworkShade.Visibility = BackdropArtwork.Visibility;
        OutgoingBackdrop.Visibility = BackdropArtwork.Visibility;
        UpdateSettingsChoice(BackgroundGlassButton, _settings.BackgroundStyle == "Glass");
        UpdateSettingsChoice(BackgroundAlbumButton, _settings.BackgroundStyle == "Album");
    }
    private void ApplyArtworkAccent(BitmapSource? artwork)
    {
        var color = ArtworkPalette.FromCover(artwork);
        Resources["CardAccentColor"] = color;
        Resources["CardAccentBrush"] = new SolidColorBrush(color);
        UpdateWaveColors();
        Resources["CardPlayheadGlowOpacity"] = _settings.ReducedMotion ? 0d : 0.44;
    }
    private void ToggleTimeDisplay(object sender, RoutedEventArgs e)
    {
        _settings = _settings with { ShowRemainingTime = !_settings.ShowRemainingTime };
        UpdateTimeDisplayLabel();
        RenderPosition();
        ScheduleSave();
    }
    private void UpdateTimeDisplayLabel()
    {
        string label = _settings.ShowRemainingTime ? "Show track duration" : "Show time remaining";
        TimeDisplayButton.ToolTip = label;
        AutomationProperties.SetName(TimeDisplayButton, label);
    }
    private void ShowNotice(string message) { StatusText.Text = message; StatusText.Visibility = Visibility.Visible; }
    private void ModeClicked(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is string mode) ApplyMode(mode);
    }
    private void UpdatePin()
    {
        PinButton.Content = "\uE718";
        PinMenu.IsChecked = _settings.AlwaysOnTop;
        PinButton.Background = _settings.AlwaysOnTop ? new SolidColorBrush(Color.FromArgb(55, 155, 239, 181)) : Brushes.Transparent;
        PinButton.Foreground = _settings.AlwaysOnTop ? (Brush)FindResource("AccentBrush") : (Brush)FindResource("MutedBrush");
    }
    private void TogglePin(object sender, RoutedEventArgs e)
    {
        _settings = _settings with { AlwaysOnTop = !_settings.AlwaysOnTop };
        Topmost = _settings.AlwaysOnTop;
        if (_settingsWindow is not null) _settingsWindow.Topmost = Topmost;
        UpdatePin();
        ScheduleSave();
    }
    private void OpenSettings(object sender, RoutedEventArgs e)
    {
        SettingsOpen = true;
    }
    private void CloseSettings(object sender, RoutedEventArgs e) => DismissSettings(true);
    private void DismissSettings(bool returnFocus)
    {
        if (!SettingsOpen) return;
        SettingsOpen = false;
        if (returnFocus && IsVisible && !_verify) { Activate(); MoreButton.Focus(); }
    }
    private void SettingsKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape) return;
        DismissSettings(true);
        e.Handled = true;
    }
    private void DragSettings(object sender, MouseButtonEventArgs e)
    {
        if (_settingsWindow is not { IsVisible: true } window || e.LeftButton != MouseButtonState.Pressed) return;
        var before = new Point(window.Left, window.Top);
        e.Handled = true;
        window.DragMove();
        if (!window.IsVisible || before == new Point(window.Left, window.Top)) return;
        _settingsMoved = true;
        FitSettingsToMonitor(window);
        NativeGlass.KeepVisible(window);
    }
    private void FitSettingsToMonitor(Window window)
    {
        var dpi = VisualTreeHelper.GetDpi(window).DpiScaleY;
        var pixels = Forms.Screen.FromHandle(new WindowInteropHelper(window).Handle).WorkingArea;
        SettingsPanel.MaxHeight = Math.Min(SettingsMaxHeight, (pixels.Height - 24) / dpi);
        _settingsWindow?.UpdateLayout();
    }
    private static void UpdateSettingsChoice(Button button, bool selected)
    {
        if (selected) button.SetResourceReference(Control.BackgroundProperty, "MenuSelectionBrush");
        else button.ClearValue(Control.BackgroundProperty);
        AutomationProperties.SetItemStatus(button, selected ? "Selected" : "Not selected");
    }
    private void OnlineChanged(object sender, RoutedEventArgs e)
    {
        _settings = _settings with { OnlineLyrics = OnlineMenu.IsChecked == true };
        _lyricRequest?.Cancel();
        if (_demo || _verify) return;
        if (_settings.OnlineLyrics && _snapshot.HasTrack) _ = LoadOnlineLyricsAsync(CurrentTrack());
        else if (!_demo && _snapshot.HasTrack && _localLyrics?.TryLoad(CurrentTrack()) is { Document: not null } localHit) SetDocument(localHit.Document, localHit.Status);
        else { _document = null; ShowLyricsEmpty("A little closer to the song.", "Online lyrics are off. Load your own LRC file from settings."); }
        ScheduleSave();
    }
    private void EnableLyricsClicked(object sender, RoutedEventArgs e) { SettingsOpen = true; OnlineMenu.Focus(); }
    private void RetryLyrics(object sender, RoutedEventArgs e) { if (!_demo && !_verify && _snapshot.HasTrack && _settings.OnlineLyrics) _ = LoadOnlineLyricsAsync(CurrentTrack(), refresh: true); }
    private TrackIdentity CurrentTrack() => new(_snapshot.Title, _snapshot.Artist, _snapshot.Album, _snapshot.Duration);
    private void AllAppsChanged(object sender, RoutedEventArgs e) { _settings = _settings with { AllMediaApps = AllAppsMenu.IsChecked == true }; if (!_demo) _media.SetAllMedia(_settings.AllMediaApps); ScheduleSave(); }
    private void ReducedMotionChanged(object sender, RoutedEventArgs e)
        => SetReducedEffects(ReducedMotionMenu.IsChecked == true);
    private void SetReducedEffects(bool reduced)
    {
        _settings = _settings with { ReducedMotion = reduced };
        Resources["CardPlayheadGlowOpacity"] = reduced ? 0d : 0.44;
        ReducedMotionMenu.IsChecked = reduced;
        UpdateTickInterval();
        if (_settings.ReducedMotion) { LargeArtwork.BeginAnimation(OpacityProperty, null); PlayGlyphBox.RenderTransform = Transform.Identity; SyncedLines.RenderTransform = Transform.Identity; }
        if (reduced)
        {
            ClearTrackTransition();
            ClearArtworkTransition();
            foreach (var element in new FrameworkElement[] { TrackLine, LargeArtBorder, LyricsArea, PlaybackToolsLabel, GlassSurface, EdgeTabSurface, TopPlayerSurface, DockDetails })
            {
                element.BeginAnimation(OpacityProperty, null);
                element.RenderTransform = Transform.Identity;
            }
        }
        UpdateBackdrop();
        RefreshAudioCaptureState();
        if (_dockLayout == DockLayout.TopPlayer) RenderPosition();
        else RenderPlaybackWave();
        ScheduleSave();
    }
    private void OffsetEarlier(object sender, RoutedEventArgs e) => AdjustOffset(-0.5);
    private void OffsetLater(object sender, RoutedEventArgs e) => AdjustOffset(0.5);
    private void UpdateTickInterval()
    {
        double interval = _settings.ReducedMotion ? 200
            : _immersive is not null ? (_snapshot.Playing ? 1000d / 40 : 150)
            : _dockLayout != DockLayout.Floating ? 125
            : _snapshot.Playing && WaveEnabled ? 1000d / 60 : 33;
        var cadence = TimeSpan.FromMilliseconds(interval);
        if (_tick.Interval != cadence) _tick.Interval = cadence;
    }
    private void AdjustOffset(double amount)
    {
        double next = Math.Clamp(Math.Round(CurrentLyricOffset + amount, 2), -10, 10);
        var updatedOffsets = new Dictionary<string, double>(_settings.TrackOffsets);
        if (!string.IsNullOrWhiteSpace(_trackKey)) updatedOffsets[_trackKey] = next;
        _settings = (_settings with { LyricOffsetSeconds = next, TrackOffsets = updatedOffsets }).Sanitize();
        _activeLine = int.MinValue;
        RenderPosition();
        ScheduleSave();
    }
    private async Task<bool> SendCommandAsync(string command, double seconds = 0, MediaSnapshot? expected = null)
    {
        if (_commandBusy || _disposed) return false;
        if (command is "next" or "previous") ClearLoop();
        if (command == "seek" && expected is null && _loop is { End: double end } loop &&
            (seconds < loop.Start || seconds >= end)) ClearLoop();
        _commandBusy = true;
        try
        {
            if (_demo)
            {
                _demoCommands++;
                if (command is "next" or "previous")
                {
                    _alternateDemoTrack = !_alternateDemoTrack;
                    ApplyDemo(0);
                }
                if (command == "toggle") ApplySnapshot(_snapshot with { Playing = !_snapshot.Playing, Position = _clock.Position(_watch.Elapsed.TotalSeconds) });
                if (command == "pause")
                    ApplySnapshot(_snapshot with { Playing = false, Position = _clock.Position(_watch.Elapsed.TotalSeconds) });
                if (command == "seek") ApplySnapshot(_snapshot with { Position = seconds });
                if (command == "shuffle" && _snapshot.ShuffleActive is bool active)
                    ApplySnapshot(_snapshot with { ShuffleActive = !active, Position = _clock.Position(_watch.Elapsed.TotalSeconds) });
                if (command == "repeat" && _snapshot.RepeatMode.HasValue)
                    ApplySnapshot(_snapshot with { RepeatMode = (MediaPlaybackAutoRepeatMode)(int)seconds, Position = _clock.Position(_watch.Elapsed.TotalSeconds) });
                if (command == "rate" && _snapshot.CanSetRate)
                    ApplySnapshot(_snapshot with { PlaybackRate = seconds, Position = _clock.Position(_watch.Elapsed.TotalSeconds) });
            }
            else if (!await _media.CommandAsync(command, seconds, expected))
            {
                if (expected is null) ShowNotice("The media app didn't accept that control. Try again.");
                return false;
            }
            return true;
        }
        finally { _commandBusy = false; }
    }
    private async void PlayClicked(object sender, RoutedEventArgs e) => await SendCommandAsync("toggle");
    private async void NextClicked(object sender, RoutedEventArgs e) => await SendCommandAsync("next");
    private async void PreviousClicked(object sender, RoutedEventArgs e) => await SendCommandAsync("previous");
    private async void ShuffleClicked(object sender, RoutedEventArgs e) => await SendCommandAsync("shuffle");
    private void SeekStarted(object sender, MouseButtonEventArgs e)
    {
        if (!_snapshot.CanSeek || !ProgressSlider.CaptureMouse()) return;
        _seeking = true;
        ProgressSlider.Focus();
        MoveSeekThumb(e);
        e.Handled = true;
    }
    private void SeekMoved(object sender, MouseEventArgs e)
    {
        if (_seeking && ProgressSlider.IsMouseCaptured && e.LeftButton == MouseButtonState.Pressed)
            MoveSeekThumb(e);
        else if (ProgressSlider.Template.FindName("PART_Track", ProgressSlider) is Track track)
            ShowSeekPreview(track.ValueFromPoint(e.GetPosition(track)), e.GetPosition(ProgressSlider).X);
    }

    private void SeekLeft(object sender, MouseEventArgs e)
    {
        if (!_seeking) SeekPreview.Visibility = Visibility.Collapsed;
    }

    internal string LyricAtPosition(double position)
    {
        int index = _document?.ActiveIndex(position - CurrentLyricOffset) ?? -1;
        return index >= 0 ? _document!.Lines[index].Text : "";
    }

    private void ShowSeekPreview(double seconds, double pointerX)
    {
        if (!_snapshot.HasTrack || !_snapshot.CanSeek || _clock.Duration <= 0 || !double.IsFinite(seconds))
        {
            SeekPreview.Visibility = Visibility.Collapsed;
            return;
        }
        double target = Math.Clamp(seconds, 0, _clock.Duration);
        PreviewTime.Text = PlaybackClock.Format(target);
        PreviewLyric.Text = LyricAtPosition(target);
        PreviewLyric.Visibility = string.IsNullOrWhiteSpace(PreviewLyric.Text) ? Visibility.Collapsed : Visibility.Visible;
        SeekPreview.Visibility = Visibility.Visible;
        SeekPreview.Measure(new Size(ProgressSlider.ActualWidth, double.PositiveInfinity));
        var size = SeekPreview.DesiredSize;
        Canvas.SetLeft(SeekPreview, Math.Clamp(pointerX - size.Width / 2, 0, Math.Max(0, ProgressSlider.ActualWidth - size.Width)));
        Canvas.SetTop(SeekPreview, ProgressSlider.ActualHeight / 2 - 6 - size.Height);
    }
    private void MoveSeekThumb(MouseEventArgs e)
    {
        if (ProgressSlider.Template.FindName("PART_Track", ProgressSlider) is not Track track) return;
        double value = track.ValueFromPoint(e.GetPosition(track));
        if (double.IsFinite(value)) ProgressSlider.Value = Math.Clamp(value, ProgressSlider.Minimum, ProgressSlider.Maximum);
        ShowSeekPreview(value, e.GetPosition(ProgressSlider).X);
    }
    private async void SeekEnded(object sender, MouseButtonEventArgs e)
    {
        if (!_seeking) return;
        MoveSeekThumb(e);
        e.Handled = true;
        var seek = FinishSeekAsync();
        ProgressSlider.ReleaseMouseCapture();
        await seek;
    }
    private async void SeekCaptureLost(object sender, MouseEventArgs e) => await FinishSeekAsync();
    private async Task FinishSeekAsync()
    {
        if (!_seeking) return;
        _seeking = false;
        SeekPreview.Visibility = Visibility.Collapsed;
        if (_snapshot.CanSeek) await SendCommandAsync("seek", ProgressSlider.Value);
    }
    private async void SeekKeyDown(object sender, KeyEventArgs e)
    {
        if (!_snapshot.CanSeek || e.Key is not (Key.Left or Key.Right or Key.Home or Key.End)) return;
        e.Handled = true;
        double position = _clock.Position(_watch.Elapsed.TotalSeconds);
        double step = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) ? 1 : 5;
        double next = e.Key switch { Key.Home => 0, Key.End => _clock.Duration, Key.Left => position - step, _ => position + step };
        await SendCommandAsync("seek", Math.Clamp(next, 0, _clock.Duration));
    }
    private async void WindowKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.F11 && (VerificationModifiers ?? Keyboard.Modifiers) == ModifierKeys.None)
        {
            e.Handled = true;
            if (!e.IsRepeat) OpenImmersive();
        }
        else if (e.Key == Key.Escape)
        {
            if (_overflowWindow is not null) CloseOverflow(true);
            else if (SettingsOpen) DismissSettings(true);
            else if (_dockDetailsOpen) SetDockDetails(false);
            else HideWidget();
            e.Handled = true;
        }
        else if (e.Key == Key.Space && Keyboard.FocusedElement is not Slider && Keyboard.FocusedElement is not System.Windows.Controls.Primitives.ButtonBase && _snapshot.CanToggle) { await SendCommandAsync("toggle"); e.Handled = true; }
        else if (e.Key == Key.L && Keyboard.Modifiers == ModifierKeys.Control) { ApplyMode("Lyrics"); e.Handled = true; }
        else if (e.Key == Key.L && Keyboard.Modifiers == (ModifierKeys.Control | ModifierKeys.Shift)) { ApplyMode("Strip"); e.Handled = true; }
    }
    private void DragHeader(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject target && FindButtonParent(target)) return;
        BeginCardDrag(e);
    }

    private void BeginCardDrag(MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Left || _source is not { } source ||
            NativeGlass.WindowOrigin(source.Handle) is not { } origin || !FrameBorder.CaptureMouse()) return;

        StartDrag(Forms.Cursor.Position, origin);
        e.Handled = true;
    }

    private void StartDrag(System.Drawing.Point pointer, System.Drawing.Point origin)
    {
        _dragFromDock = _dockLayout;
        if (_dockLayout == DockLayout.Floating)
            _floatingBounds = new Rect(Left, Top, Width, Height);
        _lastDragPointer = pointer;
        _dragOrigin = (pointer, origin);
    }

    private void MoveCard(object sender, MouseEventArgs e)
    {
        if (_dragOrigin is null || !FrameBorder.IsMouseCaptured) return;
        if (e.LeftButton != MouseButtonState.Pressed)
        {
            FrameBorder.ReleaseMouseCapture();
            return;
        }

        e.Handled = true;
        MoveDraggedCard(Forms.Cursor.Position);
    }

    private void MoveDraggedCard(System.Drawing.Point pointer)
    {
        if (_dragOrigin is not { } origin || _source is not { } source || pointer == _lastDragPointer) return;
        _lastDragPointer = pointer;
        if (!_cardMoving)
        {
            if (_dockLayout != DockLayout.Floating)
            {
                double threshold = 7 * DockScale.M11;
                if (Math.Abs(pointer.X - origin.Pointer.X) < threshold && Math.Abs(pointer.Y - origin.Pointer.Y) < threshold)
                    return;
            }

            _cardMoving = true;
            _tick.Stop();
            _saveTimer.Stop();
            if (_dockLayout != DockLayout.Floating)
            {
                RestoreFloatingFromDock(pointer);
                if (NativeGlass.WindowOrigin(source.Handle) is { } restored)
                    _dragOrigin = (origin.Pointer, new System.Drawing.Point(restored.X - pointer.X + origin.Pointer.X,
                        restored.Y - pointer.Y + origin.Pointer.Y));
                return;
            }
        }

        NativeGlass.MoveWindow(source.Handle, origin.Window.X + pointer.X - origin.Pointer.X,
            origin.Window.Y + pointer.Y - origin.Pointer.Y);
    }

    private void EndCardDrag(object sender, MouseButtonEventArgs e)
    {
        if (!FrameBorder.IsMouseCaptured || _dragOrigin is null) return;
        e.Handled = true;
        try { CompleteCardDrag(Forms.Cursor.Position); }
        finally { if (FrameBorder.IsMouseCaptured) FrameBorder.ReleaseMouseCapture(); }
    }

    private void CompleteCardDrag(System.Drawing.Point pointer)
    {
        if (_dragOrigin is not { } origin) return;
        // Mouse-up can arrive before a final mouse-move message reaches WPF.
        MoveDraggedCard(pointer);
        bool moved = _cardMoving;
        FinishDrag();
        if (!moved)
        {
            if (_dockLayout == DockLayout.RightTab) RestoreFloatingFromDock();
            return;
        }

        if (_source is not { } source || NativeGlass.WindowBounds(source.Handle) is not { } bounds) return;
        var work = Forms.Screen.FromPoint(pointer).WorkingArea;
        var target = FindDockTarget(origin.Pointer, pointer, bounds, work, DockScale.M11);
        if (target != DockLayout.Floating && target != _dragFromDock) DockAt(target, work, pointer.Y);
        else NativeGlass.KeepVisible(this, work);
    }

    private void ReleaseCardDrag(object sender, MouseEventArgs e) => FinishDrag();

    private void FinishDrag()
    {
        _dragOrigin = null;
        if (!_cardMoving) return;
        _cardMoving = false;
        if (IsVisible && !_disposed) RenderPosition();
        RefreshPlaybackTimer();
        ScheduleSave();
    }

    private bool FindButtonParent(DependencyObject target)
    {
        for (DependencyObject? node = target; node is not null; node = node is Visual ? VisualTreeHelper.GetParent(node) : LogicalTreeHelper.GetParent(node))
        {
            if (node is System.Windows.Controls.Primitives.ButtonBase or Slider or ScrollViewer or TextBox or System.Windows.Controls.Primitives.Thumb) return true;
            if (node is TextBlock tb && _lyricLines.Contains(tb) && tb.Tag is int) return true;
        }
        return false;
    }
    private void HideClicked(object sender, RoutedEventArgs e) => HideWidget();
    private void HideWidget()
    {
        _immersive?.Close();
        CloseOverflow(false);
        EndEdgePeek();
        SeekPreview.Visibility = Visibility.Collapsed;
        ClearLoop();
        SettingsOpen = false; _lyricRequest?.Cancel(); Hide(); _tick.Stop(); _ghostPollTimer.Stop();
        _ghostNoticeTimer.Stop();
        UpdateGhostWindowStyle();
        RefreshAudioCaptureState();
        if (FrameBorder.IsMouseCaptured) FrameBorder.ReleaseMouseCapture();
    }
    private void RestoreWidget()
    {
        _immersive?.Close();
        Show();
        RestoreFloatingFromDock();
        if (_settings.GhostMode && !_verify) { _ghostNoticeTimer.Start(); _ghostPollTimer.Start(); }
        UpdateGhostWindowStyle();
        if (!_verify && !_arguments.Contains("--probe"))
        {
            KeepOnScreen();
            NativeGlass.KeepVisible(this);
            Activate();
        }
        RefreshPlaybackTimer();
        RefreshAudioCaptureState();
        if (_document is null && _settings.OnlineLyrics && _snapshot.HasTrack && !_demo) _ = LoadOnlineLyricsAsync(CurrentTrack());
    }
    private void CreateTray()
    {
        var menu = new TrayMenu();
        var visibility = menu.AddAction("Hide player", "\uE921", (_, _) =>
        {
            if (IsVisible) HideWidget();
            else RestoreWidget();
        });
        menu.Items.Add(new Forms.ToolStripSeparator());
        var views = new[] { (Mode: "Mini", Glyph: "\uE73F"), (Mode: "Artwork", Glyph: "\uE91B"), (Mode: "Lyrics", Glyph: "\uE90A"), (Mode: "Strip", Glyph: "\uE8C4") };
        foreach (var view in views)
        {
            var item = menu.AddAction(view.Mode + " view", view.Glyph, (_, _) => { ApplyMode(view.Mode); RestoreWidget(); });
            item.Tag = view.Mode;
        }
        menu.Items.Add(new Forms.ToolStripSeparator());
        var ghostItem = menu.AddAction("Ghost mode (click-through)", "\uED1A", (_, _) => SetGhostMode(!_settings.GhostMode));
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.AddAction("Restart Cadence", "\uE72C", (_, _) => RestartCadence());
        menu.AddAction("Quit Cadence", "\uE8BB", async (_, _) => await QuitAsync());
        menu.Opening += (_, _) =>
        {
            visibility.Text = IsVisible ? "Hide player" : "Show player";
            ghostItem.Checked = _settings.GhostMode;
            foreach (var item in menu.Items.OfType<Forms.ToolStripMenuItem>())
                if (item.Tag is string mode) item.Checked = mode == _settings.Mode;
        };
        using var iconStream = GetType().Assembly.GetManifestResourceStream("Cadence.Windows.Assets.Cadence.ico");
        _trayIcon = iconStream is null ? (System.Drawing.Icon)System.Drawing.SystemIcons.Application.Clone() : new System.Drawing.Icon(iconStream);
        _tray = new Forms.NotifyIcon { Text = "Cadence · " + (_hotkeyRegistered ? _hotkeyLabel : "restore from tray"), Icon = _trayIcon, Visible = true, ContextMenuStrip = menu };
        _tray.DoubleClick += (_, _) => RestoreWidget();
    }
    private void RestartCadence()
    {
        if (_disposed || Environment.ProcessPath is not { } executable) return;
        var start = new ProcessStartInfo(executable) { UseShellExecute = false };
        start.ArgumentList.Add("--replace");
        if (_demo) start.ArgumentList.Add("--demo");
        try { using var replacement = Process.Start(start); }
        catch (Win32Exception)
        {
            MessageBox.Show("Cadence could not start a replacement. Try opening Start Cadence again.", "Cadence");
        }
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
        const int mouseActivate = 0x0021, leftButtonDown = 0x0201, noActivateAndEat = 4;
        if (message == mouseActivate && (lParam.ToInt64() >> 16 & 0xFFFF) == leftButtonDown &&
            _overflowWindow is { } menu && _overflowTrigger is { IsVisible: true } trigger)
        {
            var cursor = Forms.Cursor.Position;
            var point = trigger.PointFromScreen(new Point(cursor.X, cursor.Y));
            if (new Rect(trigger.RenderSize).Contains(point))
            {
                // Consume the trigger press before activation can dismiss the menu and let the click reopen it.
                Dispatcher.BeginInvoke(() => { if (ReferenceEquals(_overflowWindow, menu)) CloseOverflow(true); });
                handled = true;
                return new IntPtr(noActivateAndEat);
            }
        }
        if (message == 0x0312 && wParam.ToInt32() == 801)
        {
            if (IsVisible && _dockLayout == DockLayout.Floating) HideWidget();
            else RestoreWidget();
            handled = true;
        }
        else if (message == 0x0312 && wParam.ToInt32() == GhostHotkeyId)
        {
            SetGhostMode(!_settings.GhostMode);
            handled = true;
        }
        return IntPtr.Zero;
    }
    private void ScheduleSave() { if (_demo || _disposed || _cardMoving || !IsLoaded || _arguments.Contains("--probe")) return; _saveTimer.Stop(); _saveTimer.Start(); }
    private void RememberWidth()
    {
        if (_dockLayout != DockLayout.Floating) return;
        _settings = _settings.Mode == "Mini"
            ? _settings with { MiniWidth = Width }
            : _settings.Mode == "Strip"
                ? _settings with { StripWidth = Width }
                : _settings with { Width = Width };
    }
    private async Task SaveSettingsAsync()
    {
        if (_demo || _arguments.Contains("--probe")) return;
        RememberWidth();
        if (_dockLayout == DockLayout.Floating)
            _settings = _settings with { Left = Left, Top = Top };
        try { await _journal.SaveAsync(_settings); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { ShowNotice("Preferences could not be saved. Widget controls still work."); }
    }
    private void OnClosing(object? sender, CancelEventArgs e) { if (!_allowClose) { e.Cancel = true; HideWidget(); } }
    private async void QuitClicked(object sender, RoutedEventArgs e) => await QuitAsync();
    internal async Task QuitAsync(int exit = 0)
    {
        if (_disposed) return;
        _disposed = true; _tick.Stop(); _saveTimer.Stop(); _sleepTick.Stop(); _ghostPollTimer.Stop(); _edgePeekTimer.Stop(); _volumeHudTimer.Stop(); _lyricRequest?.Cancel();
        _ghostNoticeTimer.Stop();
        _immersive?.Close();
        DisposeLibrary();
        _loopback?.Dispose();
        if (!_demo && !_arguments.Contains("--probe")) await SaveSettingsAsync();
        if (_hotkeyRegistered) UnregisterHotKey(new WindowInteropHelper(this).Handle, 801);
        UnregisterGhostShortcut();
        _source?.RemoveHook(WindowProc);
        var trayMenu = _tray?.ContextMenuStrip;
        _tray?.Dispose();
        trayMenu?.Dispose();
        _trayIcon?.Dispose();
        await _media.DisposeAsync(); _http.Dispose(); _lyricRequest?.Dispose();
        _allowClose = true; Close(); Application.Current.Shutdown(exit);
    }
    private void ApplyDemo(double position = 48)
    {
        var visual = new DrawingVisual();
        using (var draw = visual.RenderOpen())
        {
            draw.DrawRectangle(new LinearGradientBrush(Color.FromRgb(15, 30, 52), _alternateDemoTrack ? Color.FromRgb(211, 119, 72) : Color.FromRgb(63, 150, 197), 28),
                null, new Rect(0, 0, 512, 512));
            draw.DrawEllipse(new SolidColorBrush(Color.FromArgb(155, 144, 203, 231)), null, new Point(390, 102), 134, 96);
            draw.DrawEllipse(new SolidColorBrush(Color.FromArgb(230, 18, 45, 72)), null, new Point(218, 482), 386, 187);
            draw.DrawEllipse(new SolidColorBrush(Color.FromArgb(208, 18, 28, 49)), null, new Point(500, 522), 385, 197);
        }
        var bitmap = new RenderTargetBitmap(512, 512, 96, 96, PixelFormats.Pbgra32); bitmap.Render(visual);
        var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = new MemoryStream(); encoder.Save(stream);
        bool bilingual = _arguments.Contains("--bilingual") && !_alternateDemoTrack;
        ApplySnapshot(new MediaSnapshot(_alternateDemoTrack ? "After the Rain" : bilingual ? "夜の電車" : "Sign", _alternateDemoTrack || bilingual ? "Cadence" : "Aimer", "Demo cover", "Demo",
            position, _alternateDemoTrack ? 184 : 218, _snapshot.HasTrack ? _snapshot.Playing : true, true, true, true, true, stream.ToArray(), "")
            { ShuffleActive = false, RepeatMode = MediaPlaybackAutoRepeatMode.None });
        SetDocument(bilingual ? JapaneseDemo() : LrcParser.Parse(_alternateDemoTrack ? """
            [00:00.00]Rain on the windowsill
            [00:12.00]A light across the street
            [00:17.00]The last bus pulls away
            [00:22.00]And I can hear my feet
            [00:27.00]Keeping time with the rain
            """ : """
            [00:00.00]Let the room slow down
            [00:08.00]Leave the rush outside
            [00:16.00]In the quiet between
            [00:24.00]There is time to breathe
            [00:32.00]One small moment stays
            [00:40.00]As the daylight fades
            [00:48.00]Let the music find its way
            [00:53.00]Through the open window
            [00:58.00]Down the fire escape
            [01:03.00]Where the city hums along
            [01:08.00]Every light a little late
            [01:13.00]Every street a different song
            [01:18.00]Let the room slow down
            [01:23.00]Leave the rush outside
            [01:28.00]In the quiet between
            [01:33.00]There is time to breathe
            [01:38.00]Two trains pass beneath us
            [01:43.00]Windows full of stars
            [01:48.00]We could ride until the morning
            [01:53.00]We could stay right where we are
            [01:58.00]One small moment stays
            [02:03.00]As the daylight fades
            [02:08.00]Let the music find its way
            [02:13.00]Through the open window
            [02:18.00]Down the fire escape
            [02:23.00]Where the city hums along
            [02:28.00]Every light a little late
            [02:33.00]Every street a different song
            [02:38.00]And the room slows down
            [02:43.00]The sky turns blue
            [02:48.00]The last train disappears
            [02:53.00]I can hear you singing too
            [02:58.00]One small moment stays
            [03:03.00]As the daylight fades
            [03:08.00]Let the music find its way
            [03:13.00]Through the open window
            [03:18.00]Down the fire escape
            [03:23.00]Where the city hums along
            [03:28.00]Every light a little late
            [03:33.00]Every street a different song
            """), "Original demo lyrics · local preview");
    }
    private static LyricDocument JapaneseDemo() => LrcParser.Parse("""
        [00:00]雨が降っている
        [00:12]夜の駅で待っている
        [00:24]遠くに海が見える
        [00:30]小さな町の灯り
        [00:36]川の向こうに月が見える
        [00:42]君の声が聞こえる
        [00:48]電車が橋を渡る
        [00:55]夜の街が光っている
        [01:02]もうすぐ家に帰る
        [01:09]窓を開けて
        [01:16]星を数えよう
        [01:23]空が青くなるまで
        """);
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
        ApplySnapshot(_snapshot with { Position = 24 });
        ApplyMode("Lyrics"); await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.Render);
        await Task.Delay(240);
        RenderPosition();
        ShowSeekPreview(24, -10);
        Require(PreviewTime.Text == "0:24" && PreviewLyric.Text == "There is time to breathe", "Hover preview matches timestamp and synced lyric");
        Require(Canvas.GetLeft(SeekPreview) == 0 && Math.Abs(ProgressSlider.Value - 24) < 2, "Hover at left edge fits without seeking");
        Screenshot(directory, "15-seek-preview");
        ShowSeekPreview(500, ProgressSlider.ActualWidth + 40);
        Require(PreviewTime.Text == "3:38" && Canvas.GetLeft(SeekPreview) + SeekPreview.DesiredSize.Width <= ProgressSlider.ActualWidth + 0.01, "Preview clamps to duration and right edge");
        SeekPreview.Visibility = Visibility.Collapsed;
        Screenshot(directory, "01-lyrics"); Require(SyncedLines.IsVisible, "Synced lyrics visible");
        VerifyExpandedTransport("Lyrics");
        Require(TrackTitle.Text == "Sign", "Fixture track displayed");
        Require(_lyricLines[3].Text == "There is time to breathe", "Current lyric matches interpolated time");
        Require(PlayButton.IsEnabled && NextButton.IsEnabled && PreviousButton.IsEnabled, "Available controls enabled");
        await SendCommandAsync("toggle"); Require(!_snapshot.Playing, "Pause updates demo playback state");
        await SendCommandAsync("seek", 42); Require(Math.Abs(_clock.Position(_watch.Elapsed.TotalSeconds) - 42) < 0.2, "Seek updates demo position");
        Require(_lyricLines[3].Text == "As the daylight fades", "Lyrics follow seek");
        await SendCommandAsync("toggle"); Require(_snapshot.Playing, "Play resumes demo clock");
        ApplyMode("Artwork"); await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.Render);
        RenderPosition();
        Screenshot(directory, "02-artwork"); Require(LargeArtBorder.IsVisible && !LyricsArea.IsVisible, "Artwork mode switches content");
        VerifyExpandedTransport("Artwork");
        Require(DurationText.TransformToAncestor(this).Transform(new Point(0, DurationText.ActualHeight)).Y <= ActualHeight - 10, "Artwork timeline remains inside window");
        // Exercise the same formatting path as a live Spotify session.
        ApplySnapshot(_snapshot with { Position = 48, Source = "Spotify fixture" });
        ApplyMode("Mini"); await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.Render);
        await Task.Delay(240);
        Require(OutgoingTrack.Opacity == 0 && TrackLine.Opacity > .99, "Source-only changes keep a single legible title");
        Require(TrackLine.Text.Replace("  ", " ") == "Sign · Aimer", "Centered track line contains only the title and artist");
        Require(ElapsedText.Text == "0:48" && DurationText.Text == "3:38", "Reference capture shows the expected timestamps");
        VerifyTransportAlignment("Default Mini");
        Screenshot(directory, "03-mini");
        Require(ActualWidth == WidgetSettings.DefaultMiniWidth && ActualHeight == MiniHeight && !LyricsArea.IsVisible && !LargeArtBorder.IsVisible && TrackLine.IsVisible, "Mini renders at 360 × 178 with centered metadata and no foreground cover");
        Require(AllowsTransparency && ResizeMode == ResizeMode.NoResize && SourceLabel.IsVisible, "Mini uses a transparent window, a text-only header, and an inset resize target");
        Require(DurationText.TransformToAncestor(this).Transform(new Point(0, DurationText.ActualHeight)).Y <= ActualHeight - 10, "Mini timeline remains inside window");
        Require(PlayButton.TransformToAncestor(this).Transform(new Point(0, PlayButton.ActualHeight)).Y <= ActualHeight - 10, "Mini transport controls fit below the timeline");
        using (var miniPng = new System.Drawing.Bitmap(Path.Combine(directory, "03-mini.png")))
            Require(new[] { miniPng.GetPixel(0, 0), miniPng.GetPixel(miniPng.Width - 1, 0),
                miniPng.GetPixel(0, miniPng.Height - 1), miniPng.GetPixel(miniPng.Width - 1, miniPng.Height - 1) }
                .All(pixel => pixel.A == 0), "All four rounded corners render fully transparent outside the card");
        var demoImage = (BitmapSource)LargeArtwork.Source;
        var coverAccent = (Color)Resources["CardAccentColor"];
        Require(coverAccent == ArtworkPalette.FromCover(demoImage) && coverAccent != ArtworkPalette.DefaultAccent,
            "Wave colour comes from the decoded demo cover");
        var demoSnapshot = _snapshot;
        var warmPixels = Enumerable.Repeat(new byte[] { 30, 65, 220, 255 }, 64).SelectMany(pixel => pixel).ToArray();
        var warmCover = BitmapSource.Create(8, 8, 96, 96, PixelFormats.Bgra32, null, warmPixels, 32);
        var warmEncoder = new PngBitmapEncoder();
        warmEncoder.Frames.Add(BitmapFrame.Create(warmCover));
        using var warmBytes = new MemoryStream();
        warmEncoder.Save(warmBytes);
        ApplySnapshot(demoSnapshot with { Artwork = warmBytes.ToArray() });
        var warmAccent = (Color)Resources["CardAccentColor"];
        Require(warmAccent.R > warmAccent.B && warmAccent != coverAccent &&
            ((LinearGradientBrush)PlaybackWave.Fill).GradientStops[1].Color == warmAccent,
            "Changing the cover updates the visible seek wave to the new artwork colour");
        await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.Render);
        await Task.Delay(225); // Capture the replacement artwork once the crossfade settles.
        Screenshot(directory, "09-alternate-cover");
        ApplySnapshot(demoSnapshot);
        RenderPosition();
        var firstWave = PlaybackWave.Data;
        await Task.Delay(120);
        Require(firstWave is not null && PlaybackWave.Data is not null && WaveBackLayer.Data is not null && !ReferenceEquals(firstWave, PlaybackWave.Data),
            "Seek wave advances while playback runs");
        ApplySnapshot(_snapshot with { Playing = false, Position = ProgressSlider.Value });
        var pausedWave = PlaybackWave.Data;
        await Task.Delay(100);
        Require(pausedWave is not null && ReferenceEquals(pausedWave, PlaybackWave.Data), "Seek wave holds still when playback pauses");
        SetReducedEffects(true);
        ApplySnapshot(_snapshot with { Position = 80 });
        var steadyWave = PlaybackWave.Data;
        ApplySnapshot(_snapshot with { Position = 110 });
        Require(steadyWave is not null && PlaybackWave.Data is { } longerWave && WaveBackLayer.Data is not null &&
            longerWave.Bounds.Width > steadyWave.Bounds.Width &&
            Math.Abs(longerWave.Bounds.Height - steadyWave.Bounds.Height) < 0.01,
            "Reduced motion keeps the waveform profile steady as playback progresses");
        foreach (var mode in new[] { "Artwork", "Lyrics" })
        {
            ApplyMode(mode);
            UpdateLayout();
            RenderPosition();
            Require(PlaybackWave.Data is not null && WaveBackLayer.Data is not null,
                mode + " keeps both waveform layers with Reduce motion on");
            Screenshot(directory, mode == "Artwork" ? "13-artwork-reduced-motion" : "14-lyrics-reduced-motion");
        }
        SetWaveEnabled(false);
        Require(PlaybackWave.Data is null && WaveBackLayer.Data is null, "Switching Waveform off still removes both layers");
        SetWaveEnabled(true);
        ApplyMode("Mini");
        SetReducedEffects(false);
        ApplySnapshot(_snapshot with { Playing = true, Position = 48 });
        Require(StatusText.Visibility == Visibility.Collapsed && string.IsNullOrEmpty(StatusText.Text), "Playback and shortcut footer removed");
        Require(BackdropArtwork.IsVisible && ReferenceEquals(BackdropArtwork.Source, LargeArtwork.Source), "Background reuses current Spotify artwork");
        BackgroundGlassButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Require(!BackdropArtwork.IsVisible && _settings.BackgroundStyle == "Glass", "Glass background hides album wallpaper");
        Screenshot(directory, "06-mini-glass");
        BackgroundAlbumButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Require(BackdropArtwork.IsVisible && BackdropArtwork.Effect is null && ArtworkShade.IsVisible,
            "Album background restores sharp artwork under a legibility tint");
        foreach (string mode in new[] { "Artwork", "Lyrics", "Mini" })
        {
            ApplyMode(mode);
            Require(BackdropArtwork.IsVisible && BackdropArtwork.Effect is null, mode + " has no backdrop blur");
        }
        await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.Render);
        await Task.Delay(180);
        Screenshot(directory, "18-sharp-album");
        ApplySnapshot(_snapshot with { Playing = false, Position = 168 });
        OpenOverflow(this, new RoutedEventArgs());
        _overflowRows.Single(row => row.Label == "Wave colors").Control.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Require(_overflowRows.Any(row => row.Label == "Prism"), "More options opens the palette submenu");
        ScreenshotElement((FrameworkElement)_overflowWindow!.Content, directory, "19-wave-palettes");
        _overflowRows.Single(row => row.Label == "Sunset").Control.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Require(_settings.WaveColors == "Sunset" && PlaybackWave.Fill is LinearGradientBrush
            { GradientStops.Count: 3, EndPoint.X: 1 }, "Menu selection applies three horizontal gradient stops");
        Require(Resources["PlayedTrackBrush"] == PlaybackWave.Fill, "Played seek line uses the visible wave gradient");
        Screenshot(directory, "20-wave-sunset");
        SetWaveEnabled(false);
        Require(_settings.WaveColors == "Sunset" && Resources["PlayedTrackBrush"] == Resources["CardAccentBrush"],
            "Wave off keeps its selected palette and restores the simple progress fill");
        SetWaveEnabled(true);
        Require(Resources["PlayedTrackBrush"] == PlaybackWave.Fill, "Re-enabling Waveform restores the selected gradient");
        var auroraChoice = WaveColorChoices.Children.OfType<Button>().Single(button => (string)button.Tag == "Aurora");
        auroraChoice.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        var aurora = (LinearGradientBrush)PlaybackWave.Fill;
        Require(_settings.WaveColors == "Aurora" && aurora.GradientStops[0].Color.G > aurora.GradientStops[0].Color.R,
            "Settings applies a distinct cool color palette");
        ApplySnapshot(demoSnapshot with { Artwork = warmBytes.ToArray(), Position = 168, Playing = false });
        Require(aurora.GradientStops.Select(stop => stop.Color).SequenceEqual(((LinearGradientBrush)PlaybackWave.Fill).GradientStops.Select(stop => stop.Color)),
            "Cover changes keep the selected custom gradient");
        ApplySnapshot(demoSnapshot with { Position = 168, Playing = false });
        Screenshot(directory, "21-wave-aurora");
        SetWaveColors("Prism");
        Screenshot(directory, "22-wave-prism");
        SetWaveColors("Album");
        ApplySnapshot(demoSnapshot);

        Width = WidgetSettings.MinimumMiniWidth; await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.Render);
        Screenshot(directory, "07-mini-narrow");
        Require(SourceLabel.IsVisible && TrackLine.IsVisible && Math.Abs(NextButton.ActualWidth - 35) < 1,
            "Minimum-width Mini retains track artwork, header and playback controls at the current DPI");
        VerifyTransportAlignment("Narrow Mini");
        SetCompact(true);
        UpdateLayout();
        Require(ActualHeight == CompactHeight && TimeDisplayButton.IsVisible && PlayButton.IsVisible &&
            PlayButton.TranslatePoint(new Point(0, PlayButton.ActualHeight), GlassSurface).Y < ActualHeight - 6,
            "Compact Mini fits the timeline and transport at the minimum width");
        VerifyTransportAlignment("Offscreen Compact Mini");
        Screenshot(directory, "26-compact-mini");
        SetCompact(false);
        UpdateLayout();
        Require(DurationText.TransformToAncestor(this).Transform(new Point(0, DurationText.ActualHeight)).Y < ActualHeight - 10, "Narrow mini timeline remains visible");
        ApplyMode("Artwork");
        Require(Width == 560, "Compact resizing preserves the expanded view width");
        ApplyMode("Mini");
        Require(Width == WidgetSettings.MinimumMiniWidth, "Switching back to Mini restores its own width");
        Width = WidgetSettings.DefaultMiniWidth; await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.Render);
        MoreButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Require(_overflowWindow is { IsVisible: true }, "More options opens from the three-dot trigger");
        Require(_overflowRows.All(row => row.Control.Content is Panel { Children: { Count: >= 2 } } panel &&
            (row.Label == "Wave colors" ? panel.Children[0] is Border { Background: LinearGradientBrush } :
                panel.Children[0] is TextBlock glyph && glyph.Style == FindResource("MenuGlyph") && glyph.Text.Length == 1)),
            "More options rows show a leading icon or the active wave color swatch");
        Require(_overflowRows.Take(3).Select(row => row.Label).SequenceEqual(new[] { "Mini", "Artwork", "Lyrics" }) &&
            AutomationProperties.GetItemStatus(_overflowRows[0].Control) == "Selected",
            "More options puts the three view choices first and marks the active view");
        ScreenshotElement((FrameworkElement)_overflowWindow!.Content, directory, "10-more-options");
        MoreButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Require(_overflowWindow is null && IsVisible && _tick.IsEnabled &&
            AutomationProperties.GetItemStatus(MoreButton) == "Collapsed", "Toggling More options closes only the menu");
        OpenSettings(this, new()); await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.Render);
        Require(SettingsOpen && SettingsPanel.ActualWidth > 300, "Styled settings panel opens in Mini view");
        SettingsPanel.UpdateLayout();
        Require(SettingsHeader.ActualHeight >= 30 && SettingsScroll.ViewportHeight > 200 && SettingsScroll.ScrollableHeight > 0,
            "Settings header stays above the scrolling controls");
        Require(SettingsPanel.Style == FindResource("WidgetMenuSurface"), "Settings shares the More options surface");
        Require(SpotifySettingsPanel.Children.Count > 0 && StartupMenu.IsChecked == false,
            "Settings includes optional Spotify Connect and opt-in Windows startup");
        Require(ArtworkChoiceLabel.TranslatePoint(new Point(ArtworkChoiceLabel.ActualWidth, 0), SettingsArtworkButton).X <= SettingsArtworkButton.ActualWidth,
            "Artwork label fits the narrow four-way view selector");
        ScreenshotElement(SettingsPanel, directory, "08-settings");
        SettingsScroll.ScrollToVerticalOffset(OnlineMenu.TranslatePoint(new Point(), SettingsScroll).Y - 30);
        SettingsPanel.UpdateLayout();
        Require(LyricsFolderButton.ActualWidth >= 110 && SpotifySettingsPanel.ActualWidth >= 260 &&
            LyricsFolderButton.TranslatePoint(new Point(0, LyricsFolderButton.ActualHeight), SettingsScroll).Y < SettingsScroll.ViewportHeight,
            "Lyrics folder and Spotify Connect fit the scrolling settings column");
        ScreenshotElement(SettingsPanel, directory, "widget-lyrics-settings");
        SettingsScroll.ScrollToBottom();
        SettingsPanel.UpdateLayout();
        Require(SettingsScroll.VerticalOffset == SettingsScroll.ScrollableHeight &&
            SettingsHeader.TransformToAncestor(SettingsPanel).Transform(new Point()).Y < 10,
            "Settings scrolls to the final actions while its drag header remains fixed");
        ScreenshotElement(SettingsPanel, directory, "12-settings-scrolled");
        SettingsScroll.ScrollToTop();
        BackgroundGlassButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Require(SettingsOpen && IsVisible && !BackdropArtwork.IsVisible &&
            AutomationProperties.GetItemStatus(BackgroundGlassButton) == "Selected", "Glass updates the visible player while settings stays open");
        BackgroundAlbumButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Require(SettingsOpen && BackdropArtwork.IsVisible, "Sharp album art previews without dismissing settings");
        WaveSubtleButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Require(_settings.WaveIntensity == "Subtle" && WaveMenu.IsChecked == true &&
            AutomationProperties.GetItemStatus(WaveSubtleButton) == "Selected", "Wave intensity selection updates the setting and its displayed state");
        WaveNormalButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        ReducedMotionMenu.IsChecked = true; ReducedMotionMenu.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        Require(_settings.ReducedMotion && _tick.Interval.TotalMilliseconds == 200, "Reduce motion switch updates timer");
        AllAppsMenu.IsChecked = true; AllAppsMenu.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        Require(_settings.AllMediaApps, "Other media apps switch updates preference");
        AllAppsMenu.IsChecked = false; AllAppsMenu.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        OnlineMenu.IsChecked = true; OnlineMenu.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        Require(_settings.OnlineLyrics, "Online lyrics switch updates explicit opt-in preference");
        RetryLyrics(this, new());
        Require(_lyricRequest is null, "Enabling and retrying online lyrics never starts a request in demo verification");
        OnlineMenu.IsChecked = false; OnlineMenu.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        ReducedMotionMenu.IsChecked = false; ReducedMotionMenu.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        CloseSettings(this, new()); Require(!SettingsOpen, "Settings panel closes without hiding widget");
        var tooltip = new System.Windows.Controls.ToolTip { Content = ShuffleButton.ToolTip, PlacementTarget = ShuffleButton };
        tooltip.IsOpen = true;
        await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.Render);
        Require(tooltip.ActualWidth > 0 && VisualTreeHelper.GetChild(tooltip, 0) is Border { CornerRadius.TopLeft: 7 } tip &&
            tip.Background == FindResource("MenuSurfaceBrush"), "Shuffle tooltip uses the rounded dark menu surface");
        ScreenshotElement(tooltip, directory, "11-shuffle-tooltip");
        tooltip.IsOpen = false;
        Require(!FindButtonParent(LargeArtwork) && !FindButtonParent(TrackTitle) && !FindButtonParent(TrackArtist), "Artwork and song details accept dragging");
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
        Require(LargeArtwork.Source is null && BackdropArtwork.Source is null && !BackdropArtwork.IsVisible, "Stale artwork and wallpaper cleared on disconnect");
        Require((Color)Resources["CardAccentColor"] == ArtworkPalette.DefaultAccent &&
            !MarkButton.IsEnabled && ShuffleButton.Visibility == Visibility.Hidden,
            "Disconnect clears the old artwork colour and hides unavailable controls");
        Require(_document is null, "Stale lyrics cleared on track change");
        ApplyDemo(); SetReducedEffects(true); _activeLine = int.MinValue; RenderPosition();
        ApplyMode("Artwork");
        Require(!LargeArtBorder.HasAnimatedProperties, "Reduced motion leaves incoming artwork view steady");
        await SendCommandAsync("next");
        Require(!TrackLine.HasAnimatedProperties, "Reduced motion leaves incoming title steady");
        Require(TrackTitle.Text == "After the Rain" && _clock.Duration == 184, "Preview skips to the second fixture");
        ShowSeekPreview(13, 20);
        Require(PreviewLyric.Text == "A light across the street", "Preview uses the new track's lyrics");
        await SendCommandAsync("previous");
        Require(TrackTitle.Text == "Sign" && SeekPreview.Visibility == Visibility.Collapsed, "Previous restores first fixture and clears stale preview");
        Require(_demoCommands == 5, "All verification commands stay in the fake provider");
        ApplyMode("Mini");
        Width = WidgetSettings.MinimumMiniWidth;
        var now = DateTimeOffset.UtcNow;
        StartSleepTimer(TimeSpan.FromHours(1), now);
        await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.Render);
        Require(SourceLabel.IsVisible && PlaybackToolsLabel.Text == "1:00:00" &&
            SourceLabel.TranslatePoint(new Point(SourceLabel.ActualWidth, 0), PlaybackToolsButton).X <= 0,
            "Countdown fits beside playback status at minimum width");
        OpenPlaybackTools(this, new RoutedEventArgs());
        Require(_overflowRows.Any(row => row.Label == "Cancel sleep timer") &&
            _overflowRows.Any(row => row.Label == "Set loop start (A)") &&
            AutomationProperties.GetItemStatus(PlaybackToolsButton) == "Expanded", "Tools menu offers relevant playback actions");
        ScreenshotElement((FrameworkElement)_overflowWindow!.Content, directory, "17-playback-tools");
        CloseOverflow(false);
        int priorCommands = _demoCommands;
        HideWidget();
        Require(!IsVisible && _sleepTick.IsEnabled && !_tick.IsEnabled, "Sleep timer runs while animation is suspended in the tray");
        await UpdateSleepTimerAsync(now.AddHours(1));
        Require(!_snapshot.Playing && _demoCommands == priorCommands + 1 && _sleep is null &&
            !_sleepTick.IsEnabled, "Expired sleep timer pauses once and stops ticking");
        RestoreWidget();
        StartSleepTimer(TimeSpan.FromMinutes(15), now);
        ApplySnapshot(_snapshot with { Title = "A song from the same app" });
        Require(_sleep is not null, "Sleep timer survives changing songs in the same app");
        ApplySnapshot(_snapshot with { Source = "Another media app" });
        Require(_sleep is null && PlaybackToolsLabel.Text == "Tools", "Switching apps cancels the sleep timer");
        ApplySnapshot(_snapshot with { Playing = false, Position = 12 });
        SetLoopStart();
        ApplySnapshot(_snapshot with { Position = 13 });
        SetLoopEnd();
        Require(_loop is { Start: 12, End: null }, "Loop rejects points less than two seconds apart");
        ApplySnapshot(_snapshot with { Position = 42 });
        SetLoopEnd();
        Require(_loop is { Start: 12, End: 42 } && LoopBand.IsVisible && LoopBand.Width > 0,
            "Loop displays start, end and highlighted range");
        await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.Render);
        Screenshot(directory, "16-loop-active");
        priorCommands = _demoCommands;
        ApplySnapshot(_snapshot with { Playing = true, Position = 42 });
        Require(_demoCommands == priorCommands + 1 && Math.Abs(_snapshot.Position - 12) < 0.01,
            "Reaching B seeks to A exactly once");
        await SendCommandAsync("seek", 55);
        Require(_loop is null && !LoopMarkers.IsVisible, "Seeking outside the loop clears its markers");
        SetLoopStart();
        ApplySnapshot(_snapshot with { Title = "Another track" });
        Require(_loop is null, "Track changes clear a staged loop");
        StartSleepTimer(TimeSpan.FromMinutes(15), now);
        CancelSleepTimer();
        priorCommands = _demoCommands;
        await UpdateSleepTimerAsync(now.AddHours(1));
        Require(_demoCommands == priorCommands && !_sleepTick.IsEnabled, "Cancelled sleep timer sends no playback command");
        Require(!_settings.OnlineLyrics, "Online lyrics off by default");
        Require(!FindButtonParent(new System.Windows.Documents.Run("Header text")), "Header drag accepts non-visual text content");
        foreach (var button in new[] { PlayButton, NextButton, PreviousButton, HideButton, MoreButton, PinButton, MarkButton, OutputButton, PlaybackToolsButton })
            Require(!string.IsNullOrWhiteSpace(AutomationProperties.GetName(button)), "Accessible button: " + button.Name);
        Require(StatusText.Visibility == Visibility.Collapsed, "Routine status footer stays hidden");
        Require(ElapsedText.TransformToAncestor(this).Transform(new Point(0, 0)).Y < ActualHeight, "Progress remains visible");
        await VerifyDockLayoutsAsync(directory);
        await VerifyV07UpgradesAsync(directory);
        await VerifyWidgetPreferencesAsync(directory);
        await VerifyImmersiveAsync(directory);
        await File.WriteAllTextAsync(Path.Combine(directory, "ui-verification.json"), JsonSerializer.Serialize(new { status = "PASS", checks = _checks, screenshotMethod = "Actual WPF visual rendered offscreen", liveSpotifyCommandsSent = 0, networkLyricsRequestsSent = 0 }, new JsonSerializerOptions { WriteIndented = true }));
        await QuitAsync();
    }

    private async Task VerifyV07UpgradesAsync(string directory)
    {
        // 1. Inline Audio Volume & Output Switcher Popover (demo-safe, never mutates real system speakers)
        _alternateDemoTrack = false;
        ApplyDemo(48);
        ApplyMode("Mini");
        OutputButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.Render);
        Require(_overflowWindow is { IsVisible: true } && _overflowTrigger == OutputButton &&
            _overflowRows.Any(r => r.Label.Contains("Headphones")) &&
            _overflowRows.Any(r => r.Label.Contains("Speakers")),
            "Speaker button opens inline volume & audio output switcher popover");
        ScreenshotElement((FrameworkElement)_overflowWindow!.Content, directory, "27-audio-popover");
        _overflowRows.First(r => r.Label.Contains("Speakers")).Control.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Require(Audio.GetPlaybackDevices().Single(d => d.IsDefault).Id == "demo-speakers",
            "Clicking a playback device in audio popover switches active output");
        CloseOverflow(false);

        // 2. Click-to-seek synced lyrics + per-track offset persistence
        ApplyMode("Lyrics");
        await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.Render);
        RenderPosition();
        Require(_lyricLines[3].Tag is int && _lyricLines[3].ToolTip is string tip && tip.StartsWith("Jump to "),
            "Synced lyric lines expose clickable timestamp seek tooltips");
        bool sought = await SeekToLyricLineAsync(1);
        Require(sought && Math.Abs(_snapshot.Position - 8.0) < 0.2 && _lyricLines[3].Text == "Leave the rush outside",
            "Clicking a synced lyric line seeks playback to that exact line");
        AdjustOffset(0.5);
        Require(Math.Abs(_settings.EffectiveLyricOffset(_trackKey) - 0.5) < 0.01 && OffsetLabel.Text == "+0.5s",
            "Per-track lyric timing offset saves keyed by track identity");
        AdjustOffset(-0.5);

        // 3. Floating Lyric Strip Mode (4th view)
        ApplyMode("Strip");
        await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.Render);
        Require(StripSurface.IsVisible && !GlassSurface.IsVisible && Math.Abs(Height - StripHeight) < 1 &&
            StripActiveLyric.Text == "Leave the rush outside" && !string.IsNullOrWhiteSpace(StripSubLyric.Text),
            "Floating Lyric Strip view renders sleek pill with active + upcoming synced lyric");
        Screenshot(directory, "28-lyric-strip");
        StripExpandButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Require(_settings.Mode == "Mini" && GlassSurface.IsVisible && !StripSurface.IsVisible,
            "Strip expand button returns smoothly to Mini view");

        // 4. Ghost Mode & Right-Edge Track Peek
        SetGhostMode(true, save: false);
        UpdateLayout();
        Require(_settings.GhostMode && GhostModeMenu.IsChecked == true && Math.Abs(Opacity - 0.78) < 0.001,
            "Ghost mode dims card slightly and enables click-through state");
        Require(_ghostNoticeTimer.IsEnabled && _ghostNoticeTimer.Interval == TimeSpan.FromSeconds(3) &&
            GhostBanner.IsVisible && GhostBanner.ActualWidth <= ActualWidth - 12 && !GhostExitButton.IsVisible &&
            !VolumeHudPill.IsVisible && !WidgetHeader.IsVisible &&
            GhostBanner.TranslatePoint(new Point(0, GhostBanner.ActualHeight), MetadataGrid).Y <= 0,
            "Ghost mode explains how to exit for three seconds");
        Screenshot(directory, "widget-ghost-banner");
        UpdateGhostWindowStyle(verifyAltHeld: true);
        UpdateLayout();
        Require(Opacity == 1 && GhostExitButton.IsVisible && GhostHighlight.IsVisible && !GhostBanner.IsVisible && !VolumeHudPill.IsVisible &&
            GhostExitButton.ActualWidth >= 68 && GhostExitButton.ActualHeight >= 22 &&
            GhostExitButton.TranslatePoint(new Point(GhostExitButton.ActualWidth, 0), HeaderImmersiveButton).X <= 0,
            "Holding Alt reveals an unobstructed Exit Ghost pill, full opacity and an accent outline");
        Screenshot(directory, "widget-ghost-alt-exit");
        GhostExitButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Require(!GhostHighlight.IsVisible && !_ghostNoticeTimer.IsEnabled && HeaderStatus.IsVisible && !GhostExitButton.IsVisible,
            "Clicking Exit Ghost removes the hint and restores the normal header");
        Require(!_settings.GhostMode && Math.Abs(Opacity - 1.0) < 0.01, "Disabling Ghost mode restores full opacity");

        var work = new System.Drawing.Rectangle(0, 0, 1920, 1040);
        _floatingBounds = new Rect(Left, Top, Width, Height);
        DockAt(DockLayout.RightTab, work, 400);
        TriggerEdgePeekIfTucked();
        await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.Render);
        Require(_edgePeeking && EdgePeekContent.IsVisible && Math.Abs(Width - EdgePeekWidth) < 1 && EdgePeekTitle.Text == _snapshot.Title,
            "Track change while tucked expands the right-edge peek pill");
        Screenshot(directory, "29-edge-peek");
        EndEdgePeek();
        Require(!_edgePeeking && !EdgePeekContent.IsVisible && Math.Abs(Width - EdgeTabWidth) < 1,
            "Ending edge peek collapses cleanly back to right-edge tab");
        RestoreFloatingFromDock();
    }

    private async Task VerifyWidgetPreferencesAsync(string directory)
    {
        var prior = _settings;
        ApplyMode("Mini");
        Width = WidgetSettings.MinimumMiniWidth;
        UpdateLayout();
        Require(HeaderImmersiveButton.IsVisible && HeaderImmersiveButton.ActualWidth >= 24 &&
            AutomationProperties.GetAcceleratorKey(HeaderImmersiveButton) == "F11",
            "Narrow Mini includes the immersive shortcut without opening More");
        Require(Connect.IsDemo && MarkButton.IsVisible && MarkButton.IsEnabled && MarkGlyph.Text == "\uE710",
            "Mini starts with an available plus button and a fully offline Spotify fixture");
        MarkButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Require(_immersiveMarked && !SpotifyMarkActive && MarkGlyph.Text == "\uE73E",
            "The default Mini mark stays on this PC without liking the track on Spotify");
        MarkButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        _settings = _settings with { SyncSpotifyLikes = true };
        OnLibraryTrackChanged();
        MarkButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Require(SpotifyMarkActive && MarkCircle.Background == Brushes.SpringGreen &&
            MarkGlyph.Text == "\uE73E" && MarkButton.ToolTip as string == "Liked on Spotify",
            "Opt-in Mini marks display a green check after confirmation from the demo library");
        ApplySnapshot(_snapshot);
        Screenshot(directory, "widget-mini-liked");
        MarkButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Require(!SpotifyMarkActive && !_immersiveMarked && _settings.MarkedTracks.Length == 0,
            "Removing the mock Spotify like clears both mark indicators");
        _settings = _settings with { SyncSpotifyLikes = prior.SyncSpotifyLikes };
        ApplySnapshot(_snapshot);
        SettingsOpen = true;
        CardOpacitySlider.Value = 100;
        Require(CardBase.Opacity == 1 && ArtworkShade.Opacity == 1 && CardOpacityValue.Text == "100%",
            "Full card opacity changes both plain and album backgrounds while preserving foreground controls");
        CardOpacitySlider.Value = prior.CardOpacity * 100;
        GhostOpacitySlider.Value = 35;
        Require(_settings.GhostOpacity == 0.35 && GhostOpacityValue.Text == "35%" && Opacity == 1,
            "Ghost opacity control leaves ordinary playback at full opacity");
        StartupMenu.IsChecked = true;
        StartupMenu.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        Require(_demoStartup && StartupNotice.IsVisible, "Startup toggles in memory only during demo verification");
        StartupMenu.IsChecked = false;
        StartupMenu.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        LyricsFolderButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Require(!_demoStartup && LyricsFolderNotice.IsVisible && LyricsFolderNotice.Text.Contains("data/lyrics"),
            "Demo startup can be switched off and the lyrics folder action explains the local naming convention");
        SettingsOpen = false;
        SetGhostMode(true, save: false);
        Require(Opacity == 0.35, "Ghost transparency uses the selected opacity");
        UpdateGhostWindowStyle(verifyAltHeld: true);
        UpdateGhostWindowStyle();
        Require(Opacity == 0.35 && !GhostExitButton.IsVisible, "Releasing Alt returns to the selected ghost opacity");
        SetGhostMode(false, save: false);
        GhostOpacitySlider.Value = prior.GhostOpacity * 100;
        Width = prior.MiniWidth;
        ApplyMode("Artwork");
        UpdateLayout();
        Require(HeaderImmersiveButton.IsVisible, "Artwork header offers direct fullscreen access");
        SetReducedEffects(false);
        _alternateDemoTrack = true;
        ApplyDemo();
        Require(OutgoingTitle.Text == "Sign" && TrackTitle.Text == "After the Rain" &&
            OutgoingArtwork.Source != null && OutgoingBackdrop.Source != null &&
            OutgoingTrack.HasAnimatedProperties && TrackLine.HasAnimatedProperties && OutgoingArtwork.HasAnimatedProperties,
            "Artwork, backdrop and track title crossfade from the previous fixture");
        SetReducedEffects(true);
        _alternateDemoTrack = false;
        ApplyDemo();
        Require(!TrackLine.HasAnimatedProperties && !OutgoingArtwork.HasAnimatedProperties &&
            OutgoingBackdrop.Source == null && OutgoingArtwork.Source == null && TrackTitle.Text == "Sign",
            "Reduce motion cancels active crossfades and disables transitions on the next track");
        var work = new System.Drawing.Rectangle(0, 0, 1920, 1040);
        _floatingBounds = new Rect(Left, Top, Width, Height);
        DockAt(DockLayout.TopPlayer, work, 0);
        SetGhostMode(true, save: false);
        UpdateGhostWindowStyle(verifyAltHeld: true);
        UpdateLayout();
        Require(DockExitGhost.IsVisible && !DockMetadata.IsVisible && DockImmersiveButton.IsVisible &&
            DockExitGhost.TranslatePoint(new Point(DockExitGhost.ActualWidth, 0), DockPreviousButton).X <= 0,
            "Docked Exit Ghost and fullscreen buttons remain independent of transport controls");
        Screenshot(directory, "widget-ghost-docked");
        DockExitGhost.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        RestoreFloatingFromDock();
        DockAt(DockLayout.RightTab, work, 400);
        SetGhostMode(true, save: false);
        UpdateGhostWindowStyle(verifyAltHeld: true);
        Require(EdgeExitGhost.IsVisible && Width == EdgePeekWidth, "Tucked tab widens for one-click Exit Ghost");
        EdgeExitGhost.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Require(Width == EdgeTabWidth && EdgeTabButton.IsVisible, "Exiting ghost restores the original tucked geometry");
        RestoreFloatingFromDock();
        ApplyMode("Strip");
        SetGhostMode(true, save: false);
        UpdateGhostWindowStyle(verifyAltHeld: true);
        Require(StripExitGhost.IsVisible && !StripMetadata.IsVisible, "Lyric strip has a dedicated Exit Ghost target");
        StripExitGhost.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        ApplyMode(prior.Mode);
        SetReducedEffects(prior.ReducedMotion);
        await Dispatcher.InvokeAsync(UpdateLayout, DispatcherPriority.Render);
    }

    private async Task ProbeAsync()
    {
        string directory = VerificationDirectory();
        for (int i = 0; i < 16 && !_snapshot.HasTrack; i++) await Task.Delay(500);
        if (_snapshot.HasTrack) await Task.Delay(500); // Allow asynchronous artwork to complete after text.
        bool? liveStateCommandAccepted = null;
        bool? livePositionCommandAccepted = null, liveRepeatCommandAccepted = null;
        if (_arguments.Contains("--verify-current-transport") && _snapshot.HasTrack)
        {
            liveStateCommandAccepted = await _media.CommandAsync("confirm-current-state");
            if (!_snapshot.Playing && _snapshot.CanSeek)
                livePositionCommandAccepted = await _media.CommandAsync("confirm-current-position");
            if (_snapshot.RepeatMode.HasValue)
                liveRepeatCommandAccepted = await _media.CommandAsync("confirm-current-repeat");
        }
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
            shuffleAvailable = _snapshot.ShuffleActive.HasValue,
            repeatAvailable = _snapshot.RepeatMode.HasValue,
            playbackSpeedAvailable = _snapshot.CanSetRate,
            message = _snapshot.Message, liveStateCommandAccepted, livePositionCommandAccepted, liveRepeatCommandAccepted,
            networkLyricsRequestsSent = 0,
            trayVisible, trayHideWorked, hiddenTimerStopped, trayRestoreWorked,
            hotkeyRegistered = _hotkeyRegistered, hotkeyLabel = _hotkeyLabel, primaryHotkeyError = _primaryHotkeyError, hotkeyHideWorked, hotkeyRestoreWorked,
            workingSetMiB = Math.Round(Process.GetCurrentProcess().WorkingSet64 / 1048576d, 1) }, new JsonSerializerOptions { WriteIndented = true }));
        await QuitAsync(_snapshot.HasTrack ? 0 : 2);
    }
    private async Task VerifyDesktopDragAsync()
    {
        string directory = VerificationDirectory();
        ApplyMode("Mini"); Width = WidgetSettings.DefaultMiniWidth;
        Left = SystemParameters.WorkArea.Left + 70; Top = SystemParameters.WorkArea.Top + 70;
        Activate(); Topmost = true; await Task.Delay(500);
        var handle = new WindowInteropHelper(this).Handle;
        var startingPixel = NativeGlass.WindowOrigin(handle) ?? throw new InvalidOperationException("Cannot read the demo window position.");
        Geometry? waveWhileMoving = null;
        bool remainedStill = true;
        var positionErrors = new List<string>();
        Require(await DesktopDragProbe.DragAsync(this, TrackLine, duringDrag: (dx, dy) =>
        {
            var expected = new System.Drawing.Point(startingPixel.X + dx, startingPixel.Y + dy);
            var actual = NativeGlass.WindowOrigin(handle);
            if (actual != expected) positionErrors.Add($"expected {expected}, got {actual}, cursor {Forms.Cursor.Position}");
            waveWhileMoving ??= PlaybackWave.Data;
            remainedStill &= _cardMoving && !_tick.IsEnabled && waveWhileMoving is not null &&
                ReferenceEquals(waveWhileMoving, PlaybackWave.Data);
        }), "Actual mouse drag moves Mini window from track text " + DesktopDragProbe.LastDrag);
        Require(positionErrors.Count == 0, "The native window tracks all six diagonal pointer moves on both pixel axes" +
            (positionErrors.Count > 0 ? ". " + string.Join(" / ", positionErrors) : ""));
        Require(remainedStill, "The playback waveform stays visible and steady throughout the drag");
        Require(!_cardMoving && _tick.IsEnabled && PlaybackWave.Data is not null &&
            !ReferenceEquals(waveWhileMoving, PlaybackWave.Data) &&
            Math.Abs(ProgressSlider.Value - _clock.Position(_watch.Elapsed.TotalSeconds)) < 0.25,
            "Releasing the widget resumes the waveform and updates the playhead to the current position");
        Require(await DesktopDragProbe.DragAsync(this, SourceLabel), "Actual mouse drag moves Mini window from header");
        Require(await DesktopDragProbe.DragAsync(this, GlassSurface, 0.96, 0.48), "Actual mouse drag moves Mini window from empty glass");
        Require(await DesktopDragProbe.DragAsync(this, ResizeCorner, resize: true), "Actual mouse drag resizes Mini from inside its rounded corner");
        await DesktopDragProbe.ClickAsync(ProgressSlider);
        Require(Math.Abs(_clock.Position(_watch.Elapsed.TotalSeconds) - _snapshot.Duration / 2) < 4,
            $"Actual timeline click seeks through the wave in the demo ({_snapshot.Position:F1}s, {DesktopDragProbe.LastClick})");
        var seekStart = _snapshot.Position;
        Require(await DesktopDragProbe.DragAsync(this, ProgressSlider, check: () => _snapshot.Position > seekStart + 20),
            "Actual playhead drag seeks forward in the demo");
        await DesktopDragProbe.ClickAsync(PlayButton);
        Require(!_snapshot.Playing, "Actual play button pauses the demo");
        await DesktopDragProbe.ClickAsync(PlayButton);
        Require(_snapshot.Playing, "Actual play button resumes the demo");
        await DesktopDragProbe.ClickAsync(ShuffleButton);
        Require(_snapshot.ShuffleActive == true, "Actual shuffle button toggles the demo's shuffle state");
        foreach (var (repeat, label) in new[] { (MediaPlaybackAutoRepeatMode.List, "All"), (MediaPlaybackAutoRepeatMode.Track, "One"), (MediaPlaybackAutoRepeatMode.None, "Off") })
        {
            await OpenMenuForTestAsync();
            var repeatRow = _overflowRows.Single(row => row.Label.StartsWith("Repeat:", StringComparison.Ordinal)).Control;
            await DesktopDragProbe.ClickAsync(repeatRow);
            Require(_overflowRows.Any(row => row.Label == "Back"), "Repeat submenu opens for " + label + " " + DesktopDragProbe.LastClick);
            await DesktopDragProbe.ClickAsync(_overflowRows.Single(row => row.Label == label).Control);
            Require(_snapshot.RepeatMode == repeat && _overflowWindow is null, "Actual menu repeat selection changes to " + repeat);
        }
        await DesktopDragProbe.ClickAsync(MarkButton);
        Require(MarkKey is { } key && _settings.MarkedTracks.Contains(key), "Checkmark adds a local track mark");
        await DesktopDragProbe.ClickAsync(MarkButton);
        Require(_settings.MarkedTracks.Length == 0, "Checkmark removes the local track mark");
        await ClickMenuRowForTestAsync("Waveform");
        Require(!WaveEnabled && PlaybackWave.Data is null, "Overflow toggles the visible wave off");
        await ClickMenuRowForTestAsync("Waveform");
        Require(WaveEnabled && PlaybackWave.Data is not null, "Overflow restores the visible wave");
        await ClickMenuRowForTestAsync("Compact player");
        Require(_settings.CompactPlayer && Math.Abs(ActualHeight - CompactHeight) < 1, "Compact player makes the card shorter");
        VerifyTransportAlignment("Compact Mini");
        Screenshot(directory, "compact");
        await ClickMenuRowForTestAsync("Compact player");
        Require(!_settings.CompactPlayer && Math.Abs(ActualHeight - MiniHeight) < 1, "Compact player restores standard size");
        var work = SystemParameters.WorkArea;
        Left = work.Right - Width - 10; Top = work.Bottom - Height - 10;
        var keyboardMenu = await OpenMenuForTestAsync();
        var menuPanel = (FrameworkElement)keyboardMenu.Content;
        DesktopDragProbe.CaptureWindow(menuPanel, Path.Combine(directory, "overflow.png"));
        Require(NativeGlass.IsInsideWorkArea(menuPanel), "Overflow stays within the current monitor work area");
        await DesktopDragProbe.PressKeyAsync(0x28);
        Require(_overflowRows.Count > 1 && _overflowRows[1].Control.IsKeyboardFocused, "Down arrow moves through the overflow menu");
        await DesktopDragProbe.PressKeyAsync(0x1B);
        Require(_overflowWindow is null && MoreButton.IsKeyboardFocused, "Escape closes overflow and returns focus to the trigger");
        await OpenMenuForTestAsync();
        await DesktopDragProbe.ClickAsync(MoreButton);
        Require(_overflowWindow is null && IsVisible && _tick.IsEnabled, "Second click on More options dismisses only the menu near the screen edge");
        await OpenMenuForTestAsync();
        await DesktopDragProbe.ClickAsync(SourceLabel);
        Require(_overflowWindow is null, "Clicking outside dismisses the overflow");
        Left = work.Left + 70; Top = work.Top + 70;
        await DesktopDragProbe.ClickAsync(TimeDisplayButton);
        Require(_settings.ShowRemainingTime && DurationText.Text.StartsWith('−'), "Actual time label switches to remaining time");
        await DesktopDragProbe.ClickAsync(TimeDisplayButton);
        Require(!_settings.ShowRemainingTime && DurationText.Text == "3:38", "Actual time label switches back to track duration");
        await DesktopDragProbe.ClickAsync(PinButton);
        Require(!Topmost, "Actual pin button turns off always-on-top");
        var toolbarSurface = (Border)PinButton.Template.FindName("Surface", PinButton);
        var pinAdorners = System.Windows.Documents.AdornerLayer.GetAdornerLayer(PinButton);
        Require(PinButton.IsKeyboardFocused && toolbarSurface.BorderThickness == new Thickness(0) &&
            pinAdorners?.GetAdorners(PinButton) is not { Length: > 0 }, "Mouse click leaves no persistent toolbar outline");
        Screenshot(directory, "pointer-focus");
        await DesktopDragProbe.PressKeyAsync(0x09);
        var outputAdorners = System.Windows.Documents.AdornerLayer.GetAdornerLayer(OutputButton);
        Require(OutputButton.IsKeyboardFocused && outputAdorners?.GetAdorners(OutputButton) is { Length: > 0 },
            "Tab to Windows sound output shows a keyboard focus cue");
        Screenshot(directory, "keyboard-focus");
        bool shuffleTooltipOpened = false;
        ToolTipEventHandler onShuffleTooltipOpening = (_, _) => shuffleTooltipOpened = true;
        ShuffleButton.ToolTipOpening += onShuffleTooltipOpening;
        await DesktopDragProbe.HoverAsync(ShuffleButton, Math.Max(1200, ToolTipService.GetInitialShowDelay(ShuffleButton) + 300));
        ShuffleButton.ToolTipOpening -= onShuffleTooltipOpening;
        Require(shuffleTooltipOpened, "Hovering over Shuffle opens its tooltip");
        await DesktopDragProbe.ClickAsync(PinButton);
        Require(Topmost, "Actual pin button restores always-on-top");
        await ClickMenuRowForTestAsync("Settings");
        Require(SettingsOpen, "Actual overflow Settings click opens the settings dialog");
        DesktopDragProbe.CaptureWindow(SettingsPanel, Path.Combine(directory, "desktop-settings.png"));
        double playerLeft = Left, playerTop = Top;
        Require(await DesktopDragProbe.DragAsync(_settingsWindow!, SettingsDragHandle) && SettingsOpen &&
            Left == playerLeft && Top == playerTop, "Dragging the settings header moves only the settings panel");
        await DesktopDragProbe.ClickAsync(BackgroundGlassButton);
        Require(_settings.BackgroundStyle == "Glass" && !BackdropArtwork.IsVisible, $"Actual settings click selects Glass (style={_settings.BackgroundStyle}, open={SettingsOpen}, visible={BackdropArtwork.IsVisible}, {DesktopDragProbe.LastClick})");
        await DesktopDragProbe.ClickAsync(BackgroundAlbumButton);
        Require(_settings.BackgroundStyle == "Album" && BackdropArtwork.IsVisible && SettingsOpen, "Actual settings click previews sharp album artwork with settings open");
        await DesktopDragProbe.ClickAsync(PlayButton);
        Require(SettingsOpen && IsVisible, "Clicking the player keeps the settings preview open");
        await DesktopDragProbe.ClickAsync(CloseSettingsButton);
        Require(!SettingsOpen, "Actual close button dismisses settings");
        {
            var topLeft = PointToScreen(new Point());
            var bottomRight = PointToScreen(new Point(ActualWidth, ActualHeight));
            using var scaled = new System.Drawing.Bitmap((int)Math.Round(bottomRight.X - topLeft.X), (int)Math.Round(bottomRight.Y - topLeft.Y));
            using (var screen = System.Drawing.Graphics.FromImage(scaled)) screen.CopyFromScreen((int)topLeft.X, (int)topLeft.Y, 0, 0, scaled.Size);
            scaled.Save(Path.Combine(directory, "desktop-mini.png"), System.Drawing.Imaging.ImageFormat.Png);
        }
        await DesktopDragProbe.ClickAsync(HideButton);
        Require(!IsVisible && !_tick.IsEnabled, "Actual hide button hides the card and pauses the UI timer");
        RestoreWidget();
        Left = work.Right - Width - 10; Top = work.Bottom - Height - 10;
        await ClickMenuRowForTestAsync("Settings");
        await DesktopDragProbe.ClickAsync(SettingsArtworkButton);
        Require(_settings.Mode == "Artwork" && NativeGlass.IsInsideWorkArea(FrameBorder),
            "Opening Artwork from the screen edge keeps the expanded player inside the work area");
        await DesktopDragProbe.ClickAsync(SettingsLyricsButton);
        await DesktopDragProbe.ClickAsync(ReducedMotionMenu);
        Require(_settings.Mode == "Lyrics" && _settings.ReducedMotion && SettingsOpen &&
            PlaybackWave.Data is not null && WaveBackLayer.Data is not null && NativeGlass.IsInsideWorkArea(FrameBorder),
            "Native Lyrics preview stays on screen with the waveform visible under Reduce motion");
        await DesktopDragProbe.ClickAsync(CloseSettingsButton);
        var trayMenu = (TrayMenu)_tray!.ContextMenuStrip!;
        var trayPoint = FrameBorder.PointToScreen(new Point(30, 30));
        trayMenu.Show(new System.Drawing.Point((int)trayPoint.X, (int)trayPoint.Y));
        await Task.Delay(150);
        var trayActions = trayMenu.Items.OfType<Forms.ToolStripMenuItem>().ToArray();
        Require(trayMenu.Visible && trayActions.Select(item => item.Text).SequenceEqual(
            new[] { "Hide player", "Mini view", "Artwork view", "Lyrics view", "Restart Cadence", "Quit Cadence" }) &&
            trayActions.All(item => item.Image is not null) && trayActions.Single(item => item.Checked).Text == "Lyrics view",
            "The tray menu shows icon actions, Restart, and the active view");
        using (var image = new System.Drawing.Bitmap(trayMenu.Width, trayMenu.Height))
        {
            using (var screen = System.Drawing.Graphics.FromImage(image))
                screen.CopyFromScreen(trayMenu.Location, System.Drawing.Point.Empty, image.Size);
            image.Save(Path.Combine(directory, "tray-menu.png"), System.Drawing.Imaging.ImageFormat.Png);
        }
        trayMenu.Close();
        await ClickMenuRowForTestAsync("Artwork");
        Require(_settings.Mode == "Artwork" && IsVisible && _overflowWindow is null && !SettingsOpen,
            "Clicking Artwork in More options switches views in one step");
        await OpenMenuForTestAsync();
        var artworkChoice = _overflowRows.Single(row => row.Label == "Artwork").Control;
        Require(artworkChoice.IsKeyboardFocused && AutomationProperties.GetItemStatus(artworkChoice) == "Selected",
            "Reopening More options focuses and highlights the current view");
        await DesktopDragProbe.PressKeyAsync(0x25);
        await DesktopDragProbe.PressKeyAsync(0x0D);
        Require(_settings.Mode == "Mini" && _overflowWindow is null,
            "Left arrow and Enter switch to Mini from the quick view selector");
        await ClickMenuRowForTestAsync("Lyrics");
        Require(_settings.Mode == "Lyrics" && LyricsArea.IsVisible && !SettingsOpen,
            "More options switches to Lyrics without opening Settings");
        await File.WriteAllTextAsync(Path.Combine(directory, "drag-verification.json"), JsonSerializer.Serialize(new { status = "PASS", checks = _checks, transparentWindow = AllowsTransparency, liveSpotifyCommandsSent = 0, networkLyricsRequestsSent = 0 }, new JsonSerializerOptions { WriteIndented = true }));
        await QuitAsync();
    }
    private async Task<Window> OpenMenuForTestAsync()
    {
        await DesktopDragProbe.ClickAsync(MoreButton);
        return _overflowWindow is { IsVisible: true } menu
            ? menu : throw new InvalidOperationException("The overflow menu did not open. " + DesktopDragProbe.LastClick);
    }
    private void VerifyTransportAlignment(string layout)
    {
        static Point Center(Button button, Visual ancestor) =>
            button.TransformToAncestor(ancestor).Transform(new Point(button.ActualWidth / 2, button.ActualHeight / 2));
        var previous = Center(PreviousButton, ControlsPanel);
        var play = Center(PlayButton, ControlsPanel);
        var next = Center(NextButton, ControlsPanel);
        Require(Math.Abs(previous.Y - play.Y) < 1 && Math.Abs(next.Y - play.Y) < 1 &&
            Math.Abs(play.X - ControlsPanel.ActualWidth / 2) < 1 && Math.Abs((previous.X + next.X) / 2 - play.X) < 1,
            layout + " centers the three transport controls on one axis");
        Require(ReferenceEquals(PlayButton.Style, PreviousButton.Style) && ReferenceEquals(PlayButton.Style, NextButton.Style) &&
            Equals(PlayButton.Background, PreviousButton.Background) && Equals(PlayButton.Background, NextButton.Background),
            layout + " uses the same button finish for all three transport controls");
        Require(Math.Abs(PreviousButton.ActualWidth - NextButton.ActualWidth) < 1 &&
            PlayButton.ActualWidth > NextButton.ActualWidth + 4 &&
            new[] { ShuffleButton, MarkButton, MoreButton }.All(button => button.Background == Brushes.Transparent),
            layout + " keeps the two skip buttons equal and the secondary actions plain");
    }
    private void VerifyExpandedTransport(string mode)
    {
        double TopOf(FrameworkElement element) => element.TranslatePoint(new Point(), ContentGrid).Y;
        VerifyTransportAlignment(mode);
        Require(TrackLine.IsVisible && TrackLine.TextAlignment == TextAlignment.Center &&
            TopOf(TrackLine) < TopOf(TimelineGrid) && TopOf(TimelineGrid) < TopOf(ControlsPanel) &&
            Math.Abs(PlayButton.ActualWidth - 46) < 1 && Math.Abs(NextButton.ActualWidth - 37) < 1 &&
            TimelineGrid.ActualWidth <= 421,
            mode + " shares Mini's centered track line, timeline order and button sizes " +
            $"(track={TopOf(TrackLine):0.#}, timeline={TopOf(TimelineGrid):0.#}, controls={TopOf(ControlsPanel):0.#}, " +
            $"play={PlayButton.ActualWidth:0.#}, next={NextButton.ActualWidth:0.#}, timeline width={TimelineGrid.ActualWidth:0.#})");
        Require(PlaybackWave.Data is not null && WaveBackLayer.Data is not null,
            mode + " shows both waveform layers");
    }
    private async Task ClickMenuRowForTestAsync(string label)
    {
        await OpenMenuForTestAsync();
        var button = _overflowRows.Single(row => row.Label == label).Control;
        button.BringIntoView();
        button.UpdateLayout();
        await DesktopDragProbe.ClickAsync(button);
    }
    private void WriteVerificationFailure(Exception error)
    {
        File.WriteAllText(Path.Combine(VerificationDirectory(), "failure-" + DateTime.UtcNow.Ticks + ".txt"), error.ToString());
    }
    [DllImport("user32.dll", SetLastError = true)] private static extern bool RegisterHotKey(IntPtr hwnd, int id, uint modifiers, uint key);
    [DllImport("user32.dll")] private static extern bool UnregisterHotKey(IntPtr hwnd, int id);
    [DllImport("user32.dll")] private static extern bool PostMessage(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam);
}
