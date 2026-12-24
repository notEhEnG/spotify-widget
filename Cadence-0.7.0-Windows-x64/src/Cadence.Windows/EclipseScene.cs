using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Cadence.Core;
using static System.Math;

namespace Cadence.Windows;

internal sealed class EclipseScene : FrameworkElement
{
    private const double Radius = 1.055, Center = .35, CosTilt = .755, SinTilt = .656;
    private static readonly Projection Wide = new(1728, 972, 1.778, .72, .303);
    internal static Lazy<BitmapSource> PreviewTexture => Wide.Image;
    private static readonly Projection Tall = new(720, 1368, 1.29, .75, .237);
    private static readonly Brush Corona = Halo(255, 95, 27);
    private static readonly Brush Pearl = Halo(255, 224, 162);
    private static readonly Brush Ice = Halo(114, 157, 255);
    private static readonly Brush[] Stars = Tints(192, 216, 255), Dust = Tints(255, 218, 178);
    private readonly MatrixTransform _camera = new();
    private readonly (double X, double Y, double Depth, double Seed)[] _stars = new (double, double, double, double)[830];
    private Point _pointer = new(.5, .5);
    private RhythmFrame _audio;
    private double _time, _phrase, _arrival;

    internal EclipseScene()
    {
        ClipToBounds = true;
        IsHitTestVisible = false;
        var random = new Random(309);
        for (int i = 0; i < _stars.Length; i++)
            _stars[i] = (random.NextDouble(), random.NextDouble(), Pow(random.NextDouble(), 5), random.NextDouble() * 46);
    }

    internal void Advance(double time, double phrase, double arrival, RhythmFrame audio, Point pointer)
    {
        _time = time;
        _phrase = phrase;
        _arrival = arrival;
        _audio = audio;
        _pointer += (pointer - _pointer) * .055;
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        if (ActualWidth < 1 || ActualHeight < 1) return;
        var view = ActualWidth < ActualHeight * 1.08 ? Tall : Wide;
        int w = view.Width, h = view.Height;
        double dx = _pointer.X - .5, dy = _pointer.Y - .5;
        double pulse = .31 * _audio.Bass + .34 * _audio.Hit + .42 * _arrival;
        double scale = 1.026 + .007 * Sin(.23 * _time) + .003 * _audio.Energy;
        _camera.Matrix = new Matrix(ActualWidth * scale / w, 0, 0, ActualHeight * scale / h,
            ActualWidth * ((1 - scale) * .5 + dx * .017), ActualHeight * ((1 - scale) * .5 + dy * .015));
        dc.PushTransform(_camera);
        dc.DrawImage(view.Image.Value, new Rect(0, 0, w, h));

        foreach (var star in _stars)
        {
            double z = star.Depth;
            double x = star.X + z * (.027 * dx + .008 * Sin(star.Seed + _time * .082));
            double y = star.Y + z * (.018 * dy + .005 * Cos(star.Seed + _time * .065));
            double px = (x - Center) * view.Span, py = (y - view.Horizon) * view.Rise - Radius;
            if (px * px + py * py < Radius * Radius + .02) continue;
            double dim = x is > .23 and < .77 && y is > .22 and < .67 ? .26 : 1;
            double shimmer = .5 + .5 * Sin(star.Seed + _time * (.37 + z));
            int intensity = Clamp((int)(dim * (4 + 6 * z + 5 * shimmer + 3 * _audio.Treble)), 0, 15);
            var p = new Point(x * w, y * h);
            double size = .42 + z * (1.32 + .34 * shimmer);
            if (z > .88 && dim == 1) dc.DrawEllipse(Ice, null, p, size * 4, size * 4);
            dc.DrawEllipse(Stars[intensity], null, p, size, size);
        }

        // Orbit grains on the same foreshortened ellipse used for the ring texture.
        for (int i = 0; i < 240; i++)
        {
            double radius = 2.05 + .64 * ((i * .618034) % 1);
            double angle = .33 + (i * .754878 + _time * .024 / radius) % 1.14;
            double a = radius * Cos(angle), b = -.2 * radius * Sin(angle);
            double px = a * CosTilt + b * SinTilt, py = -a * SinTilt + b * CosTilt;
            double x = Center + px / view.Span, y = view.Horizon + (py + Radius) / view.Rise;
            if (x > 1 || y < 0 || px * px + py * py < Radius * Radius) continue;
            double light = .5 + .5 * Sin(i * 13.87 - _time * 1.27 - _phrase * 2);
            int intensity = Clamp((int)(2 + light * 9 + 5 * _audio.Treble), 0, 15);
            dc.DrawEllipse(Dust[intensity], null, new Point(x * w, y * h), .56 + light * .57, .71);
        }

        var sun = new Point((Center - view.SunOffset / view.Span) * w,
            (view.Horizon + (Radius - view.SunHeight) / view.Rise) * h);
        double flare = view.Width / view.Span * (.105 + .065 * pulse + .01 * Sin(_time * .65));
        dc.PushOpacity(Min(.89, .29 + .55 * pulse));
        dc.DrawEllipse(Corona, null, sun, flare * 1.72, flare * 1.38);
        dc.DrawEllipse(Pearl, null, sun, flare * 2.55, 2.6 + 4 * pulse);
        dc.Pop();
        dc.DrawEllipse(Pearl, null, sun, flare * .45, flare * .45);
        dc.DrawEllipse(Brushes.White, null, sun, flare * .145, flare * .145);
        dc.Pop();
    }

