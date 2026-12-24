using System;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Cadence.Core;

namespace Cadence.Windows;

// A static, grainy landscape under a live sky. Only the light, stars and the
// broken reflection in the foreground need redrawing on a playback tick.
internal sealed class AfterglowScene : FrameworkElement
{
    private const double Shore = 0.815, Sun = 0.145;
    private static readonly Lazy<BitmapSource> Lake = new(PaintLake);
    internal static Lazy<BitmapSource> PreviewTexture => Lake;
    private static readonly Brush Bloom = Glow(255, 85, 35);
    private static readonly Brush Ember = Glow(255, 180, 101);
    private static readonly Brush Sky = Glow(72, 110, 234);
    private static readonly Brush[] Gold = Tints(255, 196, 137);
    private static readonly Brush[] Ice = Tints(204, 220, 255);
    private static readonly Pen Rim = new(Gold[13], 1);
    private static readonly Brush Disc = new LinearGradientBrush(Color.FromRgb(255, 247, 211), Color.FromRgb(255, 131, 66), 90);
    private readonly (double X,double Y,double Size,double Seed)[] _stars = new (double,double,double,double)[420];
    private double _time, _phase, _arrival;
    private Point _pointer = new(0.5, 0.5);
    private RhythmFrame _audio;

    public AfterglowScene()
    {
        var random = new Random(891);
        for (int i = 0; i < _stars.Length; ++i)
            _stars[i] = (random.NextDouble(), random.NextDouble() * 0.62,
                0.4 + Math.Pow(random.NextDouble(), 7) * 1.4, random.NextDouble() * 80);
    }

    internal void Advance(double time, double phrase, double arrival, RhythmFrame audio, Point pointer)
    {
        _pointer += (pointer - _pointer) * 0.06;
        _time = time;
        _phase = phrase;
        _arrival = arrival;
        _audio = audio;
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        if (w < 1 || h < 1) return;
        dc.DrawImage(Lake.Value, new Rect(0, 0, w, h));
        double scale = Math.Min(w, h);
        double dx = (_pointer.X - 0.5) * 0.035, dy = (_pointer.Y - 0.5) * 0.024;
        double pulse = 0.5 * _audio.Hit + 0.4 * _audio.Bass + 0.45 * _arrival;
        double shimmer = _audio.Treble;
        double x = (Sun + dx * 0.36) * w;
        double y = (0.618 + dy * 0.5 + 0.008 * Math.Sin(_time * 0.22)) * h;
        var sun = new Point(x, y);
        dc.PushOpacity(0.2 + _audio.Energy * 0.23);
        dc.DrawEllipse(Sky, null, new Point(w * (0.88 + dx), h * (0.12 + 0.12 * _phase)), w * 0.32, h * 0.45);
        dc.Pop();
        double radius = scale * (0.073 + pulse * 0.005);
        dc.PushOpacity(0.54 + Math.Min(0.44, pulse * 0.48));
        dc.DrawEllipse(Bloom, null, sun, radius * 4.9, radius * 4.9);
        dc.DrawEllipse(Ember, null, sun, radius * 2.1, radius * 2.1);
        dc.Pop();
        dc.DrawEllipse(Disc, null, sun, radius, radius);
        dc.PushOpacity(0.28);
        dc.DrawEllipse(null, Rim, sun, radius * 1.04, radius * 1.04);
        dc.Pop();
        // A thin orbit traces each phrase. The leading light travels back on the next line.
        double orbit = radius * (1.34 + 0.15 * pulse);
        dc.PushOpacity(0.43);
        dc.DrawEllipse(null, Rim, sun, orbit, orbit);
        dc.Pop();
        double angle = -Math.PI * (1.03 - 1.08 * _phase);
        var satellite = new Point(x + Math.Cos(angle) * orbit, y + Math.Sin(angle) * orbit);
        dc.DrawEllipse(Ember, null, satellite, 13, 13);
        dc.DrawEllipse(Brushes.White, null, satellite, 2.4, 2.4);

        // A lyric onset releases a single meteor across the empty upper sky.
        if (_arrival > 0.012)
        {
            double progress = -Math.Log(_arrival) / 4.45;
            double start = _phase < 0.5 ? 0.35 : 0.89;
            var tip = new Point((start - progress * 0.27) * w, (0.018 + progress * 0.17) * h);
            dc.PushOpacity(Math.Sin(Math.PI * progress));
            for (int j = 0; j < 16; j++)
            {
                double u = j / 15d;
                dc.DrawEllipse(Ice[15 - j], null, new Point(tip.X + w * 0.032 * u, tip.Y - h * 0.02 * u),
                    1.4 - u, 1.4 - u);
            }
            dc.DrawEllipse(Sky, null, tip, 9, 9);
            dc.Pop();
        }

        foreach (var s in _stars)
        {
            if (s.Y > 0.17 && s.X > 0.24 && s.X < 0.76 || s.Y > 0.48) continue;
            double blink = 0.5 + 0.5 * Math.Cos(s.Seed + _time * (0.4 + s.Size));
            int intensity = Math.Clamp((int)(2 + blink * 7 + shimmer * 6), 0, 15);
            double size = s.Size * (0.72 + 0.55 * shimmer);
            var p = new Point((s.X + dx * s.Size * 0.6 + Math.Sin(_time * 0.043 + s.Seed) * 0.007) * w, (s.Y + dy * s.Size) * h);
            if (size > 1.4 && blink > 0.7) dc.DrawEllipse(Sky, null, p, size * 5, size * 5);
            dc.DrawEllipse(Ice[intensity], null, p, size, size);
        }

        for (int i = 1; i <= 220; ++i)
        {
            double z = (i * 0.618034 + _time * 0.026) % 1;
            double wave = Math.Sin(i * 32.61 + _time * 1.3);
            double offset = Math.Sin(i * 7.36) * (0.7 + z) + 0.21 * wave;
            double width = (0.002 + 0.018 * z) * scale * (1 + 0.6 * wave);
            double shine = Math.Max(0, 1 - Math.Abs(offset)) * (0.72 + 0.27 * wave + 0.34 * pulse);
            var p = new Point(x + offset * radius, h * (Shore + (1 - Shore) * z * z));
            dc.DrawEllipse(Gold[Math.Clamp((int)(shine * 15), 0, 15)], null, p, width, 0.4 + z * 0.8);
        }
    }

