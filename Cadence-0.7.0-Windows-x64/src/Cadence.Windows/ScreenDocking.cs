using System;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Threading.Tasks;
using System.Windows.Automation;
using System.Windows.Controls;
using Cadence.Core;
using DrawingPoint = System.Drawing.Point;
using DrawingRectangle = System.Drawing.Rectangle;
using Forms = System.Windows.Forms;

namespace Cadence.Windows;

public partial class WidgetWindow
{
    private enum DockLayout { Floating, RightTab, TopPlayer }
    private DockLayout _dockLayout;
    private DockLayout _dragFromDock;
    private Rect _floatingBounds;
    private bool _dockDetailsOpen;
    private const double TopPlayerWidth = 378;
    private const double TopPlayerHeight = 50;
    private const double TopDetailsHeight = 119;
    private const double EdgeTabWidth = 34;
    private const double EdgeTabHeight = 74;

    private static DockLayout FindDockTarget(DrawingPoint start, DrawingPoint pointer,
        DrawingRectangle bounds, DrawingRectangle work, double dpi)
    {
        double center = work.Left + work.Width / 2d;
        double centerZone = Math.Clamp(work.Width * 0.16, 118 * dpi, 205 * dpi);
        bool centered = Math.Abs(bounds.Left + bounds.Width / 2d - center) <= centerZone ||
            Math.Abs(pointer.X - center) <= centerZone;
        if (centered && bounds.Top <= work.Top + 40 * dpi &&
            (start.Y - pointer.Y >= 6 * dpi || bounds.Top < work.Top))
            return DockLayout.TopPlayer;

        if (bounds.Right > work.Right + 8 * dpi || (pointer.X - start.X >= 16 * dpi &&
            (pointer.X >= work.Right - 46 * dpi || bounds.Right >= work.Right - 16 * dpi)))
            return DockLayout.RightTab;

        return DockLayout.Floating;
    }

    private static DrawingPoint DockOrigin(DockLayout layout, DrawingRectangle work,
        int width, int height, int pointerY, int inset)
    {
        if (layout == DockLayout.TopPlayer)
            return new DrawingPoint(work.Left + (work.Width - width) / 2, work.Top + inset);

        return new DrawingPoint(work.Right - width,
            Math.Clamp(pointerY - height / 2, work.Top + inset, Math.Max(work.Top + inset, work.Bottom - height - inset)));
    }

    private Matrix DockScale => _source?.CompositionTarget?.TransformToDevice ?? Matrix.Identity;

    private void EdgeTabPressed(object sender, MouseButtonEventArgs e)
    {
        EdgeTabButton.Focus();
        BeginCardDrag(e);
    }

    private void ExpandDockClicked(object sender, RoutedEventArgs e) => RestoreFloatingFromDock();

    private void ToggleDockDetailsClicked(object sender, RoutedEventArgs e) => SetDockDetails(!_dockDetailsOpen);

    private void SetDockDetails(bool open)
    {
        if (_dockDetailsOpen == open) return;
        if (!open) CloseOverflow(false);
        _dockDetailsOpen = open;
        DockDetails.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
        DockChevronRotation.Angle = open ? 180 : 0;
        DockExpandButton.ToolTip = open ? "Hide details" : "Show details";
        AutomationProperties.SetName(DockExpandButton, open ? "Hide docked details" : "Show docked details");
        AutomationProperties.SetItemStatus(DockExpandButton, open ? "Expanded" : "Collapsed");

        if (_dockLayout != DockLayout.TopPlayer) return;
        Height = open ? TopDetailsHeight : TopPlayerHeight;
        if (open)
        {
            RenderPosition();
            RevealContent(DockDetails);
        }
    }

    private void DockTimelineResized(object sender, SizeChangedEventArgs e)
    {
        if (_dockLayout == DockLayout.TopPlayer) RenderPosition();
    }