    private static Brush Halo(byte r, byte g, byte b)
    {
        var brush = new RadialGradientBrush();
        brush.GradientStops.Add(new(Color.FromRgb(r, g, b), 0));
        brush.GradientStops.Add(new(Color.FromArgb(53, r, g, b), .4));
        brush.GradientStops.Add(new(Color.FromArgb(0, r, g, b), 1));
        brush.Freeze();
        return brush;
    }

    private static Brush[] Tints(byte r, byte g, byte b)
    {
        var brushes = new Brush[16];
        for (int i = 0; i < brushes.Length; ++i)
        {
            brushes[i] = new SolidColorBrush(Color.FromArgb((byte)(i * 17), r, g, b));
            brushes[i].Freeze();
        }
        return brushes;
    }

    // The planet stays spherical in both compositions. Only the projection chosen
    // for the first frame pays for terrain, optical depth and atmospheric scattering.
    private sealed class Projection
    {
        internal readonly int Width, Height;
        internal readonly double Span, Rise, Horizon, SunOffset, SunHeight;
        internal readonly Lazy<BitmapSource> Image;
        private readonly double[] _noise = new double[256 * 256];

        internal Projection(int width, int height, double span, double horizon, double sunOffset)
        {
            Width = width;
            Height = height;
            Span = span;
            Rise = span * height / width;
            Horizon = horizon;
            SunOffset = sunOffset;
            SunHeight = Sqrt(Radius * Radius - sunOffset * sunOffset);
            Image = new Lazy<BitmapSource>(Paint);
        }

