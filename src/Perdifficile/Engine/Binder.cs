// Licensed under the Apache License 2.0.
using System.IO;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using static Perdifficile.Pdfium;

namespace Perdifficile;

/// <summary>Makes a new PDF of the document as it is now. The PDFs it comes from are opened again for this, and never changed.</summary>
internal static unsafe class Binder
{
    /// <summary>
    /// The first PDF is the one the others go into, so its form, its bookmarks and its other parts stay. Pages from other PDFs keep
    /// their look, but a form on them is no longer a form: what is filled in there becomes part of the page.
    /// </summary>
    public static void Bind(State state, Pdf first, Stream to)
    {
        lock (Gate)
        {
            using Pdf into = Filled(first, state);
            HashSet<int> kept = [.. state.Sheets.Where(s => s.Source == first).Select(s => s.Page)];
            for (int n = into.Count - 1; n >= 0; n--)
                if (!kept.Contains(n)) FPDFPage_Delete(into.Doc, n);
            var placed = kept.Order().Select(n => (first, n)).ToList();

            foreach (Pdf other in state.Sheets.Select(s => s.Source).Where(s => s != first).Distinct())
            {
                // One go for each PDF, so that its fonts and pictures come along once.
                int[] pages = [.. state.Sheets.Where(s => s.Source == other).Select(s => s.Page)];
                using Pdf from = Filled(other, state);
                foreach (int page in pages)
                    if (from.Fields(page).Count > 0) from.With(page, p => FPDFPage_Flatten(p, 0));
                fixed (int* p = pages) Must(FPDF_ImportPagesByIndex(into.Doc, from.Doc, p, (uint)pages.Length, placed.Count));
                placed.AddRange(pages.Select(n => (other, n)));
            }

            int[] order = [.. state.Sheets.Select(s => placed.IndexOf((s.Source, s.Page)))];
            fixed (int* o = order) Must(FPDF_MovePages(into.Doc, o, (uint)order.Length, 0));

            var fonts = new Dictionary<Letters, IntPtr>();
            for (int n = 0; n < state.Sheets.Count; n++)
            {
                Sheet sheet = state.Sheets[n];
                if (sheet.Turn == 0 && sheet.Marks.IsEmpty) continue;
                IntPtr page = FPDF_LoadPage(into.Doc, n);
                Matrix toPdf = Pdf.ToPdf(page);
                foreach (Mark mark in sheet.Marks) Put(into.Doc, page, mark, mark.Place * toPdf, fonts);
                if (!sheet.Marks.IsEmpty) Must(FPDFPage_GenerateContent(page));
                if (sheet.Turn != 0) FPDFPage_SetRotation(page, (FPDFPage_GetRotation(page) + sheet.Turn) % 4);
                FPDF_ClosePage(page);
            }
            foreach (IntPtr font in fonts.Values) FPDFFont_Close(font);
            Write(into.Doc, to);
        }
    }

    private static Pdf Filled(Pdf pdf, State state)
    {
        Pdf fresh = pdf.Again();
        foreach (Filled f in state.Form.Where(f => f.Source == pdf)) fresh.Fill(f.Page, f.Index, f.Value);
        return fresh;
    }

    private static void Must(int went)
    {
        if (went == 0) throw new PdfException("PDFium could not make the copy.");
    }