    private static Brush Glow(byte r, byte g, byte b)
    {
        var glow = new RadialGradientBrush();
        glow.GradientStops.Add(new(Color.FromRgb(r, g, b), 0));
        glow.GradientStops.Add(new(Color.FromArgb(100, r, g, b), 0.4));
        glow.GradientStops.Add(new(Color.FromArgb(0, r, g, b), 1));
        glow.Freeze();
        return glow;
    }

    private static Brush[] Tints(byte r, byte g, byte b)
    {
        var brushes = new Brush[16];
        for (int i = 0; i < brushes.Length; ++i)
        {
            brushes[i] = new SolidColorBrush(Color.FromArgb((byte)(i * 16), r, g, b));
            brushes[i].Freeze();
        }
        return brushes;
    }

    private static BitmapSource PaintLake()
    {
        const int width = 1800, height = 1012;
        const int shore = (int)(height * Shore);
        var pixels = new byte[width * height * 4];
        var noise = new float[256 * 256];
        var rng = new Random(91);
        for (int i = 0; i < noise.Length; i++) noise[i] = rng.NextSingle() - 0.5f;
        double Noise(double x, double y)
        {
            int a = (int)Math.Floor(x), b = (int)Math.Floor(y);
            x -= a; y -= b;
            x *= x * (3 - 2 * x); y *= y * (3 - 2 * y);
            int p = (b & 255) << 8, q = ((b + 1) & 255) << 8;
            int c = a & 255, d = (a + 1) & 255;
            return (noise[p + c] * (1 - x) + noise[p + d] * x) * (1 - y) +
                (noise[q + c] * (1 - x) + noise[q + d] * x) * y;
        }
        static byte Clamp(double value) => (byte)Math.Clamp(value, 0, 255);
        var ridges = new double[5];
        for (int ix = 0; ix < width; ++ix)
        {
            double x = (double)ix / width;
            double dx = x - Sun;
            double sunset = Math.Exp(-dx * dx * 15);
            double dark = 1 - 0.62 * Math.Exp(-Math.Pow((x - 0.5) * 3.3, 4));
            double peak = Math.Exp(-Math.Pow((x - 0.905) * 8.3, 2));
            double edge = Math.Pow(Math.Abs(x - 0.46) * 1.83, 4);
            double valley = 0.041 * Math.Exp(-dx * dx * 185);
            for (int layer = 0; layer < ridges.Length; layer++)
            {
                double k = layer * 16.7;
                double n = Noise(12 * x, k) + 0.5 * Noise(31 * x, k) + 0.25 * Noise(78 * x, k)
                    + 0.11 * Noise(188 * x, k) + 0.05 * Noise(560 * x, k);
                ridges[layer] = 0.732 + layer * 0.024 - edge * 0.16 + valley * (1 - layer / 4d)
                    - peak * (0.25 - layer * 0.045) + n * (0.048 + 0.15 * peak + 0.066 * edge);
            }
            for (int iy = 0; iy < shore; ++iy)
            {
                double y = (double)iy / height;
                double f = y * y;
                double glow = Math.Exp(-Math.Pow((y - 0.72) * 5.6, 2));
                double haze = Noise(x * 5, y * 8) + 0.5 * Noise(x * 12, y * 18);
                double cloud = Noise(x * 10, y * 37 + 3 * haze) + 0.46 * Noise(x * 31, y * 91 + haze)
                    + 0.23 * Noise(x * 94, y * 180) + 0.1 * Noise(x * 254, y * 413);
                double dust = Math.Max(0, 0.4 + haze + 0.45 * cloud) * 42;
                double amber = glow * sunset * (1 + 0.34 * cloud);
                double r = 6 + dark * (55 * f + 168 * amber + 0.84 * dust + 45 * glow);
                double g = 10 + dark * (57 * f + 62 * amber + 0.64 * dust + 4 * glow);
                double b = 25 + dark * (132 * f + 28 * amber + 1.3 * dust + 3 * glow);
                if (y > 0.27)
                {
                    for (int layer = ridges.Length - 1; layer >= 0; layer--)
                    {
                        if (y < ridges[layer]) continue;
                        double lit = (5 - layer) / 5d;
                        double mist = (0.5 + 0.5 * Math.Cos((x - y) * 14)) * 0.26 + 0.8;
                        double light = lit * lit * mist * dark;
                        double crags = Math.Max(0, Noise(x * 94 - y * 32, y * 12) + cloud * 0.56) * peak * 52;
                        r = 6 + light * (54 + 112 * sunset + crags);
                        g = 9 + light * (38 + 33 * sunset + crags);
                        b = 22 + light * (88 + 8 * sunset + crags);
                        break;
                    }
                }
                int index = (iy * width + ix) * 4;
                double grain = rng.NextDouble() * 4 - 2;
                pixels[index] = Clamp(b + grain);
                pixels[index + 1] = Clamp(g + grain);
                pixels[index + 2] = Clamp(r + grain);
            }
            for (int iy = shore; iy < height; ++iy)
            {
                double z = (double)(iy - shore) / (height - shore);
                double ripple = Noise(x * 23, iy * 0.77) + 0.6 * Noise(x * 80, iy * 0.9);
                int src = (Math.Min(shore - 1, (int)(shore - 190 * z + ripple * (7 + 46 * z))) * width + ix) * 4;
                int dest = (iy * width + ix) * 4;
                double brightness = (0.87 - z * 0.5) * (1 + ripple * 0.65);
                double path = Math.Exp(-dx * dx * 122) * (1 - 0.68 * z) * (1 + ripple * 0.62);
                pixels[dest] = Clamp(12 + pixels[src] * brightness + path * 6);
                pixels[dest + 1] = Clamp(4 + pixels[src + 1] * brightness + path * 31);
                pixels[dest + 2] = Clamp(4 + pixels[src + 2] * brightness + path * 93);
            }
        }
        var image = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgr32, null, pixels, width * 4);
        image.Freeze();
        return image;
    }
}
