// Licensed under the Apache License 2.0.
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using static Perdifficile.Pdfium;

namespace Perdifficile;

internal enum FieldKind { Tick = 2, Round = 3, Choice = 4, List = 5, Text = 6 }

/// <summary>One box of a form. <see cref="Box"/> is in points from the top left of the page as the PDF shows it.</summary>
internal sealed record Field(int Page, int Index, FieldKind Kind, string Name, string Label, string Value, bool Ticked, Rect Box,
    string[] Options, bool ReadOnly, bool ManyLines, bool Secret, bool OwnWords, double Size);

internal sealed class PdfException(string message, bool password = false) : Exception(message)
{
    public bool Password => password;
}

/// <summary>
/// One PDF, opened from memory, so the file itself is never held. Places on a page are in points from the top left of the page as
/// the PDF shows it (its own turn is already in them).
/// </summary>
internal sealed unsafe class Pdf : IDisposable
{
    private readonly byte[] _bytes;
    private readonly string? _password;
    private readonly GCHandle _pin;
    private readonly FormInfo* _info;
    private bool _closed;

    public IntPtr Doc { get; private set; }
    public IntPtr Form { get; private set; }
    public string Name { get; }
    public int Count { get; }
    public Size[] Sizes { get; }
    public bool DigitallySigned { get; }

    /// <summary>A form of the kind only Adobe's own programs fill in (XFA without ordinary fields).</summary>
    public bool AdobeForm { get; }

    // What the PDF's maker allows. Everything, when the PDF is not locked.
    public bool MayChange { get; }
    public bool MayFill { get; }
    public bool MayCopy { get; }
    public bool MayPrint { get; }

    public Pdf(byte[] bytes, string name, string? password = null)
    {
        (_bytes, Name, _password) = (bytes, name, password);
        _pin = GCHandle.Alloc(bytes, GCHandleType.Pinned);
        lock (Gate)
        {
            _info = (FormInfo*)NativeMemory.AllocZeroed((nuint)sizeof(FormInfo));
            if (!Load())
            {
                bool locked = FPDF_GetLastError() == ErrorPassword;
                NativeMemory.Free(_info);
                _pin.Free();
                throw new PdfException(locked ? "This PDF is locked with a password." : "This file is damaged, or it is not a PDF.", locked);
            }
            Count = FPDF_GetPageCount(Doc);
            Sizes = new Size[Count];
            for (int n = 0; n < Count; n++)
            {
                SizeF s;
                // A page without a size of its own is shown as A4, not as nothing.
                Sizes[n] = FPDF_GetPageSizeByIndexF(Doc, n, &s) != 0 && s.Width > 0 && s.Height > 0 ? new Size(s.Width, s.Height) : new Size(595, 842);
            }
            DigitallySigned = FPDF_GetSignatureCount(Doc) > 0;
            AdobeForm = FPDF_GetFormType(Doc) == 2;
            uint may = FPDF_GetDocPermissions(Doc);
            (MayPrint, MayChange, MayCopy) = ((may & 4) != 0, (may & 8) != 0, (may & 16) != 0);
            MayFill = MayChange || (may & (32 | 256)) != 0;
        }
    }

    private bool Load()
    {
        fixed (byte* secret = _password is null ? null : Encoding.UTF8.GetBytes(_password + '\0'))
            Doc = FPDF_LoadMemDocument64((byte*)_pin.AddrOfPinnedObject(), (nuint)_bytes.LongLength, secret);
        if (Doc == 0) return false;
        *_info = NewFormInfo();
        Form = FPDFDOC_InitFormFillEnvironment(Doc, _info);
        FPDF_SetFormFieldHighlightAlpha(Form, 0);
        return true;
    }

    private void Unload()
    {
        FPDFDOC_ExitFormFillEnvironment(Form);
        FPDF_CloseDocument(Doc);
    }

    /// <summary>Forgets what is filled in.</summary>
    public void StartOver()
    {
        lock (Gate)
        {
            Unload();
            Load();
        }
    }

    /// <summary>The same PDF opened again, as it was, for making the copy.</summary>
    public Pdf Again() => new(_bytes, Name, _password);

    public void Dispose()
    {
        lock (Gate)
        {
            if (_closed) return;
            _closed = true;
            Unload();
            NativeMemory.Free(_info);
            _pin.Free();
        }
    }

    public T With<T>(int page, Func<IntPtr, T> work)
    {
        lock (Gate)
        {
            ObjectDisposedException.ThrowIf(_closed, this);
            IntPtr p = FPDF_LoadPage(Doc, page);
            if (p == 0) throw new PdfException($"Page {page + 1} is damaged.");
            OpenPage = (p, page);
            FORM_OnAfterLoadPage(p, Form);
            try { return work(p); }
            finally
            {
                FORM_OnBeforeClosePage(p, Form);
                FPDF_ClosePage(p);
                OpenPage = default;
            }
        }
    }