    private void RenderDockProgress(double position)
    {
        double duration = _clock.Duration;
        bool hasTimeline = duration > 0;
        DockProgress.Visibility = hasTimeline ? Visibility.Visible : Visibility.Collapsed;
        double progress = hasTimeline ? position / duration : 0;
        DockProgressScale.ScaleX = progress;
        DockElapsedText.Text = hasTimeline ? PlaybackClock.Format(position) : "";

        if (_dockDetailsOpen)
        {
            DockAlbumText.Text = string.IsNullOrWhiteSpace(_snapshot.Album) ? _snapshot.Artist : _snapshot.Album;
            DockDurationText.Text = hasTimeline ? PlaybackClock.Format(duration) + " total" : "";
        }

        double played = DockProgress.ActualWidth * progress;
        if (WaveEnabled && played > 0)
        {
            bool live = _settings.AudioReactiveWave && !_settings.ReducedMotion && !_demo && !_verify &&
                _snapshot.Playing && _spectrum.TryCopyBands(_spectrumBands, out _);
            RenderWaveLayers(DockWaveBack, DockWave, 0, DockProgress.Height - 1, played, position, live ? _spectrumBands : null);
        }
        else
            DockWave.Data = DockWaveBack.Data = null;
    }

    private void DockAt(DockLayout layout, DrawingRectangle work, int pointerY)
    {
        var dpi = DockScale;
        RememberWidth();
        EndEdgePeek();
        _settings = _settings with { Left = _floatingBounds.Left, Top = _floatingBounds.Top, LastDock = layout.ToString() };
        CloseOverflow(false);
        SettingsOpen = false;
        SeekPreview.Visibility = Visibility.Collapsed;
        _dockLayout = layout;
        bool top = layout == DockLayout.TopPlayer;
        GlassSurface.Visibility = Visibility.Collapsed;
        StripSurface.Visibility = Visibility.Collapsed;
        EdgeTabSurface.Visibility = top ? Visibility.Collapsed : Visibility.Visible;
        TopPlayerSurface.Visibility = top ? Visibility.Visible : Visibility.Collapsed;
        FrameBorder.CornerRadius = top ? new CornerRadius(25) : new CornerRadius(14, 0, 0, 14);
        MinWidth = MinHeight = 0;
        Width = top ? Math.Min(TopPlayerWidth, Math.Max(200, work.Width / dpi.M11 - 16)) : EdgeTabWidth;
        Height = top ? TopPlayerHeight : EdgeTabHeight;
        if (top)
        {
            // Keep a usable metadata/Exit Ghost slot even at very high display scaling.
            DockElapsedText.Visibility = Width >= 350 ? Visibility.Visible : Visibility.Collapsed;
            DockThumbnail.Visibility = Width >= 305 ? Visibility.Visible : Visibility.Collapsed;
            DockPreviousButton.Visibility = DockNextButton.Visibility = Width >= 270 ? Visibility.Visible : Visibility.Collapsed;
        }
        UpdateLayout();

        if (!_verify && _source is { } source)
        {
            var origin = DockOrigin(layout, work, (int)Math.Round(Width * dpi.M11),
                (int)Math.Round(Height * dpi.M22), pointerY, (int)Math.Round(8 * dpi.M22));
            NativeGlass.MoveWindow(source.Handle, origin.X, origin.Y);
        }

        UpdateGhostWindowStyle();
        UpdateTickInterval();
        RenderPosition();
        RefreshPlaybackTimer();
        RefreshAudioCaptureState();
        RevealContent(top ? TopPlayerSurface : EdgeTabSurface);
        if (top) DockExpandButton.Focus();
        else EdgeTabButton.Focus();
        ScheduleSave();
    }

