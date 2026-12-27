using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using Cadence.Core;
using Forms = System.Windows.Forms;

namespace Cadence.Windows;

public partial class WidgetWindow
{
    private const int GwlExStyle = -20;
    private const int WsExTransparent = 0x00000020;
    private const int VkMenu = 0x12; // Alt key
    private const int GhostHotkeyId = 802;
    private const double EdgePeekWidth = 248;
    private const double EdgePeekHeight = 60;

    private readonly AudioSpectrumAnalyzer _spectrum = new();
    private WasapiLoopbackCapture? _loopback;
    private readonly double[] _spectrumBands = new double[AudioSpectrumAnalyzer.BandCount];
    private readonly DispatcherTimer _ghostPollTimer = new() { Interval = TimeSpan.FromMilliseconds(80) };
    private readonly DispatcherTimer _ghostNoticeTimer = new() { Interval = TimeSpan.FromSeconds(3) };
    private readonly DispatcherTimer _edgePeekTimer = new() { Interval = TimeSpan.FromMilliseconds(3200) };
    private bool _ghostActiveTransparent;
    private bool _ghostHotkeyRegistered;
    private bool _edgePeeking;
    private bool _ghostEdgeOpen;

    private void InitializeV07Features()
    {
        InitializeAudioControls();
        _ghostPollTimer.Tick += (_, _) => UpdateGhostWindowStyle();
        _ghostNoticeTimer.Tick += (_, _) =>
        {
            _ghostNoticeTimer.Stop();
            UpdateGhostWindowStyle();
        };
        _edgePeekTimer.Tick += (_, _) => EndEdgePeek();
    }

    private void RegisterGhostShortcut()
    {
        if (_source is null) return;
        // Ctrl+Alt+G (MOD_CONTROL=2 | MOD_ALT=1 | MOD_NOREPEAT=0x4000, 'G'=0x47)
        _ghostHotkeyRegistered = RegisterHotKey(_source.Handle, GhostHotkeyId, 0x4003u, 0x47);
    }

    private void UnregisterGhostShortcut()
    {
        if (_ghostHotkeyRegistered && _source is not null)
            UnregisterHotKey(_source.Handle, GhostHotkeyId);
        _ghostHotkeyRegistered = false;
    }

    private void SetGhostMode(bool enabled, bool save = true)
    {
        _ghostNoticeTimer.Stop();
        _settings = _settings with { GhostMode = enabled };
        GhostModeMenu.IsChecked = enabled;
        if (enabled)
        {
            CloseOverflow(false);
            SettingsOpen = false;
            _volumeHudTimer.Stop();
            VolumeHudPill.Visibility = Visibility.Collapsed;
            if (IsVisible) _ghostNoticeTimer.Start();
            if (IsVisible && !_verify) _ghostPollTimer.Start();
        }
        else
        {
            _ghostPollTimer.Stop();
        }
        UpdateGhostWindowStyle();
        if (save) ScheduleSave();
    }

    private void ExitGhostClicked(object sender, RoutedEventArgs e) => SetGhostMode(false);

    private void UpdateGhostWindowStyle(bool verifyAltHeld = false)
    {
        if (_source is null || _disposed) return;
        bool active = _settings.GhostMode && IsVisible;
        bool altHeld = active && (_verify ? verifyAltHeld : (GetAsyncKeyState(VkMenu) & 0x8000) != 0);
        bool wantTransparent = active && !altHeld && !_verify;
        Opacity = active && !altHeld ? _settings.GhostOpacity : 1.0;

        bool banner = active && _ghostNoticeTimer.IsEnabled && !altHeld;
        bool edge = _dockLayout == DockLayout.RightTab;
        if (altHeld && VolumeHudPill.IsVisible)
        {
            _volumeHudTimer.Stop();
            VolumeHudPill.Visibility = Visibility.Collapsed;
        }
        var exit = altHeld ? Visibility.Visible : Visibility.Collapsed;
        var normal = altHeld ? Visibility.Hidden : Visibility.Visible;
        GhostExitButton.Visibility = DockExitGhost.Visibility = StripExitGhost.Visibility = GhostHighlight.Visibility = exit;
        HeaderStatus.Visibility = DockMetadata.Visibility = StripMetadata.Visibility = normal;
        WidgetHeader.Visibility = DockHeader.Visibility = StripHeader.Visibility = banner ? Visibility.Hidden : Visibility.Visible;
        if (banner)
        {
            double top = edge ? 17 : _dockLayout == DockLayout.TopPlayer ? 10 :
                _settings.Mode == "Strip" ? 20 : ContentGrid.Margin.Top + (HeaderRow.Height.Value - 25) / 2;
            GhostBanner.Margin = new Thickness(9, top, 9, 0);
        }
        GhostBanner.Visibility = banner ? Visibility.Visible : Visibility.Collapsed;
        EdgeExitGhost.Visibility = edge ? exit : Visibility.Collapsed;
        // A tucked tab is only 34 DIPs wide. Widen it temporarily for the prompt or exit.
        bool expandEdge = edge && (altHeld || banner);
        if (_ghostEdgeOpen != expandEdge)
        {
            _ghostEdgeOpen = expandEdge;
            EdgeTabButton.Visibility = expandEdge ? Visibility.Hidden : Visibility.Visible;
            if (edge) ResizeEdgeTab();
        }

        if (wantTransparent == _ghostActiveTransparent) return;
        _ghostActiveTransparent = wantTransparent;
        int exStyle = GetWindowLong(_source.Handle, GwlExStyle);
        int next = wantTransparent ? (exStyle | WsExTransparent) : (exStyle & ~WsExTransparent);
        SetWindowLong(_source.Handle, GwlExStyle, next);
    }