    /// <summary>From points on the page as shown to the PDF's own places, which start at the bottom left and know nothing of the page's turn.</summary>
    public static Matrix ToPdf(IntPtr page)
    {
        const int Fine = 1000;
        int w = (int)Math.Round(FPDF_GetPageWidthF(page) * Fine), h = (int)Math.Round(FPDF_GetPageHeightF(page) * Fine);
        double ox, oy, xx, xy, yx, yy;
        FPDF_DeviceToPage(page, 0, 0, w, h, 0, 0, 0, &ox, &oy);
        FPDF_DeviceToPage(page, 0, 0, w, h, 0, 100 * Fine, 0, &xx, &xy);
        FPDF_DeviceToPage(page, 0, 0, w, h, 0, 0, 100 * Fine, &yx, &yy);
        return new Matrix((xx - ox) / 100, (xy - oy) / 100, (yx - ox) / 100, (yy - oy) / 100, ox, oy);
    }

    private static Matrix FromPdf(IntPtr page)
    {
        Matrix m = ToPdf(page);
        m.Invert();
        return m;
    }

    // ---------- pictures ----------

    public BitmapSource Picture(int page, int width, int height) => With(page, p =>
    {
        int stride = width * 4;
        var bits = new byte[(long)stride * height];
        fixed (byte* b = bits)
        {
            const int WithoutAlpha = 3;
            IntPtr map = FPDFBitmap_CreateEx(width, height, WithoutAlpha, b, stride);
            FPDFBitmap_FillRect(map, 0, 0, width, height, 0xFFFFFFFF);
            FPDF_RenderPageBitmap(map, p, 0, 0, width, height, 0, Annotations);
            FPDF_FFLDraw(Form, map, p, 0, 0, width, height, 0, Annotations);
            FPDFBitmap_Destroy(map);
        }
        var made = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgr32, null, bits, stride);
        made.Freeze();
        return made;
    });

    // ---------- words ----------

    private T Words<T>(int page, Func<IntPtr, IntPtr, T> work) => With(page, p =>
    {
        IntPtr text = FPDFText_LoadPage(p);
        try { return work(p, text); }
        finally { FPDFText_ClosePage(text); }
    });

    private static Rect[] Boxes(IntPtr page, IntPtr text, int start, int count)
    {
        Matrix m = FromPdf(page);
        var boxes = new Rect[Math.Max(0, FPDFText_CountRects(text, start, count))];
        for (int n = 0; n < boxes.Length; n++)
        {
            double l, t, r, b;
            FPDFText_GetRect(text, n, &l, &t, &r, &b);
            boxes[n] = new Rect(m.Transform(new Point(l, t)), m.Transform(new Point(r, b)));
        }
        return boxes;
    }

    /// <summary>Every place on the page where the words are, each as the boxes it covers.</summary>
    public List<Rect[]> Find(int page, string what) => Words(page, (p, text) =>
    {
        var found = new List<Rect[]>();
        IntPtr find = FPDFText_FindStart(text, what, 0, 0);
        while (FPDFText_FindNext(find) != 0) found.Add(Boxes(p, text, FPDFText_GetSchResultIndex(find), FPDFText_GetSchCount(find)));
        FPDFText_FindClose(find);
        return found;
    });

    /// <summary>The letters between two places on the page, and the boxes they cover.</summary>
    public (string Text, Rect[] Boxes) Between(int page, Point from, Point to) => Words(page, (p, text) =>
    {
        int a = At(p, text, from), b = At(p, text, to);
        if (a < 0 || b < 0) return ("", Array.Empty<Rect>());
        (a, b) = (Math.Min(a, b), Math.Max(a, b));
        return (Read(text, a, b - a + 1), Boxes(p, text, a, b - a + 1));
    });

    public (string Text, Rect[] Boxes) AllWords(int page) => Words(page, (p, text) =>
    {
        int count = FPDFText_CountChars(text);
        return count > 0 ? (Read(text, 0, count), Boxes(p, text, 0, count)) : ("", Array.Empty<Rect>());
    });

    private static int At(IntPtr page, IntPtr text, Point place)
    {
        Point q = ToPdf(page).Transform(place);
        // Further and further away, so that a drag that starts in the margin takes the nearest letter.
        foreach (double near in new[] { 3.0, 12, 40, 120 })
        {
            int at = FPDFText_GetCharIndexAtPos(text, q.X, q.Y, near, near);
            if (at >= 0) return at;
        }
        return -1;
    }

    private static string Read(IntPtr text, int start, int count)
    {
        var letters = new char[count + 1];
        fixed (char* c = letters)
        {
            int got = FPDFText_GetText(text, start, count, c);
            return new string(letters, 0, Math.Max(0, got - 1));
        }
    }

    // ---------- forms ----------

    public List<Field> Fields(int page) => With(page, p =>
    {
        var fields = new List<Field>();
        Matrix m = FromPdf(p);
        for (int n = 0, count = FPDFPage_GetAnnotCount(p); n < count; n++)
        {
            IntPtr a = FPDFPage_GetAnnot(p, n);
            if (a == 0) continue;
            const int HiddenOrNotShown = 2 | 32;
            int kind = FPDFAnnot_GetSubtype(a) == WidgetAnnotation ? FPDFAnnot_GetFormFieldType(Form, a) : 0;
            if (Enum.IsDefined((FieldKind)kind) && (FPDFAnnot_GetFlags(a) & HiddenOrNotShown) == 0) fields.Add(Look(page, n, a, (FieldKind)kind, m));
            FPDFPage_CloseAnnot(a);
        }
        return fields;
    });

    private Field Look(int page, int index, IntPtr a, FieldKind kind, Matrix toShown)
    {
        RectF r;
        float size;
        FPDFAnnot_GetRect(a, &r);
        FPDFAnnot_GetFontSize(Form, a, &size);
        int flags = FPDFAnnot_GetFormFieldFlags(Form, a);
        string name = Said((b, l) => FPDFAnnot_GetFormFieldName(Form, a, b, l));
        string label = Said((b, l) => FPDFAnnot_GetFormFieldAlternateName(Form, a, b, l));
        string value = Said((b, l) => FPDFAnnot_GetFormFieldValue(Form, a, b, l));
        string[] options = kind is FieldKind.Choice or FieldKind.List ? OptionsOf(a) : [];
        // A choice's value can be a code. What the user sees is the line that is picked.
        for (int o = 0; o < options.Length; o++)
            if (FPDFAnnot_IsOptionSelected(Form, a, o) != 0) value = options[o];
        return new Field(page, index, kind, name, label.Length > 0 ? label : name, value.Replace("\r\n", "\n").Replace('\r', '\n'),
            kind is FieldKind.Tick or FieldKind.Round && FPDFAnnot_IsChecked(Form, a) != 0,
            new Rect(toShown.Transform(new Point(r.Left, r.Top)), toShown.Transform(new Point(r.Right, r.Bottom))), options,
            ReadOnly: (flags & 1) != 0, ManyLines: (flags & 1 << 12) != 0, Secret: (flags & 1 << 13) != 0, OwnWords: (flags & 1 << 18) != 0, size);
    }

    private string[] OptionsOf(IntPtr a)
    {
        var options = new string[Math.Max(0, FPDFAnnot_GetOptionCount(Form, a))];
        for (int o = 0; o < options.Length; o++) options[o] = Said((b, l) => FPDFAnnot_GetOptionLabel(Form, a, o, b, l));
        return options;
    }

    private delegate uint Asked(char* buffer, uint bytes);

    private static string Said(Asked ask)
    {
        uint bytes = ask(null, 0);
        if (bytes <= 2) return "";
        var letters = new char[bytes / 2];
        fixed (char* c = letters) ask(c, bytes);
        return new string(letters, 0, letters.Length - 1);
    }

    /// <summary>Fills in one box as if the user typed in it, so that PDFium also draws it. A tick is "1", or "" for none.</summary>
    public void Fill(int page, int index, string value) => With(page, p =>
    {
        IntPtr a = FPDFPage_GetAnnot(p, index);
        var kind = (FieldKind)FPDFAnnot_GetFormFieldType(Form, a);
        int option = kind is FieldKind.Choice or FieldKind.List ? Array.IndexOf(OptionsOf(a), value) : -1;
        if (kind is FieldKind.Tick or FieldKind.Round)
        {
            const int Space = 32;
            if (FPDFAnnot_IsChecked(Form, a) != 0 != value.Length > 0)
            {
                FORM_SetFocusedAnnot(Form, a);
                FORM_OnChar(Form, p, Space, 0);
            }
        }
        else
        {
            FORM_SetFocusedAnnot(Form, a);
            if (option >= 0) FORM_SetIndexSelected(Form, p, option, 1);
            else
            {
                FORM_SelectAllText(Form, p);
                FORM_ReplaceSelection(Form, p, value.Replace("\r\n", "\r").Replace('\n', '\r'));
            }
        }
        FORM_ForceToKillFocus(Form);
        FPDFPage_CloseAnnot(a);
        return true;
    });
}