    private static void Put(IntPtr doc, IntPtr page, Mark mark, Matrix toPdf, Dictionary<Letters, IntPtr> fonts)
    {
        switch (mark.Kind)
        {
            case MarkKind.Text:
                Letters letters = Letters.For(mark.Text);
                if (!fonts.TryGetValue(letters, out IntPtr font))
                    fixed (byte* b = letters.Bytes) fonts[letters] = font = FPDFText_LoadFont(doc, b, (uint)letters.Bytes.Length, TrueType, 1);
                double y = letters.Baseline(mark.Size);
                foreach (string line in Letters.Lines(mark.Text))
                {
                    if (line.Trim().Length > 0)
                    {
                        IntPtr text = FPDFPageObj_CreateTextObj(doc, font, (float)mark.Size);
                        FPDFText_SetText(text, line);
                        // Letters stand up in a PDF, where up is up.
                        Add(page, text, new Matrix(1, 0, 0, -1, 0, y) * toPdf);
                    }
                    y += letters.LineHeight(mark.Size);
                }
                break;
            case MarkKind.Signature:
                IntPtr image = FPDFPageObj_NewImageObj(doc);
                var bits = new FormatConvertedBitmap(mark.Picture!, PixelFormats.Bgra32, null, 0);
                int stride = bits.PixelWidth * 4;
                var pixels = new byte[stride * bits.PixelHeight];
                bits.CopyPixels(pixels, stride, 0);
                fixed (byte* b = pixels)
                {
                    const int WithAlpha = 4;
                    IntPtr map = FPDFBitmap_CreateEx(bits.PixelWidth, bits.PixelHeight, WithAlpha, b, stride);
                    Must(FPDFImageObj_SetBitmap(null, 0, image, map));
                    FPDFBitmap_Destroy(map);
                }
                Add(page, image, new Matrix(mark.Width, 0, 0, -mark.Height, 0, mark.Height) * toPdf);
                break;
            default:
                foreach (Point[] stroke in Mark.Strokes(mark.Kind))
                {
                    Point[] at = [.. stroke.Select(s => toPdf.Transform(new Point(s.X * mark.Width, s.Y * mark.Height)))];
                    IntPtr path = FPDFPageObj_CreateNewPath((float)at[0].X, (float)at[0].Y);
                    foreach (Point p in at.Skip(1)) FPDFPath_LineTo(path, (float)p.X, (float)p.Y);
                    FPDFPath_SetDrawMode(path, 0, 1);
                    FPDFPageObj_SetStrokeColor(path, 0, 0, 0, 255);
                    FPDFPageObj_SetStrokeWidth(path, (float)(mark.Width * Mark.StrokeShare));
                    FPDFPageObj_SetLineCap(path, 1);
                    FPDFPage_InsertObject(page, path);
                }
                break;
        }
    }

    private static void Add(IntPtr page, IntPtr thing, Matrix m)
    {
        var f = new MatrixF { A = (float)m.M11, B = (float)m.M12, C = (float)m.M21, D = (float)m.M22, E = (float)m.OffsetX, F = (float)m.OffsetY };
        FPDFPageObj_SetMatrix(thing, &f);
        FPDFPage_InsertObject(page, thing);
    }

    private static void Write(IntPtr doc, Stream to)
    {
        GCHandle stream = GCHandle.Alloc(to);
        try
        {
            var write = new FileWrite { Version = 1, Block = &OnBlock, Stream = GCHandle.ToIntPtr(stream) };
            // Not incremental: a page that is taken out must be gone from the file, not only from sight.
            if (FPDF_SaveAsCopy(doc, &write, NotIncremental | OnlyUsedLetters) == 0) throw _wrong ?? new PdfException("PDFium could not make the copy.");
        }
        finally
        {
            stream.Free();
            _wrong = null;
        }
    }

    [ThreadStatic] private static Exception? _wrong;

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int OnBlock(FileWrite* self, byte* data, uint size)
    {
        // Nothing may be thrown through PDFium, so a full disk is kept until it is back.
        try { ((Stream)GCHandle.FromIntPtr(self->Stream).Target!).Write(new ReadOnlySpan<byte>(data, (int)size)); }
        catch (IOException e) { _wrong = e; return 0; }
        return 1;
    }

    /// <summary>A PDF with one page that shows a picture (a JPEG), in points.</summary>
    public static byte[] FromPicture(byte[] jpeg, Size size)
    {
        lock (Gate)
        {
            IntPtr doc = FPDF_CreateNewDocument();
            try
            {
                IntPtr page = FPDFPage_New(doc, 0, size.Width, size.Height), image = FPDFPageObj_NewImageObj(doc);
                fixed (byte* b = jpeg)
                {
                    var file = new Pdfium.FileAccess { Length = (uint)jpeg.Length, Block = &OnRead, Bytes = b };
                    Must(FPDFImageObj_LoadJpegFileInline(null, 0, image, &file));
                }
                Add(page, image, new Matrix(size.Width, 0, 0, size.Height, 0, 0));
                Must(FPDFPage_GenerateContent(page));
                FPDF_ClosePage(page);
                using var made = new MemoryStream();
                Write(doc, made);
                return made.ToArray();
            }
            finally { FPDF_CloseDocument(doc); }
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int OnRead(byte* bytes, uint at, byte* into, uint size)
    {
        Buffer.MemoryCopy(bytes + at, into, size, size);
        return 1;
    }
}
