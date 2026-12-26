// Licensed under the Apache License 2.0.
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Perdifficile;

/// <summary>Files on their way in, and the original on its way to the Recycle Bin.</summary>
internal static class Files
{
    public static readonly string[] Pictures = [".jpg", ".jpeg", ".png", ".tif", ".tiff", ".bmp", ".gif", ".heic", ".webp"];

    public static readonly Size A4 = new(595, 842);

    public static bool IsPicture(string file) => Pictures.Contains(Path.GetExtension(file), StringComparer.OrdinalIgnoreCase);

    /// <summary>Opens a PDF, or a picture as a PDF with one page. From a file that holds several pictures it takes the first.</summary>
    public static Pdf Open(string file, string? password = null)
    {
        byte[] bytes;
        // Another program may have the file open for writing, and that is no reason not to read it.
        using (var from = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
        {
            if (from.Length > Array.MaxLength) throw new PdfException("This file is over 2 GB, and that is too large for Perdifficile.");
            bytes = new byte[from.Length];
            from.ReadExactly(bytes);
        }
        string name = Path.GetFileNameWithoutExtension(file);
        return new Pdf(IsPicture(file) ? FromPicture(bytes) : bytes, name, password);
    }

    private static byte[] FromPicture(byte[] bytes)
    {
        BitmapFrame picture = Decode(bytes);
        // Never larger than a sheet of paper, and never blown up.
        Size size = new(picture.PixelWidth * 72 / Math.Max(72, picture.DpiX), picture.PixelHeight * 72 / Math.Max(72, picture.DpiY));
        if (Held(picture) is 6 or 8) size = new(size.Height, size.Width);
        Size sheet = size.Width > size.Height ? new(A4.Height, A4.Width) : A4;
        double scale = Math.Min(1, Math.Min(sheet.Width / size.Width, sheet.Height / size.Height));
        return Binder.FromPicture(Jpeg(Upright(picture)), new Size(size.Width * scale, size.Height * scale));
    }

    public static BitmapSource Picture(string file) => Upright(Decode(File.ReadAllBytes(file)));

    private static BitmapFrame Decode(byte[] bytes)
    {
        try { return BitmapFrame.Create(new MemoryStream(bytes), BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad); }
        catch (Exception e) when (e is NotSupportedException or FileFormatException or COMException) { throw new PdfException("Windows cannot open this picture."); }
    }

    /// <summary>How the camera was held: 1 is upright, 3 upside down, 6 and 8 sideways.</summary>
    private static int Held(BitmapFrame picture)
    {
        try { return (picture.Metadata as BitmapMetadata)?.GetQuery("System.Photo.Orientation") is ushort held ? held : 1; }
        catch (Exception e) when (e is NotSupportedException or COMException) { return 1; }   // a type that keeps no such thing
    }

    private static BitmapSource Upright(BitmapFrame picture) => Held(picture) switch
    {
        3 => new TransformedBitmap(picture, new RotateTransform(180)),
        6 => new TransformedBitmap(picture, new RotateTransform(90)),
        8 => new TransformedBitmap(picture, new RotateTransform(270)),
        _ => picture,
    };

    private static byte[] Jpeg(BitmapSource picture)
    {
        // On white, since a JPEG has no see-through parts.
        var white = new DrawingVisual();
        var all = new Rect(0, 0, picture.PixelWidth, picture.PixelHeight);
        using (DrawingContext dc = white.RenderOpen())
        {
            dc.DrawRectangle(Brushes.White, null, all);
            dc.DrawImage(picture, all);
        }
        var flat = new RenderTargetBitmap(picture.PixelWidth, picture.PixelHeight, 96, 96, PixelFormats.Pbgra32);
        flat.Render(white);
        var jpeg = new JpegBitmapEncoder { QualityLevel = 90 };
        jpeg.Frames.Add(BitmapFrame.Create(flat));
        using var made = new MemoryStream();
        jpeg.Save(made);
        return made.ToArray();
    }

    /// <summary>Puts a file in the Recycle Bin. Windows asks first about a file it cannot put there. False when it is left.</summary>
    public static bool Recycle(string file, IntPtr window)
    {
        var job = new FileJob { Window = window, Function = 3, From = file + "\0\0", Flags = AllowUndo | NoConfirmation | Silent | WarnWhenLostForGood };
        return SHFileOperation(ref job) == 0 && !job.Stopped;
    }

    private const ushort Silent = 0x4, NoConfirmation = 0x10, AllowUndo = 0x40, WarnWhenLostForGood = 0x4000;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct FileJob
    {
        public IntPtr Window;
        public uint Function;
        public string From;
        public string? To;
        public ushort Flags;
        [MarshalAs(UnmanagedType.Bool)] public bool Stopped;
        public IntPtr Names;
        public string? Title;
    }

    [DllImport("shell32.dll", EntryPoint = "SHFileOperationW", CharSet = CharSet.Unicode)]
    private static extern int SHFileOperation(ref FileJob job);
}
