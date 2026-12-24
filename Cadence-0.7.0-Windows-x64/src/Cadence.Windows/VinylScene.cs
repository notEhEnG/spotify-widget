using System;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Cadence.Core;
using static System.Math;

namespace Cadence.Windows;

// The grooves and specular bands stay in the light. Only the printed label,
// lacquer flecks and run-out marks rotate with the platter.
internal sealed class VinylScene : FrameworkElement
{
    private static readonly Lazy<BitmapSource> Lacquer = new(PressRecord);
    internal static Lazy<BitmapSource> PreviewTexture => Lacquer;
    private static readonly Brush Metal = new LinearGradientBrush(new GradientStopCollection
    {
        new(Color.FromRgb(42, 43, 50), 0), new(Color.FromRgb(196, 198, 208), .22),
        new(Colors.White, .32), new(Color.FromRgb(117, 121, 133), .49),
        new(Color.FromRgb(47, 46, 55), .75), new(Color.FromRgb(146, 142, 143), 1)
    }, new Point(0, 0), new Point(1, 0));
    private static readonly Pen Fine = new(new SolidColorBrush(Color.FromArgb(80, 255, 253, 235)), 1);
    private static readonly Pen Cut = new(new SolidColorBrush(Color.FromRgb(10, 8, 16)), 3);
    private readonly RotateTransform _spin = new();
    private readonly RotateTransform _arm = new(12);
    private readonly RadialGradientBrush _light = new();
    private readonly SolidColorBrush _edge = new();
    private Brush _label = Brushes.IndianRed;
    private BitmapSource? _art;
    private Color _color;
    private double _level, _phrase;
    private Point _pointer = new(.5, .5);
    internal double Rotation => _spin.Angle;

    internal VinylScene()
    {
        ClipToBounds = true;
        SetCover(null, Color.FromRgb(232, 119, 83));
    }

    internal void SetCover(BitmapSource? artwork, Color color)
    {
        if (ReferenceEquals(artwork, _art) && color == _color) return;
        _art = artwork;
        _color = color;
        _edge.Color = ArtworkPalette.Blend(color, Colors.White, .36);
        _label = artwork is null
            ? new LinearGradientBrush(_edge.Color, Color.FromRgb(211, 63, 68), 55)
            : new ImageBrush(artwork) { Stretch = Stretch.UniformToFill };
        _light.GradientStops.Clear();
        _light.GradientStops.Add(new(color, 0));
        _light.GradientStops.Add(new(color with { A = 194 }, .42));
        _light.GradientStops.Add(new(color with { A = 25 }, .79));
        _light.GradientStops.Add(new(color with { A = 0 }, 1));
        InvalidateVisual();
    }

