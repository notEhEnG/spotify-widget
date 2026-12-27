using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using Cadence.Core;

namespace Cadence.Windows;

internal sealed class ImmersiveLyrics : Grid
{
    // Five readable lines plus one at either edge for the entrance and exit.
    private readonly TextBlock[] _lines = new TextBlock[7];
    private readonly TextBlock[] _translations = new TextBlock[7];
    private readonly StackPanel[] _pairs = new StackPanel[7];
    private EnglishLines? _english;
    private static readonly Brush SubtitleBrush = new SolidColorBrush(Color.FromRgb(229, 234, 245));
    private static readonly DropShadowEffect Shadow = new()
    {
        BlurRadius = 5, ShadowDepth = 1.6, Direction = 270, Color = Colors.Black, Opacity = .68
    };
    private readonly Border _scrim = new() { IsHitTestVisible = false };
    private BitmapSource? _lastCover;
    private double _brightness;
    private double _scale = 1;
    internal double ScrimOpacity => _scrim.Opacity;
    internal double TextScale => _scale;
    private readonly Canvas _stage = new() { IsHitTestVisible = false };
    private readonly TextBlock _plain = Words(FontWeights.SemiBold);
    private readonly TextBlock _title = Words(FontWeights.Bold);
    private readonly TextBlock _detail = Words(FontWeights.Normal);
    private readonly StackPanel _empty = new() { VerticalAlignment = VerticalAlignment.Center };
    private LyricDocument? _document;
    private int _activeIndex = -1;
    private bool _reducedMotion;
    private int? _pressed;
    private bool _canSeek;
    private TextBlock? _hovered;
    private readonly LyricInk _ink = new();

    internal string Layout { get; private set; } = "Flow";
    internal string InkMode => _ink.Mode;
    internal double SweepProgress => _ink.SweepProgress;
    internal event Action<int>? LineRequested;
    internal bool CanSeek
    {
        get => _canSeek;
        set
        {
            if (CanSeek == value) return;
            if (!value) CancelPress();
            _stage.IsHitTestVisible = _canSeek = value;
        }
    }

    internal TextBlock? CurrentLine { get; private set; }
    internal TextBlock? CurrentEnglish => CurrentLine?.Tag is int i && _translations[i % 7].Visibility == Visibility.Visible
        ? _translations[i % 7] : null;
    internal int VisiblePairs => Array.FindAll(_translations, row => row.IsVisible && ((StackPanel)row.Parent).Opacity > .15).Length;

    internal bool PairsFit()
    {
        var visible = new System.Collections.Generic.List<Rect>();
        for (int i = 0; i < _pairs.Length; i++)
        {
            if (!_translations[i].IsVisible || _pairs[i].Opacity <= .15) continue;
            var group = _pairs[i].TransformToAncestor(this).TransformBounds(new Rect(_pairs[i].RenderSize));
            if (group.Top < 0 || group.Bottom > ActualHeight || visible.Exists(other => other.IntersectsWith(group)) ||
                _translations[i].TranslatePoint(new Point(), _pairs[i]).Y < _lines[i].ActualHeight - 1) return false;
            visible.Add(group);
        }
        return true;
    }
    internal ScrollViewer PlainScroll { get; } = new()
    {
        Background = Brushes.Transparent, BorderThickness = new Thickness(0),
        VerticalScrollBarVisibility = ScrollBarVisibility.Hidden,
        HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
        VerticalContentAlignment = VerticalAlignment.Center,
        PanningMode = PanningMode.VerticalOnly,
        Visibility = Visibility.Collapsed
    };

