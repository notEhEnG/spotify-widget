using System;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Cadence.Core;
using static System.Math;

namespace Cadence.Windows;

// Looking over the canal from the last floor. The plate includes the reflected
// city, but the passing train, its wake of light, aviation lamps and rain are live.
internal sealed class MidnightScene : FrameworkElement
{
    private const int HeightPx = 1080, Shore = 875, Rail = 964;
    private static readonly Lazy<BitmapSource> Wide = new(() => new City(1920).Paint());
    internal static Lazy<BitmapSource> PreviewTexture => Wide;
    private static readonly Lazy<BitmapSource> Tall = new(() => new City(790).Paint());
    private static readonly Brush Rose = Halo(255, 48, 92), Amber = Halo(255, 162, 78), Blue = Halo(53, 142, 255);
    private static readonly Brush Train = new SolidColorBrush(Color.FromRgb(15, 16, 37));
    private static readonly Brush Light = new SolidColorBrush(Color.FromRgb(255, 205, 142));
    private static readonly Brush Moon = new LinearGradientBrush(new GradientStopCollection
    {
        new(Color.FromArgb(55, 255, 226, 205), 0),
        new(Color.FromArgb(170, 255, 237, 213), .36),
        new(Color.FromArgb(78, 254, 214, 182), .65),
        new(Color.FromArgb(138, 255, 229, 197), 1)
    }, new Point(.46, 0), new Point(.54, 1));
    private static readonly Pen[] Rain = MakeRain();
    private readonly MatrixTransform _view = new();
    private Point _pointer = new(.5, .5);
    private double _time, _phrase, _arrival;
    private RhythmFrame _audio;

    internal MidnightScene()
    {
        ClipToBounds = true;
        IsHitTestVisible = false;
    }

    internal void Advance(double time, double phrase, double arrival, RhythmFrame audio, Point pointer)
    {
        _time = time;
        _phrase = phrase;
        _arrival = arrival;
        _audio = audio;
        _pointer += (pointer - _pointer) * .065;
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        if (ActualWidth < 1 || ActualHeight < 1) return;
        var plate = (ActualWidth < ActualHeight * 1.12 ? Tall : Wide).Value;
        int w = plate.PixelWidth;
        double dx = _pointer.X - .5, dy = _pointer.Y - .5;
        double pulse = .52 * _audio.Hit + .32 * _audio.Bass + .38 * _arrival;
        double sx = ActualWidth / w * 1.026, sy = ActualHeight / HeightPx * 1.026;
        _view.Matrix = new Matrix(sx, 0, 0, sy, ActualWidth * (-.013 + .021 * dx), ActualHeight * (-.013 + .018 * dy));
        dc.PushTransform(_view);
        dc.DrawImage(plate, new Rect(0, 0, w, HeightPx));
        // Leave the clouds in the plate, and preserve a circular disc at any display ratio.
        double radius = Min(48 * sy, ActualWidth * .073);
        dc.DrawEllipse(Moon, null, new Point(.799 * w, 233), radius / sx, radius / sy);

        // Radio beacon and reflected light in the mist.
        var tip = new Point((int)(w * .133), 136);
        double blink = Pow(Max(0, Cos(_time * 3.2)), 8);
        dc.PushOpacity(Min(1, .23 + blink * .67 + pulse * .28));
        dc.DrawEllipse(Rose, null, tip, 23, 20);
        dc.DrawEllipse(Light, null, tip, 2.3, 2.3);
        dc.Pop();
        dc.PushOpacity(.12 + Min(.34, pulse * .26 + _audio.Energy * .09));
        dc.DrawEllipse(Blue, null, new Point(w * .09, 544), w * .18, 243);
        dc.DrawEllipse(Rose, null, new Point(w * .91, 655 - 120 * _phrase), w * .13, 204);
        dc.Pop();

        double head = (_time * 92 + .39 * w) % (w + 660) - 65;
        for (int car = 0; car < 5; car++)
        {
            double x = head - car * 92;
            if (x < 0 || x > w + 95) continue;
            dc.DrawRoundedRectangle(Train, null, new Rect(x - 91, Rail - 19, 90, 18), 3, 3);
            dc.DrawRectangle(Brushes.SlateGray, null, new Rect(x - 88, Rail - 19, 83, 1));
            dc.DrawRectangle(Brushes.IndianRed, null, new Rect(x - 91, Rail - 6, 89, 1.8));
            for (int j = 0; j < 11; j++)
            {
                if ((j + car) % 9 == 1) continue;
                dc.DrawRectangle((j + car) % 4 == 0 ? Brushes.Peru : Light, null,
                    new Rect(x - 86 + j * 7.5, Rail - 15, j % 4 == 0 ? 3 : 5.5, 6));
            }
            dc.PushOpacity(.21 + .13 * _audio.Energy);
            dc.DrawEllipse(Amber, null, new Point(x - 46, Rail - 12), 78, 19);
            dc.DrawEllipse(Amber, null, new Point(x - 46, 1041), 85, 52);
            dc.Pop();
        }
        dc.DrawEllipse(Amber, null, new Point(head, Rail - 8), 42 + 12 * pulse, 13);
        dc.DrawEllipse(Brushes.White, null, new Point(head, Rail - 8), 3, 1.8);
        dc.DrawEllipse(Rose, null, new Point(head - 459, Rail - 8), 18, 11);

        // Three rain depths, pulled sideways by the pointer. Leave the text clear.
        for (int i = 0; i < w / 5; i++)
        {
            double z = (i * .754877666) % 1;
            double y = (i * 433.7 + _time * (315 + 565 * z)) % 1140 - 30;
            double x = ((i * .618034 % 1) * w + w - y * (.095 + dx * .036) + dx * 52 * z) % w;
            if (Abs(x / w - .5) < .3 && y is > 165 and < 764) continue;
            double length = 5 + z * z * 24;
            int brightness = Clamp((int)(z * z * 4 + 2 * _audio.Treble), 0, Rain.Length - 1);
            dc.DrawLine(Rain[brightness], new Point(x, y), new Point(x - length * (.095 + dx * .036), y + length));
        }
        dc.Pop();
    }

