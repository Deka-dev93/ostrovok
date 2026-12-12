using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Ostrovok.Views;

static class CoverPalette
{
    // Count colours by hue so a large grey background cannot drown out the cover art.
    public static Brush From(BitmapSource cover)
    {
        if (cover == null) return null;
        var small = new TransformedBitmap(cover, new ScaleTransform(
            Math.Min(1, 24.0 / cover.PixelWidth), Math.Min(1, 24.0 / cover.PixelHeight)));
        var bitmap = new FormatConvertedBitmap(small, PixelFormats.Bgra32, null, 0);
        int stride = bitmap.PixelWidth * 4;
        var pixels = new byte[stride * bitmap.PixelHeight];
        bitmap.CopyPixels(pixels, stride, 0);
        var weights = new double[12];
        var sums = new double[12, 3];
        for (int i = 0; i < pixels.Length; i += 4)
        {
            int b = pixels[i], g = pixels[i + 1], r = pixels[i + 2];
            int hi = Math.Max(r, Math.Max(g, b)), lo = Math.Min(r, Math.Min(g, b));
            double chroma = hi - lo;
            if (pixels[i + 3] < 128 || chroma < 18 || hi < 32) continue;
            double hue = hi == r ? (g - b) / chroma : hi == g ? 2 + (b - r) / chroma : 4 + (r - g) / chroma;
            int bin = ((int)Math.Floor(hue * 2 + 0.5) + 12) % 12;
            weights[bin] += chroma;
            sums[bin, 0] += r * chroma;
            sums[bin, 1] += g * chroma;
            sums[bin, 2] += b * chroma;
        }
        int best = Array.IndexOf(weights, weights.Max());
        if (weights[best] == 0) return null;
        byte Channel(int i) => (byte)Math.Round(0.72 * sums[best, i] / weights[best] + 45);
        var brush = new SolidColorBrush(Color.FromRgb(Channel(0), Channel(1), Channel(2)));
        brush.Freeze();
        return brush;
    }
}