    public ImmersiveLyrics()
    {
        ClipToBounds = true;
        Children.Add(_scrim);
        _empty.Effect = Shadow;
        for (int i = 0; i < _lines.Length; i++)
        {
            var line = Words(FontWeights.Bold);
            _lines[i] = line;
            var translation = _translations[i] = Words(FontWeights.Medium);
            translation.Foreground = SubtitleBrush;
            translation.Opacity = .91;
            translation.Visibility = Visibility.Collapsed;
            _pairs[i] = new StackPanel
            {
                RenderTransformOrigin = new Point(0.5, 0.5),
                RenderTransform = new TransformGroup { Children = { new ScaleTransform(), new TranslateTransform() } },
                Children = { line, translation }
            };
            _stage.Children.Add(_pairs[i]);
        }
        PlainScroll.Content = _plain;
        _detail.Opacity = 0.68;
        _empty.Children.Add(_title);
        _empty.Children.Add(_detail);
        Children.Add(_stage);
        Children.Add(PlainScroll);
        Children.Add(_empty);
        _stage.MouseMove += (_, e) =>
        {
            if (Window.GetWindow(this)?.ForceCursor == true) return;
            int? index = LineAt(e.GetPosition(this));
            var next = index.HasValue ? _lines[index.Value % _lines.Length] : null;
            if (next == _hovered) return;
            ClearHover();
            if (next is null) return;
            _hovered = next;
            _stage.Cursor = Cursors.Hand;
            if (next.Foreground == Brushes.White) next.Foreground = Brushes.LightCyan;
            var pair = (StackPanel)next.Parent;
            pair.BeginAnimation(OpacityProperty, new DoubleAnimation(pair.Opacity, 1,
                TimeSpan.FromMilliseconds(_reducedMotion ? 0 : 130)));
        };
        _stage.MouseLeave += (_, _) => ClearHover();
        _stage.MouseLeftButtonDown += (_, e) =>
        {
            if (LineAt(e.GetPosition(this)) is not int index || !_stage.CaptureMouse()) return;
            _pressed = index;
            e.Handled = true;
        };
        _stage.MouseLeftButtonUp += (_, e) =>
        {
            if (_pressed is not int index) return;
            bool samePhrase = LineAt(e.GetPosition(this)) == index;
            CancelPress();
            e.Handled = true;
            if (samePhrase) LineRequested?.Invoke(index);
        };
        _stage.LostMouseCapture += (_, _) => _pressed = null;
        SizeChanged += (_, _) => ArrangeLyrics(false);
    }

    internal void Readability(string scale, string scene, BitmapSource? cover, double dim)
    {
        if (!ReferenceEquals(cover, _lastCover))
        {
            _lastCover = cover;
            _brightness = 0;
            if (cover is { PixelWidth: > 0, PixelHeight: > 0 })
            {
                // Once per cover, on a small downsample, never in the animation loop.
                var thumbnail = new TransformedBitmap(cover, new ScaleTransform(12d / cover.PixelWidth, 12d / cover.PixelHeight));
                var gray = new FormatConvertedBitmap(thumbnail, PixelFormats.Gray8, null, 0);
                var bytes = new byte[gray.PixelWidth * gray.PixelHeight];
                gray.CopyPixels(bytes, gray.PixelWidth, 0);
                foreach (byte value in bytes) _brightness += value;
                _brightness /= bytes.Length * 255d;
            }
        }
        double opacity = ImmersiveRules.ScrimOpacity(scene, _brightness, dim);
        if (_scrim.Opacity != opacity) _scrim.Opacity = opacity;
        double factor = ImmersiveRules.Scale(scale);
        if (_scale == factor) return;
        _scale = factor;
        ArrangeLyrics(false);
    }

    private static RadialGradientBrush Shade(double radiusY)
    {
        var shade = new RadialGradientBrush
        {
            RadiusX = .78, RadiusY = radiusY,
            GradientStops =
            {
                new(Color.FromRgb(6, 9, 17), 0), new(Color.FromRgb(6, 9, 17), .62),
                new(Color.FromArgb(135, 6, 9, 17), .78), new(Color.FromArgb(0, 6, 9, 17), 1)
            }
        };
        shade.Freeze();
        return shade;
    }

    private static readonly Brush FlowShade = Shade(.39);
    private static readonly Brush FocusShade = Shade(.75);
    private static readonly Brush PlainShade = Shade(1.4);
    private static readonly Brush FeatherEdges = new LinearGradientBrush(new GradientStopCollection
    {
        new(Colors.Transparent, 0), new(Colors.Black, .06),
        new(Colors.Black, .94), new(Colors.Transparent, 1)
    }, new Point(0, 0), new Point(1, 0));

    internal void SetLayout(string layout)
    {
        if (layout is not ("Focus" or "Scene")) layout = "Flow";
        if (Layout == layout) return;
        Layout = layout;
        Visibility = layout == "Scene" ? Visibility.Hidden : Visibility.Visible;
        ArrangeLyrics(false);
    }

    internal int? LineAt(Point point)
    {
        if (!CanSeek || !_stage.IsVisible) return null;
        foreach (var line in _lines)
        {
            if (line.Tag is not int index || !line.IsVisible || ((StackPanel)line.Parent).Opacity < 0.15) continue;
            if (Hits(line) || Hits(_translations[index % _lines.Length])) return index;
        }
        return null;

        bool Hits(TextBlock text)
        {
            if (!text.IsVisible || !text.IsArrangeValid) return false;
            Point local = TranslatePoint(point, text);
            return new Rect(text.RenderSize).Contains(local) && text.GetPositionFromPoint(local, false) != null;
        }
    }

    internal void ClearHover()
    {
        if (_hovered is null) return;
        ((StackPanel)_hovered.Parent).BeginAnimation(OpacityProperty, null);
        if (_hovered.Foreground == Brushes.LightCyan) _hovered.Foreground = Brushes.White;
        _hovered = null;
        _stage.ClearValue(CursorProperty);
    }

