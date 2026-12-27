using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using Cadence.Core;

namespace Cadence.Windows;

internal sealed class ImmersivePicker : StackPanel
{
    internal static readonly string[] Scenes = ["Afterglow", "Midnight", "Opal", "Tide", "Eclipse", "Vinyl"];
    internal static readonly string[] Layouts = ["Flow", "Focus", "Scene"];
    internal static readonly string[] Inks = ["Prism", "Album", "Sweep", "White"];
    private static readonly Brush Surface = new LinearGradientBrush(Color.FromArgb(251, 32, 36, 50), Color.FromArgb(251, 12, 14, 22), 72);
    private static readonly Brush Muted = new SolidColorBrush(Color.FromRgb(179, 186, 203));
    private static readonly Brush Accent = new SolidColorBrush(Color.FromRgb(163, 241, 204));
    private readonly TextBlock _name = new() { FontSize = 14, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White };
    private readonly Path _arrow = new() { Stroke = Muted, StrokeThickness = 1.5, Data = Geometry.Parse("M1,1 L6,6 11,1"),
        VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0), RenderTransformOrigin = new Point(.5, .5) };
    private readonly Border _panel = new() { CornerRadius = new CornerRadius(18), Background = Surface,
        BorderBrush = new SolidColorBrush(Color.FromArgb(48, 255, 255, 255)), BorderThickness = new Thickness(1),
        Padding = new Thickness(13), Margin = new Thickness(0, 8, 0, 0), Visibility = Visibility.Collapsed };
    private readonly ScrollViewer _scroll = new() { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false };
    private readonly Dictionary<string, Image> _thumbnails = [];
    internal Task PreviewsReady { get; private set; } = Task.CompletedTask;
    private readonly Dictionary<string, Border> _frames = [];
    private readonly Dictionary<string, TextBlock> _captions = [];
    private readonly Dictionary<string, Border> _inks = [];
    private readonly Dictionary<string, Border> _checks = [];
    private readonly Dictionary<string, Path> _layoutIcons = [];
    private bool _wide;
    private readonly TextBlock _tip = new() { FontSize = 12, Foreground = Muted, VerticalAlignment = VerticalAlignment.Center,
        TextWrapping = TextWrapping.Wrap };
    private readonly UniformGrid _sceneGrid = new() { Columns = 3 };
    private readonly StackPanel _footer = new();
    private readonly Ellipse _inkDot = new() { Width = 11, Height = 11, Margin = new Thickness(10, 0, 0, 0) };
    internal Dictionary<string, Button> Choices { get; } = [];
    internal Button Toggle { get; }
    internal Button EnglishButton { get; }
    internal Button Smaller { get; }
    internal Button Larger { get; }
    internal Slider Dimmer { get; } = new()
    {
        Minimum = 0, Maximum = 65, SmallChange = 1, LargeChange = 5, TickFrequency = 1,
        IsSnapToTickEnabled = true, IsMoveToPointEnabled = true, Height = 30, FocusVisualStyle = null
    };
    private readonly TextBlock _size = new() { Foreground = Accent, FontSize = 12, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _brightness = new() { Foreground = Accent, FontSize = 12, VerticalAlignment = VerticalAlignment.Center };
    private readonly Path _toggleIcon;
    private bool _updating;
    internal event Action<double>? DimChanged;
    private readonly TextBlock _englishState = new() { FontSize = 12, FontWeight = FontWeights.SemiBold,
        VerticalAlignment = VerticalAlignment.Center };
    internal bool IsOpen => _panel.Visibility == Visibility.Visible;
    internal event Action<string>? Chosen;
    internal event Action? OpenChanged;
    private string _selected = Scenes[0];
    private string _layout = Layouts[0];
    private bool _compact;

    internal ImmersivePicker()
    {
        HorizontalAlignment = HorizontalAlignment.Left;
        VerticalAlignment = VerticalAlignment.Top;
        Margin = new Thickness(22, 22, 22, 0);
        var icon = _toggleIcon = new Path { Data = Geometry.Parse("M1,5 H7 M11,5 H19 M1,14 H12 M16,14 H19 M7,2 V8 M13,11 V17"),
            StrokeThickness = 1.8, Stroke = Brushes.White, Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center,
            StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round };
        Toggle = MakeButton("Choose scene and lyric layout", new StackPanel { Orientation = Orientation.Horizontal,
            Children = { icon, _name, _inkDot, _arrow } });
        Toggle.HorizontalAlignment = HorizontalAlignment.Left;
        Toggle.Padding = new Thickness(15, 11, 15, 11);
        Toggle.Background = new SolidColorBrush(Color.FromArgb(180, 12, 15, 24));
        Toggle.ToolTip = "Scenes and lyrics (G)";
        AutomationProperties.SetAcceleratorKey(Toggle, "G");
        Toggle.Click += (_, _) => SetOpen(!IsOpen);
        Children.Add(Toggle);
        foreach (string name in Scenes)
        {
            var image = new Image { Height = 74, Stretch = Stretch.UniformToFill };
            _thumbnails.Add(name, image);
            var caption = new TextBlock { Text = name, FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White,
                Margin = new Thickness(10, 0, 0, 7), VerticalAlignment = VerticalAlignment.Bottom };
            _captions.Add(name, caption);
            var check = new Border { Width = 17, Height = 17, CornerRadius = new CornerRadius(9),
                Margin = new Thickness(6), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top,
                Background = Accent, Child = new Path { Data = Geometry.Parse("M1,5 L4,8 10,1"), Stroke = Brushes.Black,
                    StrokeThickness = 1.7, StrokeLineJoin = PenLineJoin.Round, HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center } };
            _checks.Add(name, check);
            var card = new Grid { Background = new SolidColorBrush(Color.FromRgb(40, 48, 68)),
                Children = { image, new Border { Background = new LinearGradientBrush(
                Color.FromArgb(0, 5, 6, 13), Color.FromArgb(230, 5, 6, 13), 90), Height = 42,
                VerticalAlignment = VerticalAlignment.Bottom }, caption, check } };
            card.SizeChanged += (_, e) => card.Clip = new RectangleGeometry(new Rect(e.NewSize), 9, 9);
            var frame = new Border { Child = card, CornerRadius = new CornerRadius(12), Padding = new Thickness(2),
                BorderThickness = new Thickness(1.5) };
            _frames[name] = frame;
            var tile = Choice(name, frame);
            tile.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            _sceneGrid.Children.Add(tile);
        }
        var layouts = new UniformGrid { Columns = 3 };
        foreach (string name in Layouts)
        {
            var label = new TextBlock { Text = name, FontSize = 13, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 8, 0, 8) };
            _captions.Add(name, label);
            var glyph = new Path { Data = Geometry.Parse(name switch
                {
                    "Flow" => "M3,2 H13 M1,7 H15 M3,12 H13",
                    "Focus" => "M0,4 V1 H4 M12,1 H16 V4 M3,7 H13 M0,10 V13 H4 M12,13 H16 V10",
                    _ => "M1,1 H15 V13 H1 Z M1,11 L6,5 10,10 12,8 15,11"
                }), StrokeThickness = 1.5, StrokeLineJoin = PenLineJoin.Round, VerticalAlignment = VerticalAlignment.Center,
                StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, Margin = new Thickness(0, 0, 7, 0) };
            _layoutIcons[name] = glyph;
            var button = Choice(name, new StackPanel { Orientation = Orientation.Horizontal, Children = { glyph, label } });
            button.ToolTip = name switch { "Flow" => "Show surrounding lines", "Focus" => "Just the current line",
                _ => "Hide lyrics and enjoy the visualizer" };
            layouts.Children.Add(button);
        }
        var inkPanel = new UniformGrid { Columns = 4 };
        foreach (string name in Inks)
        {
            Brush swatch = name switch
            {
                "Prism" => new LinearGradientBrush(new GradientStopCollection
                {
                    new(Color.FromRgb(91, 247, 225), 0), new(Color.FromRgb(172, 155, 255), .45),
                    new(Color.FromRgb(255, 148, 182), .77), new(Color.FromRgb(255, 223, 142), 1)
                }, 0),
                "Album" => new LinearGradientBrush(Color.FromRgb(90, 174, 254), Colors.Bisque, 0),
                "Sweep" => new LinearGradientBrush(new GradientStopCollection
                {
                    new(Colors.Aquamarine, .4), new(Colors.White, .59), new(Colors.SlateGray, .62)
                }, 0),
                _ => Brushes.White
            };
            var stroke = new Border { Height = 8, Width = 56, CornerRadius = new CornerRadius(4), Background = swatch };
            _inks.Add(name, stroke);
            var label = new TextBlock { Text = name, FontSize = 12, FontWeight = FontWeights.SemiBold,
                Foreground = Muted, Margin = new Thickness(0, 5, 0, 0), HorizontalAlignment = HorizontalAlignment.Center };
            _captions[name] = label;
            var button = Choice(name, new StackPanel { Margin = new Thickness(2, 8, 2, 6), Children = { stroke, label } });
            button.ToolTip = name switch
            {
                "Prism" => "Color shifts with each phrase and the music",
                "Album" => "Colors from the current cover",
                "Sweep" => "Follow the elapsed time of each line",
                _ => "Classic white lyrics"
            };
            inkPanel.Children.Add(button);
        }
        _footer.Children.Add(new Border { Height = 1, Background = new SolidColorBrush(Color.FromArgb(34, 255, 255, 255)),
            Margin = new Thickness(5, 13, 5, 10) });
        var english = new DockPanel { Margin = new Thickness(10, 8, 10, 8) };
        DockPanel.SetDock(_englishState, Dock.Right);
        english.Children.Add(_englishState);
        english.Children.Add(new TextBlock { Text = "English subtitles", FontSize = 13, FontWeight = FontWeights.SemiBold,
            Foreground = Brushes.White, VerticalAlignment = VerticalAlignment.Center });
        EnglishButton = MakeButton("English subtitles", english);
        EnglishButton.Style = (Style)FindResource("ImmersiveChoice");
        EnglishButton.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        EnglishButton.Margin = new Thickness(3, 8, 3, 0);
        EnglishButton.ToolTip = "Show a smaller English translation below each line (T). Translates locally on this PC.";
        AutomationProperties.SetAcceleratorKey(EnglishButton, "T");
        _footer.Children.Add(new DockPanel { Margin = new Thickness(6, 0, 6, 2), Children = {
            new Path { Data = Geometry.Parse("M8,0 Q8,8 16,8 Q8,8 8,16 Q8,8 0,8 Q8,8 8,0 M16,0 V5 M13.5,2.5 H18.5"),
                Stroke = Accent, StrokeThickness = 1.3, Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center }, _tip } });
        Button SizeButton(string caption, string name, string key)
        {
            var button = MakeButton(name, new TextBlock { Text = caption, Foreground = Brushes.White,
                FontSize = 15, FontWeight = FontWeights.SemiBold });
            button.Style = (Style)FindResource("ImmersiveChoice");
            button.Width = 39;
            button.Height = 32;
            button.Margin = new Thickness(4, 0, 0, 0);
            button.Background = new SolidColorBrush(Color.FromRgb(49, 57, 74));
            button.ToolTip = $"{name} ({key})";
            AutomationProperties.SetAcceleratorKey(button, key);
            return button;
        }
        Smaller = SizeButton("A−", "Smaller lyrics", "Ctrl+−");
        Larger = SizeButton("A+", "Larger lyrics", "Ctrl++");
        var scale = new DockPanel { Margin = new Thickness(6, 8, 6, 0) };
        DockPanel.SetDock(Larger, Dock.Right);
        DockPanel.SetDock(Smaller, Dock.Right);
        _size.Margin = new Thickness(0, 0, 6, 0);
        DockPanel.SetDock(_size, Dock.Right);
        scale.Children.Add(Larger);
        scale.Children.Add(Smaller);
        scale.Children.Add(_size);
        scale.Children.Add(new TextBlock { Text = "Text size", FontSize = 13, Foreground = Brushes.White,
            VerticalAlignment = VerticalAlignment.Center, FontWeight = FontWeights.SemiBold });
        var dim = new DockPanel { Margin = new Thickness(6, 6, 6, 0) };
        _brightness.Width = 38;
        _brightness.TextAlignment = TextAlignment.Right;
        DockPanel.SetDock(_brightness, Dock.Right);
        dim.Children.Add(_brightness);
        dim.Children.Add(new TextBlock { Text = "Dim scene", FontSize = 13, Foreground = Brushes.White,
            VerticalAlignment = VerticalAlignment.Center, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 10, 0) });
        AutomationProperties.SetName(Dimmer, "Background dimmer, percent");
        Dimmer.ValueChanged += (_, _) =>
        {
            _brightness.Text = $"{Dimmer.Value:0}%";
            if (!_updating) DimChanged?.Invoke(Dimmer.Value / 100);
        };
        dim.Children.Add(Dimmer);
        _scroll.Content = new StackPanel { Children = { Heading("Scenes", "V"), _sceneGrid, Heading("Lyric layout", "L"),
            new Border { CornerRadius = new CornerRadius(11), Background = new SolidColorBrush(Color.FromRgb(35, 39, 51)),
                Padding = new Thickness(2), Margin = new Thickness(2, 0, 2, 2), Child = layouts },
            Heading("Lyric color", "C"), inkPanel, scale, dim, EnglishButton, _footer } };
        _panel.Child = _scroll;
        Children.Add(_panel);
    }

    internal void SetReadability(string size, double dim)
    {
        _size.Text = ImmersiveRules.SizeLabel(size);
        Smaller.IsEnabled = size != "Small";
        Larger.IsEnabled = size != "ExtraLarge";
        _updating = true;
        Dimmer.Value = Math.Round(dim * 100);
        _brightness.Text = $"{Dimmer.Value:0}%";
        _updating = false;
    }

    internal void EnglishStatus(bool enabled, string status)
    {
        _englishState.Text = status + "   ·   T";
        _englishState.Foreground = enabled ? Accent : Muted;
        EnglishButton.Background = new SolidColorBrush(enabled ? Color.FromRgb(30, 53, 55) : Color.FromRgb(36, 39, 50));
        AutomationProperties.SetItemStatus(EnglishButton, status);
    }

    private static Button MakeButton(string name, UIElement content)
    {
        var button = new Button { Content = content, Padding = new Thickness(0), FocusVisualStyle = null };
        AutomationProperties.SetName(button, name);
        return button;
    }

    private Button Choice(string name, UIElement content)
    {
        var button = MakeButton(name, content);
        button.Style = (Style)FindResource("ImmersiveChoice");
        button.HorizontalContentAlignment = HorizontalAlignment.Center;
        button.Margin = new Thickness(2);
        button.Click += (_, _) => { Chosen?.Invoke(name); if (!_wide) SetOpen(false); };
        Choices.Add(name, button);
        return button;
    }

    private static Grid Heading(string title, string shortcut) => new()
    {
        Margin = new Thickness(5, title == "Scenes" ? 2 : 14, 5, 7),
        Children =
        {
            new TextBlock { Text = title, Foreground = Brushes.White, FontSize = 15, FontWeight = FontWeights.SemiBold },
            new Border { BorderThickness = new Thickness(1), BorderBrush = new SolidColorBrush(Color.FromArgb(65, 200, 211, 229)),
                CornerRadius = new CornerRadius(5), Padding = new Thickness(6, 1, 6, 2), HorizontalAlignment = HorizontalAlignment.Right,
                Child = new TextBlock { Text = shortcut, Foreground = Muted, FontSize = 11, FontWeight = FontWeights.SemiBold } }
        }
    };

    internal void Fit(Size viewport)
    {
        _wide = viewport.Width >= 900;
        _compact = viewport.Width < 485;
        bool tiny = viewport.Width < 450;
        _name.Visibility = _inkDot.Visibility = _arrow.Visibility = tiny ? Visibility.Collapsed : Visibility.Visible;
        _toggleIcon.Margin = new Thickness(0, 0, tiny ? 0 : 10, 0);
        UpdateTitle();
        _panel.Width = Math.Clamp(viewport.Width - 44, 200, 402);
        _sceneGrid.Columns = viewport.Width < 380 ? 2 : 3;
        foreach (var glyph in _layoutIcons.Values) glyph.Visibility = viewport.Width < 390 ? Visibility.Collapsed : Visibility.Visible;
        foreach (var swatch in _inks.Values) swatch.Width = Math.Clamp((_panel.Width - 90) / 4, 24, 56);
        _scroll.MaxHeight = Math.Max(85, viewport.Height - (viewport.Width < 960 ? 250 : 213));
        _footer.Visibility = _scroll.MaxHeight >= 562 ? Visibility.Visible : Visibility.Collapsed;
        foreach (var image in _thumbnails.Values) image.Height = _scroll.MaxHeight < 510 ? 64 : 74;
    }

    internal void ShowMotionHint(bool reduced)
    {
        _tip.Text = reduced ? "Reduce motion is on. Color stays steady within each line."
            : "Tap the background or press B to send up sparks.";
    }

    internal void Select(string scene, string layout, string ink)
    {
        _selected = scene;
        _layout = layout;
        UpdateTitle();
        _inkDot.Fill = _inks[ink].Background;
        _inkDot.ToolTip = $"Lyric color: {ink}";
        foreach (var (name, button) in Choices)
        {
            bool selected = name == scene || name == layout || name == ink;
            AutomationProperties.SetItemStatus(button, selected ? "Selected" : "Not selected");
            if (_frames.TryGetValue(name, out var frame))
            {
                frame.BorderBrush = selected ? Accent : Brushes.Transparent;
                _checks[name].Visibility = selected ? Visibility.Visible : Visibility.Hidden;
                _captions[name].Foreground = selected ? Accent : Brushes.White;
            }
            else if (_inks.ContainsKey(name))
            {
                button.Background = selected ? new SolidColorBrush(Color.FromRgb(49, 57, 74)) : Brushes.Transparent;
                _captions[name].Foreground = selected ? Brushes.White : Muted;
            }
            else
            {
                button.Background = selected ? Accent : Brushes.Transparent;
                _captions[name].Foreground = selected ? Brushes.Black : Muted;
                _layoutIcons[name].Stroke = _captions[name].Foreground;
            }
        }
    }

    private void UpdateTitle() => _name.Text = _compact || _layout == "Flow" ? _selected : $"{_selected}  ·  {_layout}";

    internal void SetOpen(bool open)
    {
        if (open == IsOpen) return;
        if (!open && _panel.IsKeyboardFocusWithin) Toggle.Focus();
        _arrow.RenderTransform = new RotateTransform(open ? 180 : 0);
        _panel.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
        OpenChanged?.Invoke();
        AutomationProperties.SetItemStatus(Toggle, open ? "Expanded" : "Collapsed");
        if (open)
        {
            UpdateLayout();
            Choices[_selected].Focus();
            if (PreviewsReady.IsCompleted) PreviewsReady = LoadPreviewsAsync();
        }
    }

    private async Task LoadPreviewsAsync()
    {
        // Do the expensive texture math one scene at a time off the UI thread.
        // Only frozen bitmaps cross threads. The visual tree stays on the dispatcher.
        static Task Prepare<T>(Lazy<T> source) => source.IsValueCreated
            ? Task.CompletedTask : Task.Run(() => { _ = source.Value; });
        foreach (var (name, image) in _thumbnails)
        {
            if (!IsOpen || !IsVisible) return;
            if (image.Source != null) continue;
            await Dispatcher.Yield(DispatcherPriority.Background);
            await (name switch
            {
                "Afterglow" => Prepare(AfterglowScene.PreviewTexture),
                "Midnight" => Prepare(MidnightScene.PreviewTexture),
                "Eclipse" => Prepare(EclipseScene.PreviewTexture),
                "Opal" => Prepare(OpalScene.PreviewTexture),
                "Vinyl" => Prepare(VinylScene.PreviewTexture),
                _ => Task.CompletedTask
            });
            if (!IsVisible) return;
            image.Source = Preview(name);
        }
    }

    // Draw the actual scene at thumbnail size, with no continuing animation.
    private static BitmapSource Preview(string name)
    {
        var visual = ImmersiveWindow.CreateVisualizer(name);
        var bounds = new Rect(0, 0, 320, 168);
        visual.Measure(bounds.Size);
        visual.Arrange(bounds);
        switch (visual)
        {
            case OpalScene opal: opal.Advance(3, .4, .3, default, new Point(.5, .5)); break;
            case ImmersiveBackdrop tide: tide.Update(null, ArtworkPalette.DefaultAccent, false, true, 0); break;
        }
        visual.UpdateLayout();
        var bitmap = new RenderTargetBitmap(320, 168, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        bitmap.Freeze();
        return bitmap;
    }
}