    private static Pen[] MakeRain()
    {
        var pens = new Pen[6];
        for (int i = 0; i < pens.Length; i++)
        {
            pens[i] = new Pen(new SolidColorBrush(Color.FromArgb((byte)(14 + i * 8), 162, 202, 255)), .8 + i * .12);
            pens[i].Freeze();
        }
        return pens;
    }

    private static Brush Halo(byte r, byte g, byte b)
    {
        var brush = new RadialGradientBrush();
        brush.GradientStops.Add(new(Color.FromRgb(r, g, b), 0));
        brush.GradientStops.Add(new(Color.FromArgb(65, r, g, b), .4));
        brush.GradientStops.Add(new(Color.FromArgb(0, r, g, b), 1));
        brush.Freeze();
        return brush;
    }

    private sealed class City(int width)
    {
        private readonly Random _rng = new(716);
        private readonly int[] _pixels = new int[width * HeightPx];
        private readonly double[] _noise = new double[256 * 256];

        internal BitmapSource Paint()
        {
            for (int i = 0; i < _noise.Length; i++) _noise[i] = _rng.NextDouble() - .5;
            Sky();
            for (int layer = 0; layer < 5; layer++)
            {
                for (int x = -12; x < width;)
                {
                    int size = _rng.Next(12, 37) + 10 * layer;
                    double edge = Pow(Abs((x + size * .5) / width - .5) * 2, 3);
                    int top = 748 + layer * 23 - _rng.Next(10, 92)
                        - (int)(edge * _rng.Next(105, 350));
                    Tower(x, top, size, layer);
                    x += size - _rng.Next(0, size / 5);
                }
                if (layer == 1) Landmark();
                if (layer == 2) Arcade();
            }
            for (int i = 0; i < width; i += _rng.Next(4, 23))
            {
                int color = _rng.Next(3) == 0 ? 0x8acffc : 0xff9862;
                Box(i, Shore - 7, 3, 2, color);
                Bloom(i, Shore - 6, 8, color, .45);
            }
            Water();
            Bridge();
            // A soft oval holdout for long translated lines and plain lyrics.
            for (int y = 0; y < 840; y++)
            {
                double dy = (y - 494) / 360d;
                for (int x = 0; x < width; x++)
                {
                    double dx = (x / (double)width - .5) / .43;
                    double shade = .79 * Clamp(1.37 - dx * dx - dy * dy, 0, 1);
                    int p = y * width + x;
                    _pixels[p] = Mix(_pixels[p], 0x050917, shade);
                }
            }
            var image = BitmapSource.Create(width, HeightPx, 96, 96, PixelFormats.Bgr32, null, _pixels, width * 4);
            image.Freeze();
            return image;
        }