    private void CancelPress()
    {
        _pressed = null;
        if (_stage.IsMouseCaptured) _stage.ReleaseMouseCapture();
        ClearHover();
    }

    private static TextBlock Words(FontWeight weight) => new()
    {
        FontFamily = new FontFamily("Segoe UI Variable Display, Segoe UI"),
        Foreground = Brushes.White, FontWeight = weight,
        TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap
    };

    internal void UpdateInk(string mode, Color accent, RhythmFrame audio, double progress, bool playing, bool reducedMotion)
    {
        var target = CurrentLine;
        if (Layout != "Scene" && _document?.IsSynced != true)
            target = PlainScroll.Visibility == Visibility.Visible ? _plain : _title;
        _ink.Update(target, _activeIndex, mode, accent, audio, progress, playing, reducedMotion);
    }

    internal void SetEnglish(EnglishLines? english)
    {
        if (english != null && !Array.Exists(english.Captions, s => !string.IsNullOrEmpty(s))) english = null;
        if (english == null && _english == null) return;
        _english = english;
        // Changes to offscreen lines must not interrupt the current lyric glide.
        if (_document?.IsSynced == true && CurrentLine != null)
        {
            bool changed = false;
            for (int i = 0; i < _lines.Length; i++)
            {
                if (_lines[i].Tag is not int index) continue;
                if (_translations[i].Text != (english?.Captions[index] ?? "")) { changed = true; break; }
            }
            if (!changed) return;
        }
        if (PlainScroll.Visibility == Visibility.Visible) SetPlainContent();
        ArrangeLyrics(false);
    }

    private void SetPlainContent()
    {
        _plain.Text = _document?.PlainText ?? "";
        if (_english == null || !Array.Exists(_english.Captions, s => !string.IsNullOrEmpty(s))) return;
        _plain.Inlines.Clear();
        for (int i = 0; i < _english.Originals.Length; i++)
        {
            if (i > 0) _plain.Inlines.Add(new LineBreak());
            _plain.Inlines.Add(new Run(_english.Originals[i]));
            if (_english.Captions[i] is not string subtitle) continue;
            _plain.Inlines.Add(new LineBreak());
            _plain.Inlines.Add(new Run(subtitle) { FontWeight = FontWeights.Normal, Foreground = SubtitleBrush,
                FontSize = Math.Max(13, _plain.FontSize * .61) });
        }
    }

    public void Update(LyricDocument? document, int activeIndex, bool reducedMotion, string emptyTitle, string emptyDetail)
    {
        bool changed = !ReferenceEquals(document, _document);
        if (!changed && activeIndex == _activeIndex && reducedMotion == _reducedMotion &&
            _title.Text == emptyTitle && _detail.Text == emptyDetail) return;

        bool glide = !changed && !reducedMotion && activeIndex == _activeIndex + 1;
        _document = document;
        _activeIndex = activeIndex;
        _reducedMotion = reducedMotion;
        _title.Text = emptyTitle;
        _detail.Text = emptyDetail;
        bool synced = document?.IsSynced == true;
        bool plain = !synced && !string.IsNullOrWhiteSpace(document?.PlainText);
        _stage.Visibility = synced ? Visibility.Visible : Visibility.Collapsed;
        PlainScroll.Visibility = plain ? Visibility.Visible : Visibility.Collapsed;
        _empty.Visibility = !synced && !plain ? Visibility.Visible : Visibility.Collapsed;
        if (changed)
        {
            _english = null;
            _plain.Text = plain ? document!.PlainText! : "";
            if (plain) PlainScroll.ScrollToTop();
        }
        ArrangeLyrics(glide);
    }

