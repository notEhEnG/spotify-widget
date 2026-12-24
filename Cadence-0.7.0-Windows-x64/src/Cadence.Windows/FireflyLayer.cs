using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Windows;
using System.Windows.Media;

namespace Cadence.Windows;

// A gesture has its own clock. It can finish while playback is paused or seeking.
internal sealed class FireflyLayer : FrameworkElement
{
    private const double Lifetime = 2.25;
    private const int Limit = 5;
    private readonly List<Pulse> _pulses = new(Limit);
    private readonly Random _random = new(1739);
    private readonly Stopwatch _clock = new();
    private double _now;
    internal int ActiveCount => _pulses.Count;

    internal FireflyLayer()
    {
        IsHitTestVisible = false;
        ClipToBounds = true;
        Unloaded += (_, _) => Clear();
    }

    internal void Burst(Point normalizedPosition, Color color, double strength)
    {
        if (!double.IsFinite(normalizedPosition.X) || !double.IsFinite(normalizedPosition.Y) || !double.IsFinite(strength)) return;
        if (_pulses.Count == Limit) _pulses.RemoveAt(0);
        if (!_clock.IsRunning)
        {
            _clock.Restart();
            CompositionTarget.Rendering += Advance;
        }
        _now = _clock.Elapsed.TotalSeconds;
        var center = new Point(Math.Clamp(normalizedPosition.X, 0, 1), Math.Clamp(normalizedPosition.Y, 0, 1));
        _pulses.Add(new Pulse(_now, center, color, Math.Clamp(strength, 0, 1), _random));
        InvalidateVisual();
    }

    internal void Clear()
    {
        if (!_clock.IsRunning) return;
        CompositionTarget.Rendering -= Advance;
        _clock.Reset();
        _pulses.Clear();
        InvalidateVisual();
    }

    private void Advance(object? sender, EventArgs args)
    {
        double now = _clock.Elapsed.TotalSeconds;
        if (now - _now < 1d / 75) return;
        _now = now;
        while (_pulses.Count > 0 && now - _pulses[0].Start >= Lifetime) _pulses.RemoveAt(0);
        if (_pulses.Count == 0) Clear();
        else InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        if (ActualWidth < 1 || ActualHeight < 1) return;
        double scale = Math.Clamp(Math.Min(ActualWidth, ActualHeight) / 860, 0.6, 1.8);
        foreach (var pulse in _pulses)
        {
            var origin = new Point(pulse.Center.X * ActualWidth, pulse.Center.Y * ActualHeight);
            pulse.Draw(dc, origin, scale, _now - pulse.Start);
        }
    }

    private sealed class Pulse
    {
        internal readonly double Start;
        internal readonly Point Center;
        private readonly double _reach;
        private readonly Spark[] _sparks;
        private readonly RadialGradientBrush _halo;
        private readonly Pen _ring;

        internal Pulse(double start, Point center, Color color, double strength, Random random)
        {
            Start = start;
            Center = center;
            _reach = 0.62 + strength * 0.65;
            var tint = ArtworkPalette.Blend(color, Colors.White, 0.14);
            _halo = Glow(tint, 88);
            _ring = Stroke(ArtworkPalette.Blend(tint, Colors.White, 0.36), 175, 1.15);
            var cool = new Ink(tint);
            var warm = new Ink(ArtworkPalette.Blend(tint, Color.FromRgb(255, 200, 106), 0.77));
            _sparks = new Spark[16 + (int)(14 * strength)];
            double phase = random.NextDouble() * Math.Tau;
            double twist = random.Next(2) == 0 ? 1 : -1;
            for (int i = 0; i < _sparks.Length; i++)
            {
                double angle = phase + i * 2.399963 + random.NextDouble() * 0.15;
                _sparks[i] = new Spark(i % 4 == 0 ? warm : cool,
                    new Vector(Math.Cos(angle), Math.Sin(angle)), (74 + random.NextDouble() * 142) * _reach,
                    twist * (0.14 + random.NextDouble() * 0.5), random.NextDouble() * Math.Tau,
                    0.85 + random.NextDouble() * 1.3, 0.94 + random.NextDouble() * (Lifetime - 0.94));
            }
        }

        internal void Draw(DrawingContext dc, Point origin, double scale, double age)
        {
            // Two soft ripples at the touch point, fading before the lights drift apart.
            for (int i = 0; i < 2; i++)
            {
                double t = (age - 0.14 * i) / 0.82;
                if (t is < 0 or >= 1) continue;
                double radius = scale * (7 + 105 * _reach * t * (2 - t));
                dc.PushOpacity((1 - t) * (1 - t) / (1 + i));
                if (i == 0) dc.DrawEllipse(_halo, null, origin, radius + 50 * scale, radius + 50 * scale);
                dc.DrawEllipse(null, _ring, origin, radius, radius);
                dc.Pop();
            }
            foreach (var spark in _sparks) spark.Draw(dc, origin, scale, age);
        }
    }

    private readonly record struct Spark(Ink Ink, Vector Direction, double Range, double Curl, double Phase, double Size, double Life)
    {
        // Integrate an exponentially damped launch, then add crosswind and buoyancy.
        // Sampling the same curve for the tail keeps its length independent of FPS.
        private Vector Offset(double t)
        {
            double travel = 1 - Math.Exp(-3.4 * t);
            double sway = Math.Sin(Phase + t * 5) * 9 * t;
            double bend = Range * Curl * travel * travel + sway;
            return Direction * (Range * travel) + new Vector(-Direction.Y, Direction.X) * bend
                + new Vector(sway, -32 * t * t);
        }

        internal void Draw(DrawingContext dc, Point origin, double scale, double age)
        {
            if (age >= Life) return;
            double fade = Math.Min(1, (Life - age) / 0.68);
            double pulse = 0.8 + 0.2 * Math.Sin(Phase + age * 10);
            double radius = Size * scale * pulse * fade;
            var head = origin + Offset(age) * scale;
            var from = head;
            for (int i = 0; i < Ink.Trail.Length; i++)
            {
                double t = Math.Max(0, age - (i + 1) * 0.026 * fade);
                var end = origin + Offset(t) * scale;
                dc.DrawLine(Ink.Trail[i], from, end);
                if (t == 0) break;
                from = end;
            }
            dc.DrawEllipse(Ink.Light, null, head, radius * 8, radius * 8);
            dc.DrawEllipse(Ink.Core, null, head, radius, radius);
        }
    }

    private sealed class Ink
    {
        internal readonly Brush Core, Light;
        internal readonly Pen[] Trail;
        internal Ink(Color color)
        {
            var pearl = ArtworkPalette.Blend(color, Colors.White, 0.7);
            Core = new SolidColorBrush(pearl);
            Core.Freeze();
            Light = Glow(color, 185);
            Trail = [Stroke(pearl, 165, 1.3), Stroke(color, 130, 1.1), Stroke(color, 80, 0.9), Stroke(color, 34, 0.7)];
        }
    }

    private static Pen Stroke(Color color, byte alpha, double width)
    {
        var pen = new Pen(new SolidColorBrush(color with { A = alpha }), width);
        pen.Freeze();
        return pen;
    }

    private static RadialGradientBrush Glow(Color color, byte strength)
    {
        var brush = new RadialGradientBrush();
        brush.GradientStops.Add(new(color with { A = strength }, 0));
        brush.GradientStops.Add(new(color with { A = (byte)(strength * 0.35) }, 0.25));
        brush.GradientStops.Add(new(color with { A = 0 }, 1));
        brush.Freeze();
        return brush;
    }
}
