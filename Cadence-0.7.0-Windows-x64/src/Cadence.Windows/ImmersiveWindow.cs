using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;
using Cadence.Core;

namespace Cadence.Windows;

internal sealed class ImmersiveWindow : Window
{
    private readonly Grid _background = new() { ClipToBounds = true, IsHitTestVisible = false };
    private readonly Grid _chrome = new();
    // A WPF FocusVisualStyle is drawn above the fading visual tree. Keep the
    // keyboard indicator in the same layer as the buttons and sliders instead.
    internal Border KeyboardCue { get; } = new()
    {
        HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top,
        BorderThickness = new Thickness(1.5), BorderBrush = Brushes.White, CornerRadius = new CornerRadius(9),
        Visibility = Visibility.Collapsed, IsHitTestVisible = false
    };
    private bool _keyboardMode;
    internal bool ControlsHidden => _hidden;
    internal FrameworkElement Visualizer => (FrameworkElement)_background.Children[_background.Children.Count - 1];
    internal ImmersivePicker Picker { get; } = new();
    internal Point PointerTarget { get; private set; } = new(0.5, 0.5);
    internal ImmersiveLyrics Lyrics { get; } = new();
    internal OfflineEnglish English { get; }
    internal ImmersivePlayer Player { get; }
    internal ImmersiveRhythm Rhythm { get; } = new();
    internal FireflyLayer Sparks { get; } = new();
    internal Button PhraseButton { get; } = new()
    {
        Padding = new Thickness(12, 9, 12, 9), VerticalAlignment = VerticalAlignment.Top,
        HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 25, 84, 0),
        FocusVisualStyle = null
    };
    private readonly TextBlock _phraseLabel = new() { FontSize = 13, FontWeight = FontWeights.SemiBold,
        Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
    private (bool Active, bool Enabled, double? Start, double? End)? _phraseState;
    private int _tap;
    private bool _closingGallery;
    private static readonly Color[] FlareColors =
    [
        Color.FromRgb(90, 254, 226), Color.FromRgb(255, 165, 95), Color.FromRgb(209, 143, 255),
        Color.FromRgb(255, 121, 169), Color.FromRgb(125, 194, 255)
    ];
    internal Button ExitButton { get; } = new();
    internal bool ReducedMotion { get; set; }

    private readonly DispatcherTimer _idle = new() { Interval = TimeSpan.FromSeconds(2.6) };
    private Point? _lastPointer;
    private bool _hidden;

    internal ImmersiveWindow(WidgetWindow owner)
    {
        Owner = owner;
        Title = "Cadence · Immersive lyrics";
        ShowInTaskbar = true;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        Left = owner.Left;
        Top = owner.Top;
        Background = Brushes.Black;
        Player = new ImmersivePlayer(owner);
        English = new OfflineEnglish(Lyrics, Picker);
        Picker.EnglishButton.Click += (_, _) => owner.ToggleEnglish();
        ConfigureExitButton();
        var loopIcon = new Path { Data = Geometry.Parse("M2,10 V7 Q2,4 5,4 H16 M12,0 L16,4 12,8 M18,10 V13 Q18,16 15,16 H4 M8,12 L4,16 8,20"),
            Stroke = Brushes.White, StrokeThickness = 1.7, StrokeLineJoin = PenLineJoin.Round,
            VerticalAlignment = VerticalAlignment.Center };
        PhraseButton.Content = new StackPanel { Orientation = Orientation.Horizontal, Children = { loopIcon, _phraseLabel } };
        AutomationProperties.SetAcceleratorKey(PhraseButton, "R");
        PhraseButton.Click += async (_, _) => await owner.TogglePhraseAsync();
        _chrome.Children.Add(Player);
        _chrome.Children.Add(PhraseButton);
        _chrome.Children.Add(Picker);
        Picker.Chosen += owner.SetImmersiveView;
        Picker.OpenChanged += FitGallery;
        _chrome.Children.Add(ExitButton);
        _chrome.Children.Add(KeyboardCue);
        Content = new Grid { Children = { _background, Sparks, Lyrics, _chrome } };
        GotKeyboardFocus += (_, _) => UpdateCue();
        Picker.Toggle.SizeChanged += (_, _) => UpdateCue();
        LostKeyboardFocus += (_, _) => KeyboardCue.Visibility = Visibility.Collapsed;
        SizeChanged += (_, args) => { Picker.Fit(args.NewSize); FitGallery(); UpdateCue(); };

        Loaded += (_, _) => { FillMonitor(); Player.RefreshVolume(); RevealControls(); };
        Activated += (_, _) => RevealControls();
        Closed += (_, _) => { _idle.Stop(); Sparks.Clear(); English.Dispose(); };
        PreviewMouseMove += (_, e) =>
        {
            var position = e.GetPosition(this);
            if (_lastPointer == position) return;
            _lastPointer = position;
            PointerTarget = new Point(position.X / Math.Max(1, ActualWidth), position.Y / Math.Max(1, ActualHeight));
            RevealControls();
        };
        PreviewMouseDown += (_, _) =>
        {
            _keyboardMode = false;
            UpdateCue();
            RevealControls();
            _closingGallery = Picker.IsOpen && !Picker.IsMouseOver;
            if (_closingGallery) Picker.SetOpen(false);
        };
        MouseLeftButtonDown += (_, e) =>
        {
            if (_closingGallery || _chrome.IsMouseOver || Lyrics.PlainScroll.IsVisible || ReducedMotion) return;
            Point point = e.GetPosition(this);
            Emit(new Point(point.X / Math.Max(1, ActualWidth), point.Y / Math.Max(1, ActualHeight)));
        };
        PreviewMouseWheel += (_, _) => RevealControls();
        PreviewKeyDown += async (_, e) =>
        {
            if (e.Key == Key.B && Keyboard.Modifiers == ModifierKeys.None)
            {
                e.Handled = true;
                // Keep the controls hidden when tapping along with a track.
                if (!e.IsRepeat && !ReducedMotion)
                    Emit(new Point(_tap % 2 == 0 ? .18 : .82, .25 + (_tap * .317 % .5)));
                return;
            }
            RevealControls();
            if (e.Key is Key.Tab or Key.Left or Key.Right or Key.Up or Key.Down)
            {
                _keyboardMode = true;
                UpdateCue();
            }
            if (e.Key == Key.Escape && Picker.IsOpen)
            {
                _keyboardMode = false;
                UpdateCue();
                Picker.SetOpen(false);
                e.Handled = true;
                return;
            }
            if (e.Key is Key.V or Key.L or Key.G or Key.C or Key.R or Key.T && Keyboard.Modifiers == ModifierKeys.None)
            {
                e.Handled = true;
                if (e.IsRepeat) return;
                _keyboardMode = false;
                UpdateCue();
                if (e.Key == Key.G) Picker.SetOpen(!Picker.IsOpen);
                else if (e.Key == Key.T) owner.ToggleEnglish();
                else if (e.Key == Key.C) owner.ChangeInk();
                else if (e.Key == Key.R) await owner.TogglePhraseAsync();
                else if (e.Key == Key.L) owner.ChangeLyricLayout();
                else owner.ChangeVisualizer();
                return;
            }
            if (e.Key is not (Key.Escape or Key.F11)) return;
            e.Handled = true;
            if (!e.IsRepeat) Close();
        };
        _idle.Tick += (_, _) =>
        {
            if (Mouse.LeftButton == MouseButtonState.Pressed && IsMouseOver) return;
            HideControls();
        };
    }

    private void Emit(Point position)
    {
        Sparks.Burst(position, FlareColors[_tap % FlareColors.Length], .65 + .15 * (_tap % 3));
        _tap = (_tap + 1) % 10000;
    }

    internal void SetPhraseState(bool active, bool enabled, double? start, double? end)
    {
        if (_phraseState == (active, enabled, start, end)) return;
        _phraseState = (active, enabled, start, end);
        PhraseButton.IsEnabled = enabled;
        PhraseButton.Visibility = enabled && ActualWidth >= 366 ? Visibility.Visible : Visibility.Collapsed;
        _phraseLabel.Text = active ? "Looping" : "Loop line";
        _phraseLabel.Foreground = active ? Brushes.Aquamarine : Brushes.White;
        PhraseButton.Background = new SolidColorBrush(active ? Color.FromArgb(225, 16, 65, 65) : Color.FromArgb(180, 12, 15, 24));
        string label = active ? $"Stop loop · {PlaybackClock.Format(start ?? 0)} – {PlaybackClock.Format(end ?? 0)} (R)"
            : "Replay and loop the current lyric (R)";
        PhraseButton.ToolTip = label;
        AutomationProperties.SetName(PhraseButton, label);
    }

    internal async void ReportLoopFailure()
    {
        _phraseLabel.Text = "Seek failed";
        await System.Threading.Tasks.Task.Delay(2000);
        if (_phraseLabel.Text == "Seek failed") _phraseLabel.Text = "Loop line";
    }

    internal void FitGallery()
    {
        // Give the gallery its own column on desktop. On narrow screens the
        // background becomes a full-size preview until the selection is made.
        bool wide = ActualWidth >= 900;
        bool vinyl = _background.Children.Count > 0 && Visualizer is VinylScene;
        bool planet = _background.Children.Count > 0 && Visualizer is EclipseScene && Lyrics.Layout == "Flow";
        bool upright = ActualWidth < ActualHeight * 1.14;
        double lower = planet ? ActualHeight * .105 : 0;
        Lyrics.Margin = Picker.IsOpen && wide ? new Thickness(428, 0, 0, lower) :
            !vinyl ? new Thickness(0, 0, 0, lower) : upright ? new Thickness(0, ActualHeight * .28, 0, 0) :
            new Thickness(ActualWidth * .025, 0, ActualWidth * .43, 0);
        _phraseLabel.Visibility = ActualWidth < 520 ? Visibility.Collapsed : Visibility.Visible;
        PhraseButton.Visibility = ActualWidth >= 366 && PhraseButton.IsEnabled ? Visibility.Visible : Visibility.Collapsed;
        Lyrics.Opacity = Picker.IsOpen && !wide ? 0 : 1;
        Lyrics.IsHitTestVisible = !Picker.IsOpen;
        _idle.Interval = TimeSpan.FromSeconds(Picker.IsOpen ? 8 : 2.6);
        if (!_hidden && IsVisible) { _idle.Stop(); _idle.Start(); }
    }

    private void UpdateCue()
    {
        KeyboardCue.Visibility = Visibility.Collapsed;
        if (!_keyboardMode || _hidden || Keyboard.FocusedElement is not Control control ||
            control is not (Button or Slider) || !_chrome.IsAncestorOf(control) || !control.IsVisible) return;
        var position = control.TranslatePoint(new Point(), _chrome);
        KeyboardCue.Width = control.ActualWidth;
        KeyboardCue.Height = control.ActualHeight;
        KeyboardCue.RenderTransform = new TranslateTransform(position.X, position.Y);
        KeyboardCue.Visibility = Visibility.Visible;
    }

    private void HideControls()
    {
        _idle.Stop();
        _hidden = true;
        _keyboardMode = false;
        Picker.SetOpen(false);
        Picker.IsHitTestVisible = false;
        UpdateCue();
        if (_chrome.IsKeyboardFocusWithin) Keyboard.Focus(this);
        Lyrics.ClearHover();
        // The X remains a live corner target, but an invisible timeline must not seek.
        Player.IsHitTestVisible = false;
        PhraseButton.IsHitTestVisible = false;
        Player.HidePreview();
        Fade(_chrome, 0);
        Cursor = Cursors.None;
        ForceCursor = true;
        Mouse.UpdateCursor();
        PointerTarget = new Point(0.5, 0.5);
    }

    internal static FrameworkElement CreateVisualizer(string name) => name switch
    {
        "Eclipse" => new EclipseScene(),
        "Vinyl" => new VinylScene(),
        "Midnight" => new MidnightScene(),
        "Opal" => new OpalScene(),
        "Tide" => new ImmersiveBackdrop(),
        _ => new AfterglowScene()
    };

    internal void SelectVisualizer(string name)
    {
        var next = CreateVisualizer(name);
        var prior = _background.Children.Count > 0 && !ReducedMotion ? Visualizer : null;
        _background.Children.Clear();
        if (prior != null)
        {
            prior.BeginAnimation(OpacityProperty, null);
            _background.Children.Add(prior);
            var fade = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(420)) { FillBehavior = FillBehavior.Stop };
            fade.Completed += (_, _) => _background.Children.Remove(prior);
            next.BeginAnimation(OpacityProperty, fade);
        }
        _background.Children.Add(next);
        if (next is OpalScene glass) glass.Advance(0, 0, 0, default, new Point(0.5, 0.5));
        Player.DescribeVisualizer(name);
        FitGallery();
    }

    private void Fade(UIElement control, double target)
    {
        double current = control.Opacity;
        control.Opacity = target;
        control.BeginAnimation(OpacityProperty, ReducedMotion ? null :
            new DoubleAnimation(current, target, TimeSpan.FromMilliseconds(target == 0 ? 300 : 130))
                { FillBehavior = FillBehavior.Stop });
    }

    private void ConfigureExitButton()
    {
        var rim = new SolidColorBrush(Color.FromArgb(64, 255, 255, 255));
        var disc = new Border
        {
            Width = 46, Height = 46, CornerRadius = new CornerRadius(23),
            BorderThickness = new Thickness(1), BorderBrush = rim,
            Background = new SolidColorBrush(Color.FromArgb(105, 9, 12, 22)),
            HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Bottom,
            Child = new Path
            {
                Data = Geometry.Parse("M 1,1 L 15,15 M 15,1 L 1,15"),
                Stroke = Brushes.White, StrokeThickness = 1.8,
                StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round,
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
            }
        };
        // Extend the hit area all the way to the screen corner.
        ExitButton.Style = (Style)FindResource("PlayButtonStyle");
        ExitButton.HorizontalAlignment = HorizontalAlignment.Right;
        ExitButton.VerticalAlignment = VerticalAlignment.Top;
        ExitButton.Background = Brushes.Transparent;
        ExitButton.BorderThickness = new Thickness(0);
        ExitButton.FocusVisualStyle = null;
        ExitButton.Content = new Grid { Width = 68, Height = 68, Background = Brushes.Transparent, Children = { disc } };
        AutomationProperties.SetName(ExitButton, "Exit immersive lyrics");
        AutomationProperties.SetAcceleratorKey(ExitButton, "Esc");
        void UpdateRim(object sender, RoutedEventArgs e)
        {
            disc.BorderBrush = ExitButton.IsMouseOver || ExitButton.IsKeyboardFocused ? Brushes.White : rim;
            if (!ExitButton.IsKeyboardFocused && !ExitButton.IsMouseOver) return;
            RevealControls();
        }
        ExitButton.MouseEnter += UpdateRim;
        ExitButton.MouseLeave += UpdateRim;
        ExitButton.GotKeyboardFocus += UpdateRim;
        ExitButton.LostKeyboardFocus += UpdateRim;
        ExitButton.Click += (_, _) => Close();
    }

    private void RevealControls()
    {
        if (!IsVisible) return;
        if (_hidden)
        {
            _hidden = false;
            ForceCursor = false;
            ClearValue(CursorProperty);
            Mouse.UpdateCursor();
            Player.RefreshVolume();
            Player.IsHitTestVisible = true;
            PhraseButton.IsHitTestVisible = true;
            Picker.IsHitTestVisible = true;
            Fade(_chrome, 1);
        }
        _idle.Stop();
        _idle.Start();
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        FillMonitor();
        if (PresentationSource.FromVisual(this) is HwndSource source)
            source.AddHook(HandleDisplayChange);
    }

    private IntPtr HandleDisplayChange(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        const int displayChange = 0x007e, dpiChanged = 0x02e0;
        if (message is displayChange or dpiChanged)
            Dispatcher.InvokeAsync(() => { if (IsVisible) FillMonitor(); }, DispatcherPriority.Loaded);
        return IntPtr.Zero;
    }

    private void FillMonitor()
    {
        if (!ShowActivated) return; // Keep offscreen verification at its requested size and position.
        // PerMonitorV2 gives both APIs physical coordinates, including negative monitor origins.
        var bounds = System.Windows.Forms.Screen.FromHandle(new WindowInteropHelper(Owner).Handle).Bounds;
        const uint noZOrder = 0x0004, noActivate = 0x0010;
        SetWindowPos(new WindowInteropHelper(this).Handle, IntPtr.Zero,
            bounds.Left, bounds.Top, bounds.Width, bounds.Height, noZOrder | noActivate);
    }

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int width, int height, uint flags);
}