    private void RefreshAudioCaptureState()
    {
        bool shouldCapture = !_demo && !_verify && !_arguments.Contains("--probe") && !_disposed &&
            IsVisible && !_cardMoving && _snapshot.HasTrack && _snapshot.Playing &&
            _settings.AudioReactiveWave && WaveEnabled && !_settings.ReducedMotion &&
            (_immersive is not null || (_dockLayout != DockLayout.RightTab && _settings.Mode != "Strip"));

        if (shouldCapture)
        {
            _loopback ??= new WasapiLoopbackCapture(_spectrum);
            if (!_loopback.IsRunning) _loopback.Start();
        }
        else
        {
            _loopback?.Stop();
        }
    }

    private void TriggerEdgePeekIfTucked()
    {
        if (_dockLayout != DockLayout.RightTab || !_settings.TrackPeekWhenTucked || !_snapshot.HasTrack || !IsVisible)
            return;

        EdgePeekTitle.Text = _snapshot.Title;
        EdgePeekArtist.Text = _snapshot.Artist;
        EdgePeekArtist.Visibility = string.IsNullOrWhiteSpace(_snapshot.Artist) ? Visibility.Collapsed : Visibility.Visible;

        if (!_edgePeeking)
        {
            _edgePeeking = true;
            EdgeTabGlyph.Visibility = Visibility.Collapsed;
            EdgePeekContent.Visibility = Visibility.Visible;
            ResizeEdgeTab();
        }

        _edgePeekTimer.Stop();
        _edgePeekTimer.Start();
    }

    private void EndEdgePeek()
    {
        _edgePeekTimer.Stop();
        if (!_edgePeeking) return;
        _edgePeeking = false;
        EdgePeekContent.Visibility = Visibility.Collapsed;
        EdgeTabGlyph.Visibility = Visibility.Visible;
        ResizeEdgeTab();
    }

    private void ResizeEdgeTab()
    {
        if (_dockLayout != DockLayout.RightTab) return;
        var dpi = DockScale;
        Width = _ghostEdgeOpen || _edgePeeking ? EdgePeekWidth : EdgeTabWidth;
        Height = _ghostEdgeOpen || _edgePeeking ? EdgePeekHeight : EdgeTabHeight;
        UpdateLayout();
        if (!_verify && _source is { } source && NativeGlass.WindowBounds(source.Handle) is { } current)
        {
            var work = Forms.Screen.FromHandle(source.Handle).WorkingArea;
            int wPx = (int)Math.Round(Width * dpi.M11);
            int hPx = (int)Math.Round(Height * dpi.M22);
            int y = Math.Clamp(current.Top + (current.Height - hPx) / 2, work.Top + 8, Math.Max(work.Top + 8, work.Bottom - hPx - 8));
            NativeGlass.MoveWindow(source.Handle, work.Right - wPx, y);
        }
    }

    private void GhostModeChanged(object sender, RoutedEventArgs e) => SetGhostMode(GhostModeMenu.IsChecked == true);

    private void AudioReactiveChanged(object sender, RoutedEventArgs e)
    {
        _settings = _settings with { AudioReactiveWave = AudioReactiveMenu.IsChecked == true };
        RefreshAudioCaptureState();
        RenderPlaybackWave();
        ScheduleSave();
    }

    private void PersistLyricCacheChanged(object sender, RoutedEventArgs e)
    {
        _settings = _settings with { PersistLyricCache = PersistLyricCacheMenu.IsChecked == true };
        _lyrics.UseDiskCache = _settings.PersistLyricCache && !_demo && !_verify && !_arguments.Contains("--probe");
        ScheduleSave();
    }

    private void TrackPeekChanged(object sender, RoutedEventArgs e)
    {
        _settings = _settings with { TrackPeekWhenTucked = TrackPeekMenu.IsChecked == true };
        if (!_settings.TrackPeekWhenTucked) EndEdgePeek();
        ScheduleSave();
    }

    private void RememberDockChanged(object sender, RoutedEventArgs e)
    {
        _settings = _settings with { RememberDock = RememberDockMenu.IsChecked == true, LastDock = _dockLayout.ToString() };
        ScheduleSave();
    }

    private void StripReturnMiniClicked(object sender, RoutedEventArgs e) => ApplyMode("Mini");

    [DllImport("user32.dll")]
    private static extern int GetWindowLong(IntPtr hwnd, int index);

    [DllImport("user32.dll")]
    private static extern int SetWindowLong(IntPtr hwnd, int index, int newStyle);

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int vKey);
}
