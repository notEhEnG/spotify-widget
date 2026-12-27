using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using Cadence.Core;

namespace Cadence.Windows;

internal sealed class LyricInk
{
    // Each phrase rotates the spectrum around a pearl-white reflection.
    private static readonly Color[] Spectrum =
    [
        Color.FromRgb(99, 255, 211), Color.FromRgb(101, 228, 255),
        Color.FromRgb(196, 167, 255), Color.FromRgb(255, 141, 213),
        Color.FromRgb(255, 173, 138), Color.FromRgb(255, 232, 125)
    ];
    private readonly DropShadowEffect _bloom = new() { ShadowDepth = 0, Opacity = 0.21, BlurRadius = 19, RenderingBias = RenderingBias.Quality };
    private readonly LinearGradientBrush _spectrum = Gradient(5);
    private readonly List<(LinearGradientBrush Brush, double Start, double Length)> _rows = new();
    private TextBlock? _target;
    private string? _text;
    private int _index;
    private double _width, _font, _length;
    private Color _accent;
    private RhythmFrame _sound;
    private bool _pending, _reduced;
    internal string Mode { get; private set; } = "Prism";
    internal double SweepProgress { get; private set; }

    internal void Update(TextBlock? target, int index, string mode, Color accent, RhythmFrame audio,
        double progress, bool playing, bool reducedMotion)
    {
        bool changed = _target != target || Mode != mode || _index != index || _accent != accent ||
            _reduced != reducedMotion || (target != null && (_text != target.Text ||
            !_width.Equals(target.Width) || _font != target.FontSize));
        if (_target != target && _target != null)
        {
            _target.Effect = null;
            if (!reducedMotion && playing && index == _index + 1 && _target.Foreground is LinearGradientBrush old)
            {
                // Leave the retiring phrase its own reflection as it glides away.
                var echo = old.CloneCurrentValue();
                foreach (var stop in echo.GradientStops)
                    stop.BeginAnimation(GradientStop.ColorProperty, new ColorAnimation(Colors.White, TimeSpan.FromMilliseconds(380)));
                _target.Foreground = echo;
            }
            else _target.Foreground = Brushes.White;
        }
        _target = target;
        _index = index;
        Mode = mode;
        _accent = accent;
        _reduced = reducedMotion;
        if (target == null) return;
        bool arranged = target.IsArrangeValid;
        if (changed)
        {
            _width = target.Width;
            _font = target.FontSize;
            _text = target.Text;
            _sound = default;
            _pending = false;
            _rows.Clear();
            target.Effect = null;
            if (mode == "White" || (index < 0 && mode == "Sweep")) target.Foreground = Brushes.White;
            else
            {
                target.Foreground = _spectrum;
                _spectrum.MappingMode = BrushMappingMode.RelativeToBoundingBox;
                _spectrum.StartPoint = new Point(0, 0.45);
                _spectrum.EndPoint = new Point(1, 0.55);
                if (index >= 0)
                {
                    _bloom.Color = mode == "Prism" ? Spectrum[index % Spectrum.Length] : accent;
                    _bloom.BlurRadius = Math.Clamp(_font * 0.26, 8, 32);
                    target.Effect = reducedMotion ? null : _bloom;
                    _pending = true;
                }
            }
        }
        if (mode == "White" || (index < 0 && mode == "Sweep")) return;
        if (_pending && arranged)
        {
            _pending = false;
            FitToText(target);
        }
        if (playing && !reducedMotion && index >= 0)
        {
            // Dampen transient spikes before they reach the text, independent of the scene.
            _sound = new(_sound.Bass * 0.8 + audio.Bass * 0.2, _sound.Treble * 0.8 + audio.Treble * 0.2,
                _sound.Energy * 0.8 + audio.Energy * 0.2, _sound.Hit * 0.72 + audio.Hit * 0.28);
        }
        progress = double.IsFinite(progress) ? Math.Clamp(progress, 0, 1) : 0;
        if (mode == "Sweep")
        {
            if (_rows.Count == 0) _rows.Add((_spectrum, 0, _length = Math.Max(1, _width)));
            PaintSweep(reducedMotion ? 1 : progress);
        }
        else PaintSpectrum(reducedMotion || index < 0 ? 0.5 : progress);
    }

