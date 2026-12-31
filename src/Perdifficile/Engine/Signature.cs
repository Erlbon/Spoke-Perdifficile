// Licensed under the Apache License 2.0.
using System.IO;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Ink;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Perdifficile;

/// <summary>The user's own signature as a picture with nothing behind it, kept on this PC and locked to the Windows account.</summary>
internal static class Signature
{
    /// <summary>With Roda, in the user's own folder there. Without Roda, where Windows keeps programs' settings.</summary>
    private static string Place
    {
        get
        {
            string home = Path.Combine(Roda.Common.RodaSettings.Folder, "Home", Environment.UserName);
            string folder = Directory.Exists(home) ? home : Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            return Path.Combine(folder, "Perdifficile", "signature.bin");
        }
    }

    public static BitmapSource? Load()
    {
        if (!File.Exists(Place)) return null;
        byte[] png;
        // Another Windows account, or a new password set by somebody else: the lock no longer opens, and the user draws a new one.
        try { png = ProtectedData.Unprotect(File.ReadAllBytes(Place), null, DataProtectionScope.CurrentUser); }
        catch (CryptographicException) { return null; }
        var picture = BitmapFrame.Create(new MemoryStream(png), BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
        picture.Freeze();
        return picture;
    }

    public static void Keep(BitmapSource picture)
    {
        var png = new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(picture));
        using var bytes = new MemoryStream();
        png.Save(bytes);
        Directory.CreateDirectory(Path.GetDirectoryName(Place)!);
        File.WriteAllBytes(Place, ProtectedData.Protect(bytes.ToArray(), null, DataProtectionScope.CurrentUser));
    }

    public static void Forget() => File.Delete(Place);

    /// <summary>What was drawn with the mouse, a finger or a pen.</summary>
    public static BitmapSource FromStrokes(StrokeCollection strokes)
    {
        const double Fine = 4;
        Rect box = strokes.GetBounds();
        box.Inflate(1, 1);
        var drawing = new DrawingVisual();
        using (DrawingContext dc = drawing.RenderOpen())
        {
            dc.PushTransform(new ScaleTransform(Fine, Fine));
            dc.PushTransform(new TranslateTransform(-box.X, -box.Y));
            strokes.Draw(dc);
        }
        var picture = new RenderTargetBitmap((int)Math.Ceiling(box.Width * Fine), (int)Math.Ceiling(box.Height * Fine), 96, 96, PixelFormats.Pbgra32);
        picture.Render(drawing);
        picture.Freeze();
        return picture;
    }

    /// <summary>The ink from a photo or a scan of a signature on paper. Null when there is none to see.</summary>
    public static BitmapSource? FromPicture(BitmapSource picture)
    {
        const int Widest = 1600, Tile = 40;
        double scale = Math.Min(1, (double)Widest / Math.Max(picture.PixelWidth, picture.PixelHeight));
        var small = new FormatConvertedBitmap(scale < 1 ? new TransformedBitmap(picture, new ScaleTransform(scale, scale)) : picture, PixelFormats.Bgra32, null, 0);
        int w = small.PixelWidth, h = small.PixelHeight, across = (w + Tile - 1) / Tile, down = (h + Tile - 1) / Tile;
        var bits = new byte[w * h * 4];
        small.CopyPixels(bits, w * 4, 0);

        var light = new double[w * h];
        for (int i = 0; i < light.Length; i++) light[i] = 0.114 * bits[i * 4] + 0.587 * bits[i * 4 + 1] + 0.299 * bits[i * 4 + 2];

        // How bright the paper is around each place, so that a shadow across the photo is not taken for ink.
        var paper = new double[across, down];
        for (int ty = 0; ty < down; ty++)
            for (int tx = 0; tx < across; tx++)
            {
                var here = new List<double>();
                for (int y = ty * Tile; y < Math.Min(h, (ty + 1) * Tile); y += 2)
                    for (int x = tx * Tile; x < Math.Min(w, (tx + 1) * Tile); x += 2) here.Add(light[y * w + x]);
                here.Sort();
                paper[tx, ty] = here[here.Count * 85 / 100];
            }

        double PaperAt(int x, int y)
        {
            double fx = Math.Clamp((x + 0.5) / Tile - 0.5, 0, across - 1), fy = Math.Clamp((y + 0.5) / Tile - 0.5, 0, down - 1);
            int x0 = (int)fx, y0 = (int)fy, x1 = Math.Min(x0 + 1, across - 1), y1 = Math.Min(y0 + 1, down - 1);
            double top = paper[x0, y0] + (paper[x1, y0] - paper[x0, y0]) * (fx - x0), bottom = paper[x0, y1] + (paper[x1, y1] - paper[x0, y1]) * (fx - x0);
            return top + (bottom - top) * (fy - y0);
        }

        const double Faintest = 0.16, Full = 0.42;
        int[] rows = new int[h], columns = new int[w];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                int i = y * w + x;
                double white = PaperAt(x, y), ink = Math.Clamp(((white - light[i]) / Math.Max(1, white) - Faintest) / (Full - Faintest), 0, 1);
                if (ink > 0.5) { rows[y]++; columns[x]++; }
                bits[i * 4 + 3] = (byte)(255 * ink);
            }

        // A speck of dust is one or two dots in a row; a stroke of a pen is more.
        const int Speck = 2;
        int top = Array.FindIndex(rows, n => n > Speck), bottom = Array.FindLastIndex(rows, n => n > Speck);
        int left = Array.FindIndex(columns, n => n > Speck), right = Array.FindLastIndex(columns, n => n > Speck);
        if (top < 0 || left < 0 || right - left < 20 || bottom - top < 8) return null;
        var made = new CroppedBitmap(BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, bits, w * 4), new Int32Rect(left, top, right - left + 1, bottom - top + 1));
        made.Freeze();
        return made;
    }
}