    private void ArrangeLyrics(bool glide)
    {
        CancelPress();
        CurrentLine = null;
        double width = ActualWidth, height = ActualHeight;
        if (Layout == "Scene" || width < 1 || height < 1) return;
        // Keep the turntable and side panels free of a hard vertical seam.
        _scrim.OpacityMask = Margin.Left > 0 || Margin.Right > 0 ? FeatherEdges : null;
        double size = Math.Clamp(Math.Min(width * 0.059, height * 0.078), 20, 156) * _scale;
        if (_document?.IsSynced != true)
        {
            _scrim.Background = PlainScroll.IsVisible ? PlainShade : FocusShade;
            _empty.Width = width * 0.8;
            _title.FontSize = size * 0.82;
            _detail.FontSize = Math.Max(15, size * 0.36);
            _detail.Margin = new Thickness(0, size * 0.26, 0, 0);
            double plainSize = Math.Max(18, size * 0.59);
            if (_plain.FontSize != plainSize)
            {
                _plain.FontSize = plainSize;
                if (_english != null && PlainScroll.Visibility == Visibility.Visible) SetPlainContent();
            }
            _plain.LineHeight = _english == null ? _plain.FontSize * 1.62 : double.NaN;
            _plain.Margin = new Thickness(width * 0.11, height * 0.13, width * 0.11, height * 0.13);
            return;
        }

        bool focus = Layout == "Focus";
        if (focus) size *= 1.18;
        var lyrics = _document.Lines;
        int center = Math.Clamp(_activeIndex, 0, lyrics.Count - 1);
        bool paired = false;
        for (int i = Math.Max(0, center - 2); i <= Math.Min(center + 2, lyrics.Count - 1); ++i)
            if (_english?.Captions[i] != null) paired = true;
        _scrim.Background = focus ? FocusShade : FlowShade;
        bool narrow = paired && size < 35;
        double gap = height * (paired ? (narrow ? .031 : .024) : .055);
        double middle = Place(center, 0, 0);
        for (int direction = -1; direction <= 1; direction += 2)
        {
            double edge = middle / 2;
            for (int distance = 1; distance <= 3; distance++)
            {
                edge += gap;
                edge += Place(center + direction * distance, distance, direction * edge);
            }
        }

        double Place(int index, int distance, double edge)
        {
            // Keep each phrase attached to its own transforms across line changes.
            int slot = (index + _lines.Length) % _lines.Length;
            var line = _lines[slot];
            var subtitle = _translations[slot];
            var pair = _pairs[slot];
            if (index < 0 || index >= lyrics.Count || (focus && distance > 1))
            {
                pair.Visibility = Visibility.Collapsed;
                line.Tag = null;
                return 0;
            }
            if (distance == 0) CurrentLine = line;
            pair.Effect = distance == 0 ? Shadow : null;
            line.Tag = distance <= (focus ? 0 : 2) ? index : null;
            pair.Visibility = Visibility.Visible;
            line.Text = string.IsNullOrWhiteSpace(lyrics[index].Text) ? "♪" : lyrics[index].Text;
            subtitle.Text = _english?.Captions[index] ?? "";
            subtitle.Visibility = subtitle.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
            pair.Width = line.Width = width * 0.84;
            double scale = distance switch { 0 => 1, 1 => narrow ? .75 : .64, _ => narrow ? .64 : .49 };
            if (focus && distance > 0) scale = 0.97;
            void MeasurePair(double font)
            {
                line.FontSize = font;
                subtitle.FontSize = Math.Min(.74 * font, Math.Max(11.5 / scale, font * (width < 600 ? .56 : .46)));
                subtitle.Margin = new Thickness(0, font * .025, 0, 0);
                pair.Measure(new Size(pair.Width, double.PositiveInfinity));
            }
            MeasurePair(size);
            // Reflow long phrases before scaling so they still use the available width.
            double limit = height * (focus ? 0.45 : 0.22);
            if (pair.DesiredSize.Height > limit)
                MeasurePair(Math.Max(16, size * Math.Sqrt(limit / pair.DesiredSize.Height)));
            double natural = pair.DesiredSize.Height;
            scale *= Math.Min(1, limit / Math.Max(1, natural));
            double opacity = distance switch { 0 => 1, 1 => .76, 2 => .59, _ => 0 };
            if (paired && distance is 1 or 2) opacity = distance == 1 ? .80 : .65;
            double offset = edge + Math.Sign(edge) * natural * scale / 2;
            if (focus && distance > 0)
            {
                opacity = 0;
                offset = Math.Sign(edge) * size * 0.32;
            }
            Canvas.SetLeft(pair, (width - pair.Width) / 2);
            Canvas.SetTop(pair, (height - natural) / 2);
            var transforms = ((TransformGroup)pair.RenderTransform).Children;
            bool animate = glide && index < center + (focus ? 1 : 3);
            Transition(transforms[0], ScaleTransform.ScaleXProperty, scale, animate);
            Transition(transforms[0], ScaleTransform.ScaleYProperty, scale, animate);
            Transition(transforms[1], TranslateTransform.YProperty, offset, animate);
            Transition(pair, OpacityProperty, opacity, animate, focus && distance > 0 ? 160 : 420);
            return natural * scale;
        }
    }

    private static void Transition(DependencyObject target, DependencyProperty property, double value, bool animate, int milliseconds = 420)
    {
        double current = (double)target.GetValue(property);
        target.SetValue(property, value);
        ((IAnimatable)target).BeginAnimation(property, animate && current != value
            ? new DoubleAnimation(current, value, TimeSpan.FromMilliseconds(milliseconds))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
                FillBehavior = FillBehavior.Stop
            } : null);
    }
}