        private void Sky()
        {
            for (int y = 0; y < Shore; y++)
            {
                double height = y / (double)Shore;
                double py = y - 233;
                for (int x = 0; x < width; x++)
                {
                    double u = x / (double)width;
                    double px = x - width * .799;
                    double d = Sqrt(px * px + py * py);
                    double clouds = Noise(x * .004, y * .011) + .57 * Noise(x * .012, y * .031)
                        + .26 * Noise(x * .026, y * .069) + .11 * Noise(x * .063, y * .149);
                    double fog = Max(.08, .53 + clouds) * (.36 + height);
                    double rim = Exp(-d / 135) * (.9 + .68 * clouds);
                    double rose = Exp(-18 * (u - .83) * (u - .83)) * height * height;
                    double grain = _rng.NextDouble() * 4 - 2;
                    _pixels[y * width + x] = Rgb(5 + 34 * fog + 120 * rose + 91 * rim + grain,
                        10 + 58 * fog + 27 * rose + 114 * rim + grain,
                        30 + 85 * fog + 45 * height + 99 * rim + grain);
                }
            }
        }

        private void Tower(int x, int top, int size, int layer)
        {
            double haze = (4 - layer) * .19;
            int fog = x > width * .65 ? 0x955878 : 0x41669b;
            int wall = Mix(0x06091b, fog, haze + _rng.NextDouble() * .11);
            int face = _rng.Next(size / 5, size / 2);
            Box(x, top, size, Shore - top, wall);
            Box(x, top, face, Shore - top, Mix(wall, 0x030713, .33));
            Box(x + face, top, 1, Shore - top, Mix(wall, 0x7398bd, .35));
            Box(x + size / 4, top - 6, size / 3, 6, wall);
            if (_rng.Next(3) == 1)
            {
                int mast = x + size / 3;
                Box(mast, top - 27, 1, 27, wall);
                Box(mast, top - 27, 2, 2, 0xff5972);
                Bloom(mast, top - 27, 7, 0xff264a, .69);
            }
            int pitch = 4 + layer + _rng.Next(3);
            bool office = _rng.Next(3) == 0;
            int lamp = _rng.Next(4) switch { 0 => 0xff975f, 1 => 0xffda9d, 2 => 0x70c6ff, _ => 0xc1e0ff };
            for (int y = top + 7; y < Shore - 4; y += pitch)
            {
                bool busy = office && _rng.Next(4) == 0;
                for (int j = 3; j < size - pitch / 2; j += pitch - 1)
                {
                    if (_rng.NextDouble() > (busy ? .93 : .28)) continue;
                    int source = _rng.Next(6) == 1 ? 0xffbd80 : lamp;
                    double amount = (.2 + .8 * _rng.NextDouble()) * (1 - haze * .61) * (j < face ? .6 : 1);
                    Box(x + j, y, office ? pitch - 2 : pitch / 2, pitch / 3, Mix(wall, source, amount));
                    if (amount > .73) Bloom(x + j + 1, y + 1, pitch, source, .24);
                }
            }
        }

        private void Landmark()
        {
            int x = (int)(width * .133), radius = Min(58, width / 19);
            Box(x - 1, 136, 3, 160, 0x15142a);
            Box(x - 3, 178, 7, 90, 0x1e213c);
            for (int y = 147; y < 255; y += 27)
                Box(x - 1, y, 2, 13, 0xff4461);
            for (int tier = 0; tier < 5; tier++)
            {
                int half = radius * (tier + 1) / 5;
                int y = 241 + tier * 23;
                Box(x - half, y, half * 2, 30, 0x0b1432);
                for (int offset = -half + 2; offset < half; offset += 5)
                    Box(x + offset, y + 2, 2, 21, offset < 0 ? 0x466290 : 0x9dceec);
                Box(x - half, y, half * 2, 2, 0xff717f);
                Bloom(x, y, half + 13, 0xff2445, .26);
            }
            Tower(x - radius, 356, radius * 2, 3);
            for (int j = -2; j <= 2; j++)
                Box(x + j * radius / 2, 359, 2, 273, j == 2 ? 0xff546b : 0x344372);
            Bloom(x, 138, 16, 0xff213f, .57);
        }