        private BitmapSource Paint()
        {
            var random = new Random(4517);
            for (int i = 0; i < _noise.Length; ++i) _noise[i] = random.NextDouble() - .5;
            var pixels = new byte[Width * Height * 4];
            Parallel.For(0, Height, new ParallelOptions { MaxDegreeOfParallelism = 4 }, row =>
            {
                double y = (double)row / Height;
                double py = (y - Horizon) * Rise - Radius;
                double dy = py + SunHeight;
                double cloudBend = .14 * Sin(4 * y + 3);
                for (int column = 0; column < Width; column++)
                {
                    double x = (double)column / Width;
                    double px = (x - Center) * Span;
                    double dx = px + SunOffset;
                    double sun = Sqrt(dx * dx + dy * dy);
                    double radial = px * px + py * py;
                    double d = Sqrt(radial) - Radius;
                    double u = px + 3, v = py + 3;
                    double r = 3, g = 5, b = 14;
                    void Add(double red, double green, double blue, double strength)
                    {
                        r += red * strength;
                        g += green * strength;
                        b += blue * strength;
                    }

                    if (d >= 0)
                    {
                        double gas = Noise(5 * u, 5 * v) + .5 * Noise(12 * u, 12 * v)
                            + .25 * Noise(30 * u, 30 * v) + .1 * Noise(75 * u, 75 * v);
                        double bend = x - .06 + cloudBend + gas * .3;
                        Add(36, 60, 118, Exp(-17 * bend * bend) * Square(Max(0, gas + .43)));
                        Add(132, 67, 102, Exp(-8 * Square(x - 1.02)) * Square(Max(0, gas + .33)));

                        double along = CosTilt * px - SinTilt * py;
                        double across = SinTilt * px + CosTilt * py;
                        double orbit = Sqrt(along * along + 25 * across * across) + .09;
                        if (orbit < 4.65)
                        {
                            double bands = Exp(-12 * Square(orbit - 2.35)) + .5 * Exp(-44 * Square(orbit - 1.98))
                                + .17 * Exp(-6 * Square(orbit - 3.04));
                            double veins = Noise(orbit * 18, .52) + .5 * Noise(orbit * 81, .73)
                                + .28 * Noise(orbit * 224, 1);
                            double mask = 1 - .65 * Exp(-8 * Square(x - .5) - 26 * Square(y - .49));
                            Add(194, 130, 98, mask * bands * Max(.1, .66 + veins * 1.3 + gas * .25));
                            Add(255, 219, 155, mask * (.49 * Exp(-160 * Abs(orbit - 2.04))
                                + .64 * Exp(-90 * Abs(orbit - 2.45)) + .54 * Exp(-370 * Abs(orbit - 2.89))));
                            Add(53, 61, 114, mask * Exp(-3 * Abs(orbit - 2.41)));
                            Add(116, 52, 83, mask * Exp(-7 * Abs(orbit - 3.41)));
                        }
                        Add(95, 54, 72, Exp(-5 * sun));
                        Add(238, 72, 17, Exp(-14 * d - 2.3 * sun));
                        Add(255, 175, 99, Exp(-92 * d - 1.35 * sun));
                    }
                    else
                    {
                        // Project the cloud deck onto the sphere so its turbulent
                        // banks are foreshortened toward the bright limb.
                        double depth = Sqrt(Radius * Radius - radial);
                        double m = u * .85 + depth * .22, k = v * .35 - depth * .94;
                        double cloud = Noise(m * 7, k * 7) + .65 * Noise(m * 18, k * 18)
                            + .33 * Noise(m * 43, k * 43) + .27 * Noise(m * 120, k * 120)
                            + .14 * Noise(m * 300, k * 300);
                        double light = Pow(Max(0, cloud + .24), 1.35);
                        Add(77, 101, 157, Exp(-depth * 2.65) * light);
                        Add(173, 88, 43, Exp(-depth * 3 - 1.8 * sun) * light);
                        Add(255, 133, 56, Exp(75 * d - 2 * sun));
                    }
                    Add(255, 174, 92, 1.2 * Exp(-370 * Abs(d) - sun * .72));
                    Add(255, 247, 229, 4 * Exp(-66 * sun));
                    Add(254, 115, 23, 1.14 * Exp(-14 * sun));
                    Add(255, 231, 187, .8 * Exp(-850 * Abs(dy - .08 * dx) - 7 * Abs(dx)));
                    double grain = _noise[(row * 1999 + column) & 65535] * 3;
                    int index = (row * Width + column) * 4;
                    pixels[index] = (byte)Clamp(b + grain, 0, 255);
                    pixels[index + 1] = (byte)Clamp(g + grain, 0, 255);
                    pixels[index + 2] = (byte)Clamp(r + grain, 0, 255);
                }
            });
            var plate = BitmapSource.Create(Width, Height, 96, 96, PixelFormats.Bgr32, null, pixels, Width * 4);
            plate.Freeze();
            return plate;
        }

        private static double Square(double x) => x * x;

        private double Noise(double x, double y)
        {
            int a = (int)Floor(x), b = (int)Floor(y);
            x -= a; y -= b;
            x *= x * (3 - 2 * x); y *= y * (3 - 2 * y);
            int p = (b & 255) << 8, q = ((b + 1) & 255) << 8;
            int c = a & 255, d = (a + 1) & 255;
            return (_noise[p + c] * (1 - x) + _noise[p + d] * x) * (1 - y) +
                (_noise[q + c] * (1 - x) + _noise[q + d] * x) * y;
        }
    }
}
