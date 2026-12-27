using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using Cadence.Core;
using Windows.Media;

namespace Cadence.Windows;

internal sealed class ImmersivePlayer : Grid
{
    private static readonly Brush Green = new SolidColorBrush(Color.FromRgb(30, 215, 96));
    private static readonly Brush Soft = new SolidColorBrush(Color.FromRgb(197, 197, 197));
    private readonly WidgetWindow _owner;
    private readonly Grid _layout = new() { VerticalAlignment = VerticalAlignment.Bottom };
    private readonly Border _art = new() { CornerRadius = new CornerRadius(5), Margin = new Thickness(0, 0, 12, 0) };
    private readonly TextBlock _title = Label(15, Brushes.White, FontWeights.SemiBold);
    private readonly TextBlock _artist = Label(13, Soft, FontWeights.Normal);
    private readonly TextBlock _elapsed = Label(12, Soft, FontWeights.Normal);
    private readonly TextBlock _duration = Label(12, Soft, FontWeights.Normal);
    private readonly TextBlock _previewTime = Label(13, new SolidColorBrush(Color.FromRgb(163, 241, 204)), FontWeights.SemiBold);
    internal TextBlock PreviewLine { get; } = Label(14, Brushes.White, FontWeights.SemiBold);
    private readonly Border _preview = new()
    {
        Background = new SolidColorBrush(Color.FromArgb(242, 19, 22, 32)), CornerRadius = new CornerRadius(10),
        BorderBrush = new SolidColorBrush(Color.FromArgb(65, 255, 255, 255)), BorderThickness = new Thickness(1),
        Padding = new Thickness(14, 8, 14, 8), VerticalAlignment = VerticalAlignment.Top, HorizontalAlignment = HorizontalAlignment.Left,
        Visibility = Visibility.Collapsed, IsHitTestVisible = false
    };
    private readonly Button _mark, _previous, _next, _shuffle, _repeat, _mute;
    private readonly Slider _volume;
    private readonly StackPanel _center = new() { MaxWidth = 760 };
    private readonly StackPanel _output = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
    private MediaSnapshot? _last;
    private bool _updating, _marked, _liked, _markBusy;
    private readonly Button _exit;
    private int _lastSecond = -1;
    internal Button PlayButton { get; }
    internal Button VisualizerButton { get; }
    internal Button LibraryButton { get; }
    internal Slider Timeline { get; }
    internal Path WaveBack { get; } = new() { IsHitTestVisible = false, ClipToBounds = true, Opacity = .56 };
    internal Path WaveFront { get; } = new() { IsHitTestVisible = false, ClipToBounds = true };
    internal Border LoopRange { get; } = new()
    {
        IsHitTestVisible = false, Background = Brushes.Aquamarine, HorizontalAlignment = HorizontalAlignment.Left,
        VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 4),
        Height = 3, CornerRadius = new CornerRadius(1.5), Visibility = Visibility.Collapsed
    };
    private Brush _played = Brushes.White;
    private (double Width, double Position, double Duration, bool Reduced, double Radius)? _waveFrame;
    internal double ThumbRadius { get; private set; } = 6.5;

    internal ImmersivePlayer(WidgetWindow owner)
    {
        _owner = owner;
        Height = 145;
        VerticalAlignment = VerticalAlignment.Bottom;
        Background = new LinearGradientBrush(new GradientStopCollection
        {
            new(Color.FromArgb(0, 0, 0, 0), 0), new(Color.FromArgb(225, 0, 0, 0), 0.42),
            new(Colors.Black, 0.80)
        }, new Point(0, 0), new Point(0, 1));
        Children.Add(_layout);
        _layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        for (int i = 0; i < 3; i++) _layout.ColumnDefinitions.Add(new ColumnDefinition());

        _mark = ActionButton("Mark track", "mark");
        var metadata = new DockPanel { HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center };
        DockPanel.SetDock(_mark, Dock.Right);
        metadata.Children.Add(_art);
        metadata.Children.Add(_mark);
        metadata.Children.Add(new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { _title, _artist } });
        _layout.Children.Add(metadata);

        _shuffle = ActionButton("Shuffle", "shuffle");
        _previous = ActionButton("Previous track", "previous");
        _previous.Content = Icon("M4,4 H7 V20 H4 Z M20,4 L8,12 L20,20 Z", Brushes.White, true, 23);
        PlayButton = ActionButton("Play", "toggle");
        PlayButton.Style = (Style)FindResource("PlayButtonStyle");
        PlayButton.Width = PlayButton.Height = 40;
        PlayButton.Margin = new Thickness(9, 0, 9, 0);
        PlayButton.Background = Brushes.White;
        PlayButton.BorderThickness = new Thickness(0);
        _next = ActionButton("Next track", "next");
        _next.Content = Icon("M17,4 H20 V20 H17 Z M4,4 L16,12 L4,20 Z", Brushes.White, true, 23);
        _repeat = ActionButton("Repeat", "repeat");
        _center.Children.Add(new StackPanel
        {
            Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center,
            Children = { _shuffle, _previous, PlayButton, _next, _repeat }
        });
        Timeline = Rail("Playback position", 5);
        Timeline.ToolTip = null;
        PreviewLine.Margin = new Thickness(11, 0, 0, 0);
        _preview.Child = new DockPanel { Children = { _previewTime, PreviewLine } };
        Children.Add(_preview);
        Timeline.MouseMove += (_, e) =>
        {
            if (Timeline.Template.FindName("PART_Track", Timeline) is Track track)
                PreviewAt(track.ValueFromPoint(e.GetPosition(track)), e.GetPosition(this).X);
        };
        Timeline.MouseLeave += (_, _) => { if (!Timeline.IsMouseCaptured) HidePreview(); };
        Timeline.LostMouseCapture += (_, _) => HidePreview();
        Timeline.Height = 32;
        Timeline.ValueChanged += async (_, _) =>
        {
            if (!_updating && !Timeline.IsMouseCaptured && Timeline.IsEnabled)
                await _owner.ImmersiveCommandAsync("seek", Timeline.Value);
        };
        var seek = new DockPanel { Margin = new Thickness(0, 3, 0, 0) };
        _elapsed.TextAlignment = TextAlignment.Right;
        DockPanel.SetDock(_duration, Dock.Right);
        seek.Children.Add(_elapsed);
        seek.Children.Add(_duration);
        seek.Children.Add(new Grid { Margin = new Thickness(10, 0, 10, 0), Height = Timeline.Height,
            Children = { WaveBack, WaveFront, Timeline, LoopRange } });
        _center.Children.Add(seek);
        _layout.Children.Add(_center);

        _mute = ActionButton("Mute", "mute");
        _volume = Rail("Volume", 2);
        _volume.Maximum = 100;
        _volume.IsSnapToTickEnabled = true;
        _volume.ValueChanged += async (_, _) =>
        {
            if (_updating) return;
            await _owner.ImmersiveCommandAsync("volume", _volume.Value);
            ShowVolume(false);
        };
        var exit = _exit = ActionButton("Exit fullscreen (Esc)", "exit");
        exit.Content = Icon("M3,9 H9 V3 M15,3 V9 H21 M3,15 H9 V21 M15,21 V15 H21", Brushes.White);
        VisualizerButton = ActionButton("Change visualizer", "scene");
        VisualizerButton.Content = Icon("M3,17 L9,8 15,17 M12,13 L16,7 21,17 Z M3,17 H21 M6,4 A2,2 0 1 1 5.99,4 Z", Soft);
        AutomationProperties.SetAcceleratorKey(VisualizerButton, "V");
        LibraryButton = ActionButton("Playlists and library (P)", "library");
        AutomationProperties.SetAcceleratorKey(LibraryButton, "P");
        SetLibraryState(false);
        _output.Children.Add(LibraryButton);
        _output.Children.Add(VisualizerButton);
        _output.Children.Add(_mute);
        _output.Children.Add(_volume);
        _output.Children.Add(exit);
        SetColumn(_output, 2);
        _layout.Children.Add(_output);
        SizeChanged += (_, _) => ArrangeControls();
    }

    internal void HidePreview() => _preview.Visibility = Visibility.Collapsed;

    internal void UpdateLoop(double? start, double? end)
    {
        double width = Timeline.ActualWidth - ThumbRadius * 2;
        if (start is not double a || end is not double b || width <= 0 || Timeline.Maximum <= 0)
        {
            if (LoopRange.Visibility != Visibility.Collapsed) LoopRange.Visibility = Visibility.Collapsed;
            return;
        }
        double perSecond = width / Timeline.Maximum;
        double left = ThumbRadius + a * perSecond;
        if (LoopRange.RenderTransform is not TranslateTransform t || t.X != left)
            LoopRange.RenderTransform = new TranslateTransform(left, 0);
        LoopRange.Width = Math.Max(3, (b - a) * perSecond);
        LoopRange.Visibility = Visibility.Visible;
    }

    internal void UpdateWave(bool enabled, bool reduced, Brush played, double[]? bands)
    {
        // Reuse the widget's brushes and geometry, including the static reduced-motion profile.
        Brush rail = enabled ? played : Brushes.White;
        if (!ReferenceEquals(rail, _played))
        {
            _played = rail;
            Timeline.Resources["PlayedTrackBrush"] = Timeline.IsMouseOver ? Green : rail;
            Timeline.Resources["CardAccentBrush"] = enabled ? _owner.Resources["CardAccentBrush"] : Brushes.White;
        }
        double width = Timeline.ActualWidth - ThumbRadius * 2;
        if (!enabled || width <= 0 || Timeline.Maximum <= 0 || Timeline.Value <= 0)
        {
            if (_waveFrame != null || WaveFront.Data != null) WaveFront.Data = WaveBack.Data = null;
            _waveFrame = null;
            return;
        }
        var frame = (width, Timeline.Value, Timeline.Maximum, reduced, ThumbRadius);
        if (bands == null && _waveFrame == frame && ReferenceEquals(WaveFront.Fill, _owner.PlaybackWave.Fill)) return;
        _waveFrame = bands == null ? frame : null;
        WaveBack.Fill = _owner.WaveBackLayer.Fill;
        WaveFront.Fill = _owner.PlaybackWave.Fill;
        _owner.RenderWaveLayers(WaveBack, WaveFront, ThumbRadius, Timeline.Height * .5,
            width * Timeline.Value / Timeline.Maximum, Timeline.Value, bands);
    }

    internal void PreviewAt(double seconds, double pointerX)
    {
        if (!Timeline.IsEnabled || !double.IsFinite(seconds)) { HidePreview(); return; }
        double time = Math.Clamp(seconds, 0, Timeline.Maximum);
        _previewTime.Text = PlaybackClock.Format(time);
        PreviewLine.Text = _owner.LyricAtPosition(time);
        PreviewLine.Visibility = string.IsNullOrWhiteSpace(PreviewLine.Text) ? Visibility.Collapsed : Visibility.Visible;
        _preview.MaxWidth = Math.Clamp(ActualWidth - 36, 135, 460);
        _preview.Visibility = Visibility.Visible;
        _preview.Measure(new Size(_preview.MaxWidth, double.PositiveInfinity));
        double width = _preview.DesiredSize.Width;
        double x = Math.Clamp(pointerX - width * 0.5, 12, Math.Max(12, ActualWidth - width - 12));
        _preview.RenderTransform = new TranslateTransform(x, ActualWidth < 960 ? -32 : 4);
    }

    private void ArrangeControls()
    {
        bool narrow = ActualWidth < 960;
        double inset = narrow ? 12 : 24;
        _layout.Margin = new Thickness(inset, 0, inset, narrow ? 7 : 14);
        _layout.ColumnDefinitions[1].Width = new GridLength(narrow ? 0 : 1.72, GridUnitType.Star);
        _layout.ColumnDefinitions[2].Width = narrow ? GridLength.Auto : new GridLength(1, GridUnitType.Star);
        SetColumn(_center, narrow ? 0 : 1);
        SetColumnSpan(_center, narrow ? 3 : 1);
        SetRow(_center, narrow ? 1 : 0);
        _center.Margin = narrow ? new Thickness(0, 6, 0, 0) : new Thickness(8, 0, 8, 0);
        _art.Width = _art.Height = narrow ? 44 : 58;
        _volume.Width = narrow ? Math.Clamp(ActualWidth * 0.16, 54, 100) : 112;
        _volume.Visibility = ActualWidth < 450 ? Visibility.Collapsed : Visibility.Visible;
        _exit.Visibility = ActualWidth < 520 || (!narrow && ActualWidth < 1060) ? Visibility.Collapsed : Visibility.Visible;
        VisualizerButton.Visibility = ActualWidth < 385 ? Visibility.Collapsed : Visibility.Visible;
    }

    internal void SetLibraryState(bool open)
    {
        LibraryButton.Content = Icon("M3,5 V19 M8,5 V19 M13,5 L19,19", open ? Green : Brushes.White);
        AutomationProperties.SetItemStatus(LibraryButton, open ? "Expanded" : "Collapsed");
    }

    internal void DescribeVisualizer(string name) => Describe(VisualizerButton, $"{name} · Change visualizer (V)");

    private Button ActionButton(string label, string command)
    {
        var button = new Button { Width = 38, Height = 38, Padding = new Thickness(0),
            FocusVisualStyle = null, VerticalAlignment = VerticalAlignment.Center };
        Describe(button, label);
        button.Click += async (_, _) =>
        {
            double value = command == "repeat" ? _last?.RepeatMode switch
            {
                MediaPlaybackAutoRepeatMode.None => (int)MediaPlaybackAutoRepeatMode.List,
                MediaPlaybackAutoRepeatMode.List => (int)MediaPlaybackAutoRepeatMode.Track,
                _ => 0
            } : 0;
            await _owner.ImmersiveCommandAsync(command, value);
        };
        return button;
    }

    private Slider Rail(string label, double step)
    {
        var slider = new Slider
        {
            Template = _owner.ProgressSlider.Template, Cursor = Cursors.Hand, Height = 24,
            FocusVisualStyle = null, SmallChange = step, LargeChange = 10
        };
        Describe(slider, label);
        slider.Resources["PlayedTrackBrush"] = Brushes.White;
        slider.Resources["CardAccentBrush"] = Brushes.White;
        slider.Resources["CardAccentColor"] = Colors.White;
        slider.Resources["CardPlayheadGlowOpacity"] = 0d;
        slider.MouseEnter += (_, _) => slider.Resources["PlayedTrackBrush"] = Green;
        slider.MouseLeave += (_, _) => slider.Resources["PlayedTrackBrush"] = slider == Timeline ? _played : Brushes.White;
        slider.Loaded += (_, _) =>
        {
            if (slider.Template.FindName("PART_Track", slider) is Track track)
            {
                track.Thumb.Width = track.Thumb.Height = slider == Timeline ? 13 : 11;
                if (slider == Timeline)
                    track.Thumb.SizeChanged += (_, args) => ThumbRadius = args.NewSize.Width / 2;
            }
        };
        void Scrub(MouseEventArgs e)
        {
            if (slider.Template.FindName("PART_Track", slider) is not Track track) return;
            double target = track.ValueFromPoint(e.GetPosition(track));
            if (!double.IsFinite(target)) return;
            slider.Value = Math.Clamp(slider == Timeline ? target : Math.Round(target), 0, slider.Maximum);
            if (slider == Timeline)
            {
                DisplayPosition(slider.Value);
                PreviewAt(slider.Value, e.GetPosition(this).X);
            }
        }
        slider.PreviewMouseLeftButtonDown += (_, e) =>
        {
            if (!slider.CaptureMouse()) return;
            slider.Focus();
            e.Handled = true;
            Scrub(e);
        };
        slider.PreviewMouseMove += (_, e) => { if (slider.IsMouseCaptured) Scrub(e); };
        slider.PreviewMouseLeftButtonUp += async (_, e) =>
        {
            if (!slider.IsMouseCaptured) return;
            e.Handled = true;
            Scrub(e);
            slider.ReleaseMouseCapture();
            if (slider == Timeline) await _owner.ImmersiveCommandAsync("seek", slider.Value);
        };
        return slider;
    }

    internal void RefreshVolume()
    {
        if (_volume.IsMouseCaptured) return;
        var (percent, muted) = _owner.ImmersiveVolume();
        _updating = true;
        _volume.Value = percent;
        _updating = false;
        ShowVolume(muted);
    }

    private void ShowVolume(bool muted)
    {
        string target = _owner.ImmersiveVolumeLabel;
        Describe(_mute, (muted ? "Unmute " : "Mute ") + target);
        Describe(_volume, $"{target} · {_volume.Value:0}%");
        _volume.Opacity = muted ? 0.5 : 1;
        _mute.Content = Icon("M2,9 H6 L12,4 V20 L6,15 H2 Z " + (muted || _volume.Value == 0
            ? "M16,9 L22,15 M16,15 L22,9" : "M16,8 Q20,12 16,16 M19,5 Q26,12 19,19"), Brushes.White);
    }

    internal void Update(MediaSnapshot snapshot, ImageSource? cover, double position, bool marked)
    {
        bool liked = _owner.SpotifyMarkActive;
        if (!ReferenceEquals(snapshot, _last) || marked != _marked || liked != _liked || _markBusy != _owner.SpotifyMarkBusy)
        {
            if (!snapshot.IsSameTrack(_last ?? snapshot) || !snapshot.CanSeek)
            {
                if (Timeline.IsMouseCaptured) Timeline.ReleaseMouseCapture();
                HidePreview();
            }
            _last = snapshot;
            _marked = marked;
            _liked = liked;
            _markBusy = _owner.SpotifyMarkBusy;
            _mark.IsEnabled = !_markBusy;
            _title.Text = snapshot.HasTrack ? snapshot.Title : "Waiting for playback";
            _artist.Text = snapshot.HasTrack ? snapshot.Artist : snapshot.Message;
            _title.ToolTip = _title.Text;
            _artist.ToolTip = _artist.Text;
            _art.Visibility = cover is null ? Visibility.Collapsed : Visibility.Visible;
            _art.Background = cover is null ? null : new ImageBrush(cover) { Stretch = Stretch.UniformToFill };
            _mark.Visibility = snapshot.HasTrack ? Visibility.Visible : Visibility.Collapsed;
            _mark.Content = Icon("M12,2 A10,10 0 1 1 11.99,2 Z " + (marked || liked
                ? "M7,12 L11,16 L17,9" : "M7,12 H17 M12,7 V17"), marked || liked ? Green : Soft);
            Describe(_mark, _markBusy ? "Updating Spotify…" : liked ? "Liked on Spotify" : marked ? "Remove track mark" : "Mark track in Cadence");
            _shuffle.Visibility = snapshot.ShuffleActive.HasValue ? Visibility.Visible : Visibility.Hidden;
            _shuffle.Content = Icon("M2,6 H5 C10,6 14,18 18,18 H22 M19,15 L22,18 L19,21 M2,18 H5 Q8,18 10,15 M14,9 Q16,6 18,6 H22 M19,3 L22,6 L19,9",
                snapshot.ShuffleActive == true ? Green : Soft);
            Describe(_shuffle, snapshot.ShuffleActive == true ? "Turn shuffle off" : "Turn shuffle on");
            _previous.IsEnabled = snapshot.CanPrevious;
            _next.IsEnabled = snapshot.CanNext;
            PlayButton.IsEnabled = snapshot.CanToggle;
            PlayButton.Content = Icon(snapshot.Playing ? "M5,3 H10 V21 H5 Z M14,3 H19 V21 H14 Z" : "M6,3 L21,12 L6,21 Z", Brushes.Black, true, 22);
            Describe(PlayButton, snapshot.Playing ? "Pause" : "Play");
            var repeat = snapshot.RepeatMode;
            _repeat.Visibility = repeat.HasValue ? Visibility.Visible : Visibility.Hidden;
            _repeat.Content = Icon("M3,11 V9 Q3,5 7,5 H18 L15,2 M18,5 L15,8 M21,13 V15 Q21,19 17,19 H6 L9,16 M6,19 L9,22 " +
                (repeat == MediaPlaybackAutoRepeatMode.Track ? "M10,11 L12,9 V15" : ""),
                repeat == MediaPlaybackAutoRepeatMode.None ? Soft : Green);
            Describe(_repeat, repeat switch
            {
                MediaPlaybackAutoRepeatMode.List => "Repeating all · Repeat one",
                MediaPlaybackAutoRepeatMode.Track => "Repeating one · Turn repeat off",
                _ => "Repeat all"
            });
            Timeline.IsEnabled = snapshot.CanSeek && snapshot.Duration > 0;
            Timeline.Opacity = Timeline.IsEnabled ? 1 : 0.5;
            _duration.Text = PlaybackClock.Format(snapshot.Duration);
            _elapsed.Width = _duration.Width = snapshot.Duration >= 3600 ? 57 : 40;
        }
        if (Timeline.IsMouseCaptured) return;
        _updating = true;
        Timeline.Maximum = double.IsFinite(snapshot.Duration) ? Math.Max(0, snapshot.Duration) : 0;
        Timeline.Value = position;
        _updating = false;
        DisplayPosition(position);
    }

    private void DisplayPosition(double seconds)
    {
        if (_lastSecond == (int)seconds) return;
        _lastSecond = (int)seconds;
        _elapsed.Text = PlaybackClock.Format(seconds);
    }

    private static void Describe(Control control, string text)
    {
        control.ToolTip = text;
        AutomationProperties.SetName(control, text);
    }

    private static TextBlock Label(double size, Brush color, FontWeight weight) => new()
    {
        FontSize = size, FontWeight = weight, Foreground = color,
        TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center
    };

    private static Viewbox Icon(string data, Brush color, bool filled = false, double size = 20) => new()
    {
        Width = size, Height = size,
        Child = new Path
        {
            Width = 24, Height = 24, Data = Geometry.Parse(data),
            Fill = filled ? color : null, Stroke = filled ? null : color, StrokeThickness = 2,
            StrokeLineJoin = PenLineJoin.Round, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round
        }
    };
}