        private void Arcade()
        {
            int x = (int)(width * .922), size = Min(122, width / 8);
            Tower(x - size / 2, 389, size, 3);
            for (int y = 390; y < 526; y += 13)
            {
                Box(x - size / 2, y, size, 3, 0xff688a);
                Bloom(x, y, size / 2, 0xff1442, .13);
            }
            int sign = x - size / 2 - 20;
            Box(sign - 5, 447, 32, 147, 0x1b102b);
            Box(sign, 451, 2, 138, 0xff6080);
            Box(sign + 20, 451, 2, 138, 0xff6080);
            for (int y = 464; y < 580; y += 29)
            {
                for (int i = -7; i <= 7; i++)
                    Box(sign + 10 + i, y - Abs(i), 2, 5, 0xffcad3);
                Bloom(sign + 11, y, 38, 0xff145c, .76);
            }
        }

        private void Water()
        {
            for (int y = Shore; y < HeightPx; y++)
            {
                double z = (y - Shore) / (double)(HeightPx - Shore);
                for (int x = 0; x < width; x++)
                {
                    double ripple = Noise(x * .051, y * .92) + .48 * Noise(x * .18, y * .76);
                    int sourceX = Clamp(x + (int)(ripple * (5 + 38 * z)), 0, width - 1);
                    int sourceY = Shore - 1 - (int)Abs(1.07 * (y - Shore) + ripple * (19 + z * 66));
                    int color = _pixels[sourceY * width + sourceX];
                    _pixels[y * width + x] = Mix(0x070e25, color, Clamp((.69 - .36 * z) * (1 + ripple), 0, 1));
                }
            }
        }

        private void Bridge()
        {
            Box(0, Rail, width, 22, 0x050819);
            Box(0, Rail, width, 2, 0x70708b);
            Box(0, Rail + 7, width, 2, 0x20253b);
            for (int x = 19; x < width; x += 156)
            {
                Box(x, Rail + 16, 22, 102, 0x040617);
                Box(x - 11, Rail + 21, 44, 9, 0x040617);
                Box(x, Rail - 73, 2, 73, 0x0c0d21);
                Box(x - 5, Rail - 70, 24, 2, 0x0c0d21);
                Box(x - 2, Rail + 16, 5, 2, 0xff954f);
                Bloom(x, Rail + 16, 17, 0xff542e, .73);
            }
            Box(0, Rail - 66, width, 1, 0x15152b);
        }

        private void Box(int x, int y, int w, int h, int color)
        {
            int start = Max(0, x), end = Min(width, x + w);
            if (start >= end) return;
            for (int row = Max(0, y); row < Min(HeightPx, y + h); row++)
                Array.Fill(_pixels, color, row * width + start, end - start);
        }

        private void Bloom(int x, int y, int radius, int color, double strength)
        {
            for (int j = Max(0, y - radius); j < Min(HeightPx, y + radius); j++)
            for (int i = Max(0, x - radius); i < Min(width, x + radius); i++)
            {
                double f = Max(0, 1 - ((i - x) * (i - x) + (j - y) * (j - y)) / (double)(radius * radius));
                int p = j * width + i;
                _pixels[p] = Mix(_pixels[p], color, strength * f * f * f);
            }
        }

        private double Noise(double x, double y)
        {
            int a = (int)x, b = (int)y;
            x -= a; y -= b;
            x *= x * (3 - 2 * x); y *= y * (3 - 2 * y);
            int p = (b & 255) << 8, q = ((b + 1) & 255) << 8;
            int c = a & 255, d = (a + 1) & 255;
            return (_noise[p + c] * (1 - x) + _noise[p + d] * x) * (1 - y) +
                (_noise[q + c] * (1 - x) + _noise[q + d] * x) * y;
        }

        private static int Rgb(double r, double g, double b) =>
            (int)Clamp(r, 0, 255) << 16 | (int)Clamp(g, 0, 255) << 8 | (int)Clamp(b, 0, 255);

        private static int Mix(int a, int b, double t) =>
            Rgb((a >> 16) * (1 - t) + (b >> 16) * t, ((a >> 8) & 255) * (1 - t) + ((b >> 8) & 255) * t,
                (a & 255) * (1 - t) + (b & 255) * t);
    }
}
