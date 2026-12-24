using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Cadence.Core;
using static System.Math;

namespace Cadence.Windows;

internal sealed class OpalScene : Grid
{
    private static readonly Lazy<BitmapSource[]> Plates = new(() => [Develop(false), Develop(true)]);
    internal static Lazy<BitmapSource[]> PreviewTexture => Plates;
    private readonly Image[] _film = new Image[2];
    private readonly MatrixTransform[] _motion = [new(), new()];
    private readonly RadialGradientBrush _shade = new() { RadiusX = .59, RadiusY = .68 };

    public OpalScene()
    {
        ClipToBounds = true;
        IsHitTestVisible = false;
        Background = new SolidColorBrush(Color.FromRgb(6, 8, 13));
        for (int i = 0; i < 2; i++)
        {
            ColumnDefinitions.Add(new ColumnDefinition());
            var image = new Image
            {
                Stretch = Stretch.Fill, RenderTransform = _motion[i],
                RenderTransformOrigin = new Point(i, .5)
            };
            SetColumn(image, i);
            Children.Add(image);
            _film[i] = image;
        }
        _shade.GradientStops.Add(new(Color.FromArgb(241, 6, 8, 13), .25));
        _shade.GradientStops.Add(new(Color.FromArgb(106, 6, 8, 13), .52));
        _shade.GradientStops.Add(new(Color.FromArgb(0, 6, 8, 13), .76));
        var shade = new Border { Background = _shade };
        SetColumnSpan(shade, 2);
        Children.Add(shade);
    }

    public void Advance(double time, double phrase, double arrival, RhythmFrame audio, Point pointer)
    {
        double x = pointer.X - .5, y = pointer.Y - .5;
        double breath = Sin(PI * phrase);
        for (int i = 0; i < 2; i++)
        {
            var image = _film[i];
            image.Source ??= Plates.Value[i];
            double side = i == 0 ? 1 : -1, phase = i * 2.7;
            double width = 1.035 + .078 * Sin(time * .31 + phase) + .024 * audio.Bass
                + .022 * breath + .105 * x * side;
            double height = 1.16 + .06 * Cos(time * .4 - phase) + .015 * audio.Energy;
            double shear = .047 * Sin(time * .47 + phase) + .028 * y;
            double dy = .017 * Sin(time * .54 - phase) + .032 * y;
            _motion[i].Matrix = new Matrix(width, 0, shear, height,
                -.061 * side * ActualHeight, dy * ActualHeight);
            image.Opacity = Clamp(.84 + .05 * Cos(time * .64 + phase) + .095 * audio.Treble
                + .08 * audio.Hit + .095 * arrival, 0, 1);
        }
        _shade.Center = _shade.GradientOrigin = new Point(.5 - .06 * x, .5 - .075 * y);
    }

    // A studio reflection ramp, sampled by apparent film thickness.
    private static readonly int[] Spectrum =
    [
        0x0a111d, 0x0e3139, 0x03646d, 0xa7eadf, 0xfff4e8, 0xffaf90, 0x8b3841, 0x331333,
        0x100e1f, 0x231434, 0x863c6a, 0xff958c, 0xffe2bb, 0x973c2b, 0x351c2d, 0x0f151d,
        0x063d49, 0x148677, 0x69dee2, 0x826497, 0x624479, 0x170b21, 0x030d16
    ];

    // Shade once on first use. Playback only changes two transforms, opacity and the vignette.
    private static BitmapSource Develop(bool opposite)
    {
        const int width = 896, height = 960;
        var pixels = new byte[width * height * 4];
        double phase = opposite ? 2.21 : 0;
        Parallel.For(0, height, new ParallelOptions { MaxDegreeOfParallelism = 4 }, row =>
        {
            double v = row / (double)height - .57;
            double offset = .14 * Sin(v * 5 + phase) - .09 * v;
            double lift = .06 * Cos(v * 9 + phase);
            for (int column = 0; column < width; column++)
            {
                double u = column / (double)width;
                // Two overlapping surfaces with different curvature split the reflected light.
                double a = u + offset - .055 * Sin(8 * u - 3 * v + phase);
                double b = v + .122 * Sin(u * 6 + v * 2 + phase) + lift;
                double front = .28 - a + .36 * b + .44 * b * b + .14 * Cos(6 * b + phase);
                double back = front + .045 + .094 * Sin(14 * b + 3 * a + phase) + .04 * Sin(11 * a - 6 * b);
                if (back < -.08 && front < -.22) continue;
                double h = (Spectrum.Length - 1) * (1 - Exp(-Max(0, back) * 4));
                int start = Spectrum[(int)h], end = Spectrum[(int)h + 1];
                double fraction = h - (int)h;
                double focus = .5 + .5 * Sin(17 * a - 12 * b + phase);
                double spec = .12 + .88 * focus * focus * focus;
                double warm = (.3 + .7 * spec) * (.68 * Glow(front, 130) + .48 * Glow(front - .02, 21));
                double pearl = .8 * Glow(back - .041, 90) + spec * (.55 * Glow(back - .116, 210)
                    + .76 * Glow(back - .257, 95) + .75 * Glow(back - .391, 260) + .62 * Glow(back - .56, 37));
                double cool = spec * (.75 * Glow(front + .007, 240) + .54 * Glow(back + .19 * front - .55, 95));
                double body = (.57 + .29 * Sin(6 * b + phase) + .18 * Cos(6 * a - phase)
                    + .15 * Sin(20 * a + 5 * b + phase)) * Clamp(1 + back * 38, 0, 1);
                int index = row * width + column;
                int p = 4 * (opposite ? width * height - 1 - index : index);
                pixels[p] = Channel(0, 13 + 168 * warm + 218 * pearl + 244 * cool);
                pixels[p + 1] = Channel(8, 8 + 195 * warm + 210 * pearl + 182 * cool);
                pixels[p + 2] = Channel(16, 6 + 240 * warm + 243 * pearl + 158 * cool);
                pixels[p + 3] = (byte)(255 * Clamp((.95 - u) * 5, 0, 1));

                byte Channel(int shift, double reflection)
                {
                    int lo = (start >> shift) & 255, hi = (end >> shift) & 255;
                    return (byte)Clamp((lo + (hi - lo) * fraction) * body + reflection, 0, 255);
                }
            }
        });
        var plate = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null, pixels, width * 4);
        plate.Freeze();
        return plate;
    }

    private static double Glow(double distance, double falloff) => Exp(-falloff * Abs(distance));
}
