using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;

namespace Cadence.Windows;

internal sealed class ImmersiveBackdrop : Grid
{
    internal LyricTide Tide { get; } = new();
    private readonly Image _cover = new() { Stretch = Stretch.Fill, Opacity = 0.13 };
    private readonly Grid _previousPalette = new();
    private readonly Image _dawn = new() { Stretch = Stretch.Fill, Opacity = 0.86 };
    private readonly Image _dusk = new() { Stretch = Stretch.Fill, Opacity = 0.86 };
    private readonly List<AnimationClock> _drift = [];
    private BitmapSource? _art;
    private Color? _accent;
    private bool _play, _running;
    private int _line = int.MinValue;

    public ImmersiveBackdrop()
    {
        ClipToBounds = true;
        IsHitTestVisible = false;
        Background = new LinearGradientBrush(Color.FromRgb(6, 20, 33), Color.FromRgb(17, 9, 30), 45);
        Children.Add(_cover);
        Children.Add(_previousPalette);
        Children.Add(_dawn);
        Children.Add(_dusk);
        var motes = new Image { Source = Dust(), Stretch = Stretch.Fill };
        Children.Add(motes);
        Children.Add(Tide);
        // Quiet the moving strands under the text without dimming the corners.
        var shade = new RadialGradientBrush { RadiusX = 0.51, RadiusY = 0.49 };
        shade.GradientStops.Add(new(Color.FromArgb(96, 6, 10, 25), 0.48));
        shade.GradientStops.Add(new(Color.FromArgb(0, 6, 10, 25), 0.92));
        shade.Freeze();
        Children.Add(new Border { Background = shade });
        Drift(_dawn, new Point(0.12, 0.18), 1.02, 1.21, 12, 17);
        Drift(_dusk, new Point(0.74, 0.77), 1.18, 1.01, 19, 14);
        Drift(motes, new Point(0.56, 0.94), 1, 1.13, 31, 24);
        IsVisibleChanged += (_, _) => SyncMotion();
    }