    private void PaintSpectrum(double progress)
    {
        Color a, b, c, d;
        if (Mode == "Album")
        {
            var complement = Color.FromRgb((byte)(255 - _accent.R), (byte)(255 - _accent.G), (byte)(255 - _accent.B));
            a = ArtworkPalette.Blend(_accent, Colors.White, 0.34 + _sound.Bass * 0.18);
            b = ArtworkPalette.Blend(_accent, Colors.White, 0.64);
            c = ArtworkPalette.Blend(complement, Colors.White, 0.57 + _sound.Treble * 0.14);
            d = ArtworkPalette.Blend(_accent, Colors.White, 0.42);
        }
        else
        {
            int i = Math.Max(0, _index) % Spectrum.Length;
            a = ArtworkPalette.Blend(Spectrum[i], Spectrum[(i + 5) % 6], _sound.Bass * 0.8);
            b = ArtworkPalette.Blend(Spectrum[(i + 1) % 6], Colors.White, 0.1 + _sound.Hit * 0.5);
            c = ArtworkPalette.Blend(Spectrum[(i + 2) % 6], Colors.White, 0.08 + _sound.Energy * 0.28);
            d = ArtworkPalette.Blend(Spectrum[(i + 3) % 6], Spectrum[(i + 4) % 6], _sound.Treble * 0.85);
        }
        double center = 0.28 + 0.44 * progress + 0.045 * (_sound.Bass - _sound.Treble);
        double spread = 0.13 + 0.075 * _sound.Energy;
        Set(_spectrum, 0, a, 0);
        Set(_spectrum, 1, b, center - spread);
        Set(_spectrum, 2, Colors.White, center);
        Set(_spectrum, 3, c, center + spread);
        Set(_spectrum, 4, d, 1);
    }

    private void FitToText(TextBlock target)
    {
        // TextBlock spans 84% of the screen. Its actual glyph runs can be much
        // shorter. Read WPF's shaped rows only when the phrase or layout changes.
        var start = target.ContentStart;
        var group = new DrawingGroup();
        _rows.Clear();
        _length = 0;
        double left = target.ActualWidth, right = 0;
        while (start != null)
        {
            var next = start.GetLineStartPosition(1);
            var first = start.GetCharacterRect(LogicalDirection.Forward);
            var last = (next ?? target.ContentEnd).GetCharacterRect(LogicalDirection.Backward);
            double width = Math.Abs(last.X - first.X);
            if (width > 0 && double.IsFinite(width))
            {
                left = Math.Min(left, Math.Min(first.X, last.X));
                right = Math.Max(right, Math.Max(first.X, last.X));
                if (Mode == "Sweep")
                {
                    var row = Gradient(5);
                    row.MappingMode = BrushMappingMode.Absolute;
                    row.StartPoint = new Point(first.X, 0);
                    row.EndPoint = new Point(last.X, 0);
                    _rows.Add((row, _length, width));
                    _length += width;
                    group.Children.Add(new GeometryDrawing(row, null,
                        new RectangleGeometry(new Rect(0, first.Top, target.ActualWidth, first.Height))));
                }
            }
            start = next;
        }
        if (_rows.Count == 1) target.Foreground = _rows[0].Brush;
        else if (_rows.Count > 1)
        {
            var bounds = new Rect(target.RenderSize);
            target.Foreground = new DrawingBrush(group)
            {
                ViewboxUnits = BrushMappingMode.Absolute, ViewportUnits = BrushMappingMode.Absolute,
                Viewbox = bounds, Viewport = bounds, Stretch = Stretch.None
            };
        }
        else if (right > left)
        {
            _spectrum.MappingMode = BrushMappingMode.Absolute;
            _spectrum.StartPoint = new Point(left, 0);
            _spectrum.EndPoint = new Point(right, 0);
        }
    }

    private void PaintSweep(double progress)
    {
        SweepProgress = progress;
        var lit = ArtworkPalette.Blend(Color.FromRgb(91, 255, 218), Colors.White, 0.14 + _sound.Hit * 0.4);
        var waiting = Color.FromRgb(164, 174, 210);
        foreach (var (brush, start, length) in _rows)
        {
            double x = (progress * _length - start) / length;
            double feather = Math.Min(0.14, _font * 0.78 / length);
            Set(brush, 0, x <= 0 ? waiting : lit, 0);
            Set(brush, 1, x <= 0 ? waiting : lit, Math.Max(0, x - feather));
            Set(brush, 2, x <= 0 ? waiting : x >= 1 ? lit : Colors.White, x);
            Set(brush, 3, x >= 1 ? lit : waiting, x + feather * 0.32);
            Set(brush, 4, x >= 1 ? lit : waiting, 1);
        }
    }

    private static LinearGradientBrush Gradient(int count)
    {
        var brush = new LinearGradientBrush();
        for (int i = 0; i < count; i++) brush.GradientStops.Add(new GradientStop());
        return brush;
    }

    private static void Set(LinearGradientBrush brush, int index, Color color, double offset)
    {
        var stop = brush.GradientStops[index];
        // Keep each stop bright enough against the darkest allowed album ink.
        // A weighted floor also covers every interpolated color between stops.
        double light = (.2126 * color.R + .7152 * color.G + .0722 * color.B) / 255;
        if (light < .69) color = ArtworkPalette.Blend(color, Colors.White, (.69 - light) / (1 - light));
        if (stop.Color != color) stop.Color = color;
        offset = Math.Clamp(offset, 0, 1);
        if (Math.Abs(stop.Offset - offset) > 0.0005) stop.Offset = offset;
    }
}
