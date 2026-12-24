using System;
using System.Windows;
using System.Windows.Media;
using Cadence.Core;

namespace Cadence.Windows;

// The two currents travel in opposite corners. Their geometry follows playback
// time, so a seek lands at the same point in the phrase as continuous playback.
internal sealed class LyricTide : FrameworkElement
{
    private sealed class Current
    {
        internal readonly Pen[] Silk = new Pen[14];
        internal readonly Brush Haze;
        internal readonly Brush Spark;
        internal readonly Brush[] Dust = new Brush[8];

        internal Current(Color hue)
        {
            Haze = Glow(hue, 145);
            Spark = Glow(ArtworkPalette.Blend(hue, Colors.White, 0.32), 245);
            var pearl = ArtworkPalette.Blend(hue, Colors.White, 0.72);
            for (int i = 0; i < Silk.Length; ++i)
            {
                var gradient = new LinearGradientBrush
                {
                    StartPoint = new Point(0, 1), EndPoint = new Point(1, 0)
                };
                byte alpha = i switch { 0 => 220, 1 => 105, 2 => 56, 3 => 28, _ => 75 };
                gradient.GradientStops.Add(new(Colors.Transparent, 0));
                gradient.GradientStops.Add(new(hue with { A = alpha }, 0.26));
                gradient.GradientStops.Add(new(pearl with { A = alpha }, 0.52));
                gradient.GradientStops.Add(new(hue with { A = alpha }, 0.75));
                gradient.GradientStops.Add(new(Colors.Transparent, 1));
                Silk[i] = new Pen(gradient, i switch { 0 => 1.6, 1 => 3, 2 => 7, 3 => 17, _ => 0.85 });
                Silk[i].Freeze();
            }
            for (int i = 0; i < Dust.Length; i++)
            {
                Dust[i] = new SolidColorBrush(pearl with { A = (byte)(26 + 32 * i) });
                Dust[i].Freeze();
            }
        }

        private static Brush Glow(Color color, byte alpha)
        {
            var glow = new RadialGradientBrush();
            glow.GradientStops.Add(new(color with { A = alpha }, 0));
            glow.GradientStops.Add(new(color with { A = (byte)(alpha * 0.36) }, 0.27));
            glow.GradientStops.Add(new(color with { A = 0 }, 1));
            glow.Freeze();
            return glow;
        }
    }

    private Current? _left, _right;
    private double _time, _phrase, _arrival;
    private RhythmFrame _audio;
    private Point _pointer = new(0.5, 0.5);
    internal Point PointerTarget { get; set; } = new(0.5, 0.5);

    internal void Palette(Color first, Color second)
    {
        _left = new Current(first);
        _right = new Current(second);
        InvalidateVisual();
    }

    internal void Advance(double time, double phrase, double arrival, RhythmFrame audio)
    {
        _time = time;
        _phrase = phrase;
        _arrival = arrival;
        _audio = audio;
        _pointer += (PointerTarget - _pointer) * 0.09;
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        if (_left is null || _right is null || ActualWidth < 1 || ActualHeight < 1) return;
        DrawCurrent(dc, _left, false);
        DrawCurrent(dc, _right, true);
    }

    private void DrawCurrent(DrawingContext dc, Current ink, bool reverse)
    {
        double w = ActualWidth, h = ActualHeight, unit = Math.Min(w, h);
        double t = _time * 0.84 + (reverse ? 2.9 : 0);
        double beat = _audio.Hit, air = _audio.Treble;
        double swell = _arrival * 0.48 + beat * 0.36 + _audio.Bass * 0.34;
        double reach = 0.065 + _audio.Energy * 0.065 + swell * 0.052;
        double bend = Math.Sin(t * 0.72) * 0.044;
        double focus = 0.27 + 0.48 * (reverse ? 1 - _phrase : _phrase);
        // Pushing the cursor towards an edge pulls its strands inwards.
        double mx = reverse ? 1 - _pointer.X : _pointer.X;
        double my = reverse ? 1 - _pointer.Y : _pointer.Y;
        double pull = Math.Max(0, 0.5 - mx) * 0.18;
        Point At(double u, double strand = 0)
        {
            double a = 1 - u;
            double envelope = Math.Sin(u * Math.PI);
            double weave = Math.Sin(u * 11 + t + strand * 1.5);
            double offset = envelope * (weave * reach * 0.37 + strand * (0.044 + 0.032 * Math.Cos(t - u * 8)));
            double y = -0.045 + 1.16 * u * u + offset + bend * envelope + 0.095 * a;
            double dy = y - my;
            double x = -0.025 + 0.92 * a * a + offset * 0.7 - bend * envelope + 0.092 * u
                + pull * Math.Exp(-dy * dy * 24) - swell * 0.042 * envelope;
            return reverse ? new Point((1 - x) * w, (1 - y) * h) : new Point(x * w, y * h);
        }

        var head = At(focus);
        double halo = unit * (0.21 + swell * 0.17 + _audio.Energy * 0.09);
        dc.DrawEllipse(ink.Haze, null, head, halo, halo);
        var heart = At(0.53, -0.6);
        dc.DrawEllipse(ink.Haze, null, heart, halo * 0.78, halo * 0.78);

        StreamGeometry? spine = null;
        for (int i = 0; i < ink.Silk.Length; ++i)
        {
            if (i is >= 1 and <= 3)
            {
                dc.DrawGeometry(null, ink.Silk[i], spine);
                continue;
            }
            double strand = i == 0 ? 0 : (i - 8.5) / 4.3;
            var path = new StreamGeometry();
            using (var ctx = path.Open())
            {
                ctx.BeginFigure(At(0, strand), false, false);
                for (int j = 1; j <= 70; j++) ctx.LineTo(At(j / 70d, strand), true, true);
            }
            path.Freeze();
            if (i == 0) spine = path;
            dc.DrawGeometry(null, ink.Silk[i], path);
        }

        // Stagger the particles along the curve. High bands lift the dust off
        // the filaments, while the bright crest crosses once per lyric.
        double light = unit * (0.045 + 0.045 * beat + 0.03 * _arrival);
        dc.DrawEllipse(ink.Spark, null, head, light, light);
        dc.DrawEllipse(Brushes.White, null, head, 3 + beat * 2, 3 + beat * 2);
        for (int i = 0; i < 175; ++i)
        {
            double u = (i * 0.618034 + _time * (0.028 + (i % 5) * 0.006)) % 1;
            double seed = i * 14.873;
            double flicker = 0.5 + 0.5 * Math.Sin(t * 2 + seed);
            double trail = Math.Max(0, 1 - Math.Abs(u - focus) * 6);
            double size = (0.45 + flicker * 0.92 + trail * 1.25 + air * 1.4) * Math.Clamp(unit / 930, 0.65, 1.8);
            var p = At(u, Math.Sin(seed) * (0.9 + 1.4 * air) + 0.3 * Math.Cos(t + seed));
            double spread = unit * (0.008 + 0.048 * flicker + 0.038 * swell);
            p.Offset(Math.Sin(seed * 2.7 + t * 0.38) * spread, Math.Cos(seed * 1.7 + t * 0.6) * spread);
            int level = Math.Clamp((int)(flicker * 5 + trail * 3 + air * 4), 0, 7);
            if (i % 9 == 0 && level >= 4) dc.DrawEllipse(ink.Spark, null, p, size * 5, size * 5);
            dc.DrawEllipse(ink.Dust[level], null, p, size, size);
        }
    }
}