    public void Update(BitmapSource? artwork, Color accent, bool playing, bool reducedMotion, int lineIndex)
    {
        if (!ReferenceEquals(_art, artwork))
        {
            _art = artwork;
            // Keep broad patches of the sleeve's colour without a full-screen blur pass.
            _cover.Source = artwork is null ? null : new TransformedBitmap(artwork,
                new ScaleTransform(7d / artwork.PixelWidth, 7d / artwork.PixelHeight));
        }
        if (_accent != accent)
        {
            if (_accent.HasValue && IsVisible && !reducedMotion && playing)
            {
                // Keep the outgoing folds in phase with their replacements as the colours change.
                _previousPalette.Children.Clear();
                foreach (var layer in new[] { _dawn, _dusk })
                {
                    _previousPalette.Children.Add(new Image { Source = layer.Source, Stretch = Stretch.Fill,
                        RenderTransform = layer.RenderTransform, RenderTransformOrigin = layer.RenderTransformOrigin });
                    layer.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 0.86, TimeSpan.FromMilliseconds(900))
                        { FillBehavior = FillBehavior.Stop });
                }
                var fade = new DoubleAnimation(0.86, 0, TimeSpan.FromMilliseconds(900));
                fade.Completed += (_, _) => _previousPalette.Children.Clear();
                _previousPalette.BeginAnimation(OpacityProperty, fade);
            }
            _accent = accent;
            double hue = System.Drawing.Color.FromArgb(accent.R, accent.G, accent.B).GetHue();
            _dawn.Source = Silk(hue - 19, false);
            _dusk.Source = Silk(hue + 64, true);
            Tide.Palette(Tint(hue - 19), Tint(hue + 64));
        }

        _play = playing && !reducedMotion;
        SyncMotion();
        if (_running && _line != lineIndex && _line != int.MinValue && lineIndex >= 0)
        {
            var glint = new DoubleAnimation(1, TimeSpan.FromMilliseconds(530))
            {
                AutoReverse = true, FillBehavior = FillBehavior.Stop, AccelerationRatio = 0.3, DecelerationRatio = 0.5
            };
            (lineIndex % 2 == 0 ? _dawn : _dusk).BeginAnimation(OpacityProperty, glint);
        }
        _line = lineIndex;
    }

    private void SyncMotion()
    {
        bool run = _play && IsVisible;
        if (_running == run) return;
        _running = run;
        foreach (var clock in _drift)
        {
            if (run) clock.Controller!.Resume();
            else clock.Controller!.Pause();
        }
        if (!run)
        {
            _previousPalette.BeginAnimation(OpacityProperty, null);
            _previousPalette.Children.Clear();
            _dawn.BeginAnimation(OpacityProperty, null);
            _dusk.BeginAnimation(OpacityProperty, null);
        }
    }

    private void Drift(Image layer, Point origin, double start, double end, double horizontal, double vertical)
    {
        layer.RenderTransformOrigin = origin;
        var scale = new ScaleTransform(start, start);
        layer.RenderTransform = scale;
        Animate(ScaleTransform.ScaleXProperty, horizontal);
        Animate(ScaleTransform.ScaleYProperty, vertical);

        void Animate(DependencyProperty property, double seconds)
        {
            var motion = new DoubleAnimation(start, end, TimeSpan.FromSeconds(seconds))
            {
                AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever,
                EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut }
            };
            var clock = motion.CreateClock();
            clock.Controller!.Pause();
            scale.ApplyAnimationClock(property, clock);
            _drift.Add(clock);
        }
    }

    // Bake the folds and their scattered light only when the palette changes. The compositor
    // moves the two textures at independent rates while the lyrics stay perfectly still.
    private static BitmapSource Silk(double hue, bool reverse)
    {
        const int width = 896, height = 560;
        var pixels = new byte[width * height * 4];
        var random = new Random(reverse ? 49 : 71);
        var shadow = Tint(hue + (reverse ? -37 : 35));
        var highlight = Tint(hue);
        var palette = new Color[256];
        for (int i = 0; i < palette.Length; i++)
        {
            double intensity = i / 255d;
            var color = ArtworkPalette.Blend(shadow, highlight, Math.Min(1, intensity * 1.5));
            palette[i] = ArtworkPalette.Blend(color, Colors.White, 0.57 * intensity * intensity);
        }
        for (int column = 0; column < width; column++)
        {
            double x = (double)column / width;
            double bend = x - (reverse ? 0.44 : 0.39);
            double phase = reverse ? 11 * x + 1.6 : 13 * x + 1;
            double center = reverse
                ? 0.09 + 0.072 * Math.Sin(phase) - 6.5 * bend * bend * bend
                : 0.15 + 0.052 * Math.Sin(phase) - 8.6 * bend * bend * bend;
            double spread = 0.7 + 8 * bend * bend;
            double fold = 0.13 * Math.Sin(9 * x + 0.6) - 0.05;
            double strength = Math.Exp(-5 * x * x) * (0.82 + 0.18 * Math.Sin(17 * x - 0.6));
            for (int row = 0; row < height; row++)
            {
                double y = (double)row / height;
                double d = (y - center) / spread;
                double haze = Math.Exp(-7 * d * d);
                double veil = Math.Exp(-11 * Math.Abs(d + 0.04));
                double thread = Math.Exp(-130 * Math.Abs(d));
                double echo = Math.Exp(-32 * Math.Abs(d - fold));
                double grain = (random.NextDouble() - 0.5) * 0.022;
                double ripples = 0.055 * Math.Sin(185 * d + 3 * Math.Sin(38 * d + 8 * x));
                double light = Math.Clamp(strength * (0.29 * haze + (0.48 + ripples) * veil +
                    0.42 * thread + 0.29 * echo + grain), 0, 1);
                byte opacity = (byte)(255 * light);
                var color = palette[opacity];
                int index = row * width + column;
                int i = 4 * (reverse ? width * height - 1 - index : index);
                pixels[i] = color.B;
                pixels[i + 1] = color.G;
                pixels[i + 2] = color.R;
                pixels[i + 3] = opacity;
            }
        }
        var texture = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null, pixels, width * 4);
        texture.Freeze();
        return texture;
    }

    private static Color Tint(double hue)
    {
        byte Channel(double shift)
        {
            double distance = Math.Abs((hue + shift + 360) % 360 - 180);
            return (byte)(27 + 228 * Math.Clamp(distance / 60 - 1, 0, 1));
        }
        return Color.FromRgb(Channel(0), Channel(240), Channel(120));
    }

    private static DrawingImage Dust()
    {
        var drawing = new DrawingGroup();
        var random = new Random(107);
        using (var dc = drawing.Open())
        {
            dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, 1920, 1080));
            for (int i = 0; i < 220; i++)
            {
                double x = random.NextDouble(), y = random.NextDouble();
                if (Math.Abs(x - 0.5) < 0.34 && Math.Abs(y - 0.5) < 0.27) continue;
                var p = new Point(x * 1920, y * 1080);
                double radius = 0.45 + 1.55 * Math.Pow(random.NextDouble(), 4);
                dc.PushOpacity(0.12 + 0.55 * random.NextDouble());
                dc.DrawEllipse(Brushes.White, null, p, radius, radius);
                dc.Pop();
            }
        }
        var image = new DrawingImage(drawing);
        image.Freeze();
        return image;
    }
}