    internal void Advance(double position, double duration, double phrase, RhythmFrame audio, Point pointer, bool reduced)
    {
        double angle = reduced ? 0 : position * 200 % 360; // 33 1/3 rpm
        double travel = duration > 0 ? Clamp(position / duration, 0, 1) : 0;
        double level = audio.Bass * .26 + audio.Hit * .16;
        double armAngle = reduced ? 12 : 12 - travel * 26;
        if (_spin.Angle == angle && _arm.Angle == armAngle && _level == level && _phrase == phrase) return;
        _spin.Angle = angle;
        _arm.Angle = armAngle;
        _level = level;
        _phrase = phrase;
        _pointer += (pointer - _pointer) * .05;
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        if (w < 1 || h < 1) return;
        bool tall = w < h * 1.14;
        double r = tall ? Min(w * .43, h * .27) : Min(w * .273, h * .475);
        Point c = tall ? new(w * .5, h * .15) : new(w * .823, h * .49);
        dc.DrawRectangle(Brushes.Black, null, new Rect(0, 0, w, h));
        dc.PushOpacity(.57 + _level);
        var lamp = c + new Vector((_pointer.X - .5) * r * .3, (1 - 2 * _phrase) * r * .24);
        dc.DrawEllipse(_light, null, lamp, r * 1.97, r * 1.93);
        dc.Pop();
        dc.PushOpacity(.18);
        dc.DrawEllipse(_light, null, new Point(w * .09, h * 1.1), w * .84, h * .75);
        dc.Pop();
        dc.DrawEllipse(_edge, null, c, r + 1, r + 1);
        dc.DrawImage(Lacquer.Value, new Rect(c.X - r, c.Y - r, r * 2, r * 2));
        dc.PushTransform(new TranslateTransform(c.X, c.Y));
        dc.PushTransform(new ScaleTransform(r / 400, r / 400));
        dc.PushTransform(_spin);
        dc.DrawEllipse(_label, Cut, new Point(), 133, 133);
        dc.DrawEllipse(null, Fine, new Point(), 123, 123);
        dc.DrawEllipse(null, Fine, new Point(), 118, 118);
        dc.DrawEllipse(null, Fine, new Point(), 43, 43);
        if (_art == null)
        {
            for (int i = -4; i <= 4; i++)
                dc.DrawRoundedRectangle(Brushes.Black, null, new Rect(i * 13 - 3, -90 + Abs(i) * 5, 6, 32 - Abs(i) * 5), 3, 3);
        }
        for (int i = 0; i < 44; i++)
        {
            double a = i * 2.4;
            double radius = 151 + i * 53 % 229;
            dc.DrawEllipse(Fine.Brush, null, new Point(Cos(a) * radius, Sin(a) * radius), .7, .65);
        }
        dc.Pop();
        dc.DrawEllipse(Metal, Cut, new Point(), 10, 10);
        dc.DrawEllipse(Brushes.White, null, new Point(-2, -3), 3, 2);
        // Pivot and stylus move inward as the side plays.
        dc.PushTransform(new TranslateTransform(-277, -327));
        dc.PushTransform(_arm);
        dc.DrawRoundedRectangle(Brushes.Black, null, new Rect(-6, 9, 26, 353), 7, 7);
        dc.DrawRoundedRectangle(Metal, Cut, new Rect(-9, 0, 18, 322), 7, 7);
        dc.DrawRoundedRectangle(Metal, Cut, new Rect(-16, 288, 32, 54), 5, 5);
        dc.DrawRoundedRectangle(Brushes.Black, Fine, new Rect(-21, 332, 42, 62), 8, 8);
        dc.DrawRoundedRectangle(_edge, null, new Rect(-16, 370, 32, 16), 4, 4);
        dc.DrawEllipse(Metal, Cut, new Point(), 43, 43);
        dc.DrawEllipse(Brushes.Black, Fine, new Point(), 31, 31);
        dc.DrawEllipse(Metal, null, new Point(), 20, 20);
        dc.Pop(); dc.Pop(); dc.Pop(); dc.Pop();
    }

    private static BitmapSource PressRecord()
    {
        const int size = 1280;
        int[] pixels = new int[size * size];
        var noise = new Random(6091);
        for (int y = 0; y < size; y++)
        for (int x = 0; x < size; x++)
        {
            double a = (x - 639.5) / 640, b = (y - 639.5) / 640;
            double r = Sqrt(a * a + b * b);
            if (r > 1) continue;
            double theta = Atan2(b, a);
            double spec = Pow(Abs(Cos(theta + .88)), 19) + .72 * Pow(Abs(Cos(theta - .41)), 43);
            double grooves = .7 + .23 * Sin(r * 1160 + .45 * Cos(r * 135)) + .075 * Sin(r * 447);
            if (r < .385 || r > .968 || (r * 8.1) % 1 < .038) grooves = .23;
            if (r > .992) grooves = 1.5;
            double light = (16 + 82 * spec) * grooves + noise.NextDouble() * 3;
            int value = (int)light;
            pixels[y * size + x] = unchecked((int)0xff000000) | ((value + 3) << 16) |
                ((value + 4) << 8) | (int)(light * 1.12 + 9);
        }
        var bitmap = BitmapSource.Create(size, size, 96, 96, PixelFormats.Bgra32, null, pixels, size * 4);
        bitmap.Freeze();
        return bitmap;
    }
}