    private void RestoreFloatingFromDock(DrawingPoint? dragPointer = null)
    {
        if (_dockLayout == DockLayout.Floating) return;
        EndEdgePeek();
        var layout = _dockLayout;
        var source = _source;
        var anchor = source is null ? null : NativeGlass.WindowBounds(source.Handle);
        var dpi = DockScale;
        _dockLayout = DockLayout.Floating;
        UpdateGhostWindowStyle();
        _settings = _settings with { LastDock = "Floating" };
        SetDockDetails(false);
        EdgeTabSurface.Visibility = TopPlayerSurface.Visibility = Visibility.Collapsed;
        GlassSurface.Visibility = _settings.Mode == "Strip" ? Visibility.Collapsed : Visibility.Visible;
        StripSurface.Visibility = _settings.Mode == "Strip" ? Visibility.Visible : Visibility.Collapsed;
        FrameBorder.CornerRadius = _settings.Mode == "Strip" ? new CornerRadius(20) : new CornerRadius(26);
        ApplyMode(_settings.Mode, false);
        Width = Math.Max(MinWidth, _floatingBounds.Width);
        Height = Math.Max(MinHeight, _floatingBounds.Height);
        UpdateLayout();

        if (!_verify && source is not null && anchor is { } snap)
        {
            int width = (int)Math.Round(Width * dpi.M11);
            int height = (int)Math.Round(Height * dpi.M22);
            int gap = (int)Math.Round(12 * dpi.M22);
            if (dragPointer is { } pointer)
            {
                int gripX = layout == DockLayout.RightTab ? width - (int)(22 * dpi.M11) : width / 2;
                NativeGlass.MoveWindow(source.Handle, pointer.X - gripX, pointer.Y - (int)(18 * dpi.M22));
            }
            else
            {
                var work = Forms.Screen.FromHandle(source.Handle).WorkingArea;
                int left = layout == DockLayout.RightTab ? snap.Left - width - gap : snap.Left + (snap.Width - width) / 2;
                int top = layout == DockLayout.RightTab ? snap.Top + (snap.Height - height) / 2 : snap.Bottom + gap;
                NativeGlass.MoveWindow(source.Handle,
                    Math.Clamp(left, work.Left + gap, Math.Max(work.Left + gap, work.Right - width - gap)),
                    Math.Clamp(top, work.Top + gap, Math.Max(work.Top + gap, work.Bottom - height - gap)));
            }
        }

        UpdateTickInterval();
        RenderPosition();
        RefreshPlaybackTimer();
        RefreshAudioCaptureState();
        if (dragPointer is null)
        {
            PlayButton.Focus();
            RevealContent(GlassSurface);
            ScheduleSave();
        }
    }

