using System;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Cadence.Windows;

internal static class ArtworkPalette
{
    public static readonly Color DefaultAccent = Color.FromRgb(106, 193, 241);

    public static Color FromCover(BitmapSource? artwork)
    {
        if (artwork is null) return DefaultAccent;
        const int sampleSize = 24;
        var sample = new TransformedBitmap(artwork, new ScaleTransform(
            (double)sampleSize / artwork.PixelWidth, (double)sampleSize / artwork.PixelHeight));
        var pixels = new FormatConvertedBitmap(sample, PixelFormats.Bgra32, null, 0);
        int stride = pixels.PixelWidth * 4;
        var bytes = new byte[stride * pixels.PixelHeight];
        pixels.CopyPixels(bytes, stride, 0);

        // Group related hues so a few bright pixels cannot outvote a large part of the cover.
        var hues = new (double Weight, double R, double G, double B)[12];
        int visiblePixels = 0;
        for (int i = 0; i < bytes.Length; i += 4)
        {
            if (bytes[i + 3] < 128) continue;
            visiblePixels++;
            int b = bytes[i], g = bytes[i + 1], r = bytes[i + 2];
            int max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b));
            int chroma = max - min;
            if (chroma < 16 || max < 24) continue;

            double hue = System.Drawing.Color.FromArgb(r, g, b).GetHue();
            int bin = (int)((hue + 15) / 30) % hues.Length;
            double weight = Math.Sqrt(chroma) * (0.35 + 0.65 * chroma / max);
            hues[bin].Weight += weight;
            hues[bin].R += r * weight;
            hues[bin].G += g * weight;
            hues[bin].B += b * weight;
        }

        if (visiblePixels == 0) return DefaultAccent;
        var best = hues[0];
        foreach (var hue in hues)
            if (hue.Weight > best.Weight) best = hue;
        if (best.Weight < visiblePixels * 0.16) return Color.FromRgb(204, 210, 217);

        // Lift dark hues and soften saturated ones for contrast against the dark panel.
        double scale = 218 / Math.Max(best.R, Math.Max(best.G, best.B));
        byte Brighten(double channel) => (byte)Math.Round(channel * scale * 0.82 + 45);
        return Color.FromRgb(Brighten(best.R), Brighten(best.G), Brighten(best.B));
    }

    public static Color Blend(Color from, Color to, double amount)
    {
        byte Channel(byte start, byte end) => (byte)Math.Round(start + (end - start) * amount);
        return Color.FromRgb(Channel(from.R, to.R), Channel(from.G, to.G), Channel(from.B, to.B));
    }
}