    private async Task VerifyDockLayoutsAsync(string directory)
    {
        // Use physical coordinates for a 150% DPI monitor left of the primary screen.
        var work = new DrawingRectangle(-1800, 20, 1800, 960);
        var center = new DrawingPoint(-900, 42);
        Require(FindDockTarget(new DrawingPoint(-950, 120), center,
            new DrawingRectangle(-1180, 15, 560, 202), work, 1.5) == DockLayout.TopPlayer,
            "Upward drag near the monitor center selects the top dock");
        Require(FindDockTarget(new DrawingPoint(-250, 250), new DrawingPoint(-42, 250),
            new DrawingRectangle(-370, 210, 420, 202), work, 1.5) == DockLayout.RightTab,
            "Rightward drag selects the right monitor edge");
        Require(FindDockTarget(new DrawingPoint(-49, 520), new DrawingPoint(-44, 500),
            new DrawingRectangle(-368, 450, 350, 202), work, 1.5) == DockLayout.Floating,
            "Small sideways adjustment near the edge does not dock");
        Require(DockOrigin(DockLayout.TopPlayer, work, 560, 81, 0, 12) == new DrawingPoint(-1180, 32) &&
            DockOrigin(DockLayout.RightTab, work, 51, 111, 976, 12) == new DrawingPoint(-51, 857),
            "Dock positions use the current monitor work area and DPI-scaled dimensions");

        ApplyMode("Artwork");
        Height += 12;
        _floatingBounds = new Rect(Left, Top, Width, Height);
        var sizeBeforeDock = _floatingBounds.Size;
        ApplyDemo(105);
        ApplySnapshot(_snapshot with { Position = 105, Playing = true });
        SetWaveColors("Prism");
        DockAt(DockLayout.RightTab, work, 400);
        Require(EdgeTabSurface.IsVisible && !GlassSurface.IsVisible && !TopPlayerSurface.IsVisible &&
            !_tick.IsEnabled && Width == EdgeTabWidth && _settings.Mode == "Artwork",
            "Right edge leaves only an arrow tab and suspends the waveform timer");
        Screenshot(directory, "23-right-edge-tab");
        EdgeTabButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Require(_dockLayout == DockLayout.Floating && GlassSurface.IsVisible && LargeArtBorder.IsVisible &&
            Width == sizeBeforeDock.Width && Height == sizeBeforeDock.Height, "The tab restores the original view and size");

        DockAt(DockLayout.TopPlayer, work, work.Top);
        Require(TopPlayerSurface.IsVisible && !GlassSurface.IsVisible && !EdgeTabSurface.IsVisible &&
            DockTrackTitle.Text == TrackTitle.Text && DockTrackArtist.Text == _snapshot.Artist &&
            DockPlayButton.IsEnabled && DockPreviousButton.IsEnabled && DockNextButton.IsEnabled && DockImmersiveButton.IsVisible &&
            DockProgressScale.ScaleX is > 0 and < 1 && _tick.Interval.TotalMilliseconds == 200,
            "Top player shows current metadata and working controls with a reduced update rate");
        Require(DockImmersiveButton.ActualWidth >= 26 && AutomationProperties.GetAcceleratorKey(DockImmersiveButton) == "F11",
            "Top dock exposes one-click immersive mode without expanding the player");
        Require(DockWave.Data is { Bounds.Height: > 1 } && ReferenceEquals(DockWave.Fill, PlaybackWave.Fill),
            "Top dock uses the selected waveform colors and renders a real wave");
        Require(ReferenceEquals(DockPlayButton.Style, DockPreviousButton.Style) &&
            ReferenceEquals(DockPlayButton.Style, DockNextButton.Style) &&
            Equals(DockPlayButton.Background, DockPreviousButton.Background) &&
            Equals(DockPlayButton.Background, DockNextButton.Background) &&
            DockPlayButton.ActualWidth > DockNextButton.ActualWidth,
            "The dock uses a shared button finish with a larger play/pause control");
        SetWaveEnabled(false);
        Require(DockWave.Data is null && DockProgressScale.ScaleX > 0, "Waveform off keeps a plain docked progress line");
        SetWaveEnabled(true);
        Screenshot(directory, "24-top-center-player");
        DockExpandButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await Dispatcher.InvokeAsync(UpdateLayout, System.Windows.Threading.DispatcherPriority.Render);
        Require(_dockLayout == DockLayout.TopPlayer && DockDetails.IsVisible && Math.Abs(Height - TopDetailsHeight) < 1 &&
            DockChevronRotation.Angle == 180 && !GlassSurface.IsVisible,
            $"Top chevron expands details in place (layout {_dockLayout}, details {DockDetails.IsVisible}, height {Height}, chevron {DockChevronRotation.Angle})");
        Require(!string.IsNullOrEmpty(DockDurationText.Text) && DockToolsButton.IsVisible && DockFloatButton.IsVisible,
            "Docked details show the duration and playback actions");
        Screenshot(directory, "25-dock-details");
        DockToolsButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Require(_overflowTrigger == DockToolsButton && _overflowWindow is { IsVisible: true } && _dockLayout == DockLayout.TopPlayer,
            "Playback tools work from the expanded dock");
        DockExpandButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Require(_dockLayout == DockLayout.TopPlayer && !DockDetails.IsVisible && Math.Abs(Height - TopPlayerHeight) < 1 && _overflowWindow is null,
            "The chevron closes details and their menu while staying docked");
        DockPlayButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Require(AutomationProperties.GetName(DockPlayButton) == "Play" && !_tick.IsEnabled,
            "Top player's pause button stops playback and visual ticks");
        string priorTitle = DockTrackTitle.Text;
        DockNextButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await Dispatcher.InvokeAsync(() => { }, System.Windows.Threading.DispatcherPriority.Render);
        Require(DockTrackTitle.Text != priorTitle && DockTrackTitle.Text == TrackTitle.Text &&
            DockTrackArtist.Text == _snapshot.Artist, "Top player's next button updates the displayed track");
        DockExpandButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        DockFloatButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Require(GlassSurface.IsVisible && !TopPlayerSurface.IsVisible && _settings.Mode == "Artwork" &&
            Width == sizeBeforeDock.Width && Height == sizeBeforeDock.Height, "Float player restores Artwork at its previous size");
    }

    private void RefreshPlaybackTimer()
    {
        bool needsPlaybackTicks = _immersive is not null || _dockLayout == DockLayout.Floating ||
            (_snapshot.Playing && (_dockLayout == DockLayout.TopPlayer || _loop?.End is not null));
        if (IsVisible && !_disposed && !_cardMoving && needsPlaybackTicks)
            _tick.Start();
        else
            _tick.Stop();
    }
}
