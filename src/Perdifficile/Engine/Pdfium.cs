// Licensed under the Apache License 2.0.
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Perdifficile;

/// <summary>The parts of PDFium that Perdifficile uses, as in its public headers (chromium/8230). PDFium allows one caller at a time: hold <see cref="Gate"/>.</summary>
internal static unsafe class Pdfium
{
    private const string Dll = "pdfium";

    public static readonly Lock Gate = new();

    static Pdfium()
    {
        var config = new LibraryConfig { Version = 2 };
        FPDF_InitLibraryWithConfig(&config);
    }

    public const int Annotations = 1, NotIncremental = 2, OnlyUsedLetters = 8, ErrorPassword = 4, WidgetAnnotation = 20, TrueType = 2;

    [StructLayout(LayoutKind.Sequential)]
    public struct LibraryConfig
    {
        public int Version;
        public IntPtr FontPaths, Isolate;
        public uint Slot;
        public IntPtr Platform;
        public int Renderer, FontBackend, Brotli, IsolatePerDocument;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct RectF { public float Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    public struct SizeF { public float Width, Height; }

    [StructLayout(LayoutKind.Sequential)]
    public struct MatrixF { public float A, B, C, D, E, F; }

    [StructLayout(LayoutKind.Sequential)]
    public struct FileWrite { public int Version; public delegate* unmanaged[Cdecl]<FileWrite*, byte*, uint, int> Block; public IntPtr Stream; }

    [StructLayout(LayoutKind.Sequential)]
    public struct FileAccess { public uint Length; public delegate* unmanaged[Cdecl]<byte*, uint, byte*, uint, int> Block; public byte* Bytes; }

    [StructLayout(LayoutKind.Sequential)]
    public struct SystemTime { public ushort Year, Month, DayOfWeek, Day, Hour, Minute, Second, Milliseconds; }

    /// <summary>FPDF_FORMFILLINFO, version 1.</summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct FormInfo
    {
        public int Version;
        public IntPtr Release;
        public delegate* unmanaged[Cdecl]<FormInfo*, IntPtr, double, double, double, double, void> Invalidate;
        public IntPtr OutputSelectedRect;
        public delegate* unmanaged[Cdecl]<FormInfo*, int, void> SetCursor;
        public delegate* unmanaged[Cdecl]<FormInfo*, int, IntPtr, int> SetTimer;
        public delegate* unmanaged[Cdecl]<FormInfo*, int, void> KillTimer;
        public delegate* unmanaged[Cdecl]<FormInfo*, SystemTime> GetLocalTime;
        public IntPtr OnChange;
        public delegate* unmanaged[Cdecl]<FormInfo*, IntPtr, int, IntPtr> GetPage;
        public delegate* unmanaged[Cdecl]<FormInfo*, IntPtr, IntPtr> GetCurrentPage;
        public delegate* unmanaged[Cdecl]<FormInfo*, IntPtr, int> GetRotation;
        public delegate* unmanaged[Cdecl]<FormInfo*, byte*, void> NamedAction;
        public IntPtr TextFieldFocus, UriAction, GoToAction, JavaScript;
        public fixed long Later[24];   // what version 2 adds; PDFium does not read it in version 1
    }

    /// <summary>What PDFium may ask while a field is filled in. Perdifficile draws a page again after a change, so most of it is silent.</summary>
    public static FormInfo NewFormInfo() => new()
    {
        Version = 1, Invalidate = &OnInvalidate, SetCursor = &OnCursor, SetTimer = &OnTimer, KillTimer = &OnKillTimer, GetLocalTime = &OnTime,
        GetPage = &OnPage, GetCurrentPage = &OnCurrentPage, GetRotation = &OnRotation, NamedAction = &OnNamedAction,
    };

    /// <summary>The page that is open now, for PDFium's questions while a field is filled in.</summary>
    public static (IntPtr Page, int Index) OpenPage;

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnInvalidate(FormInfo* f, IntPtr page, double l, double t, double r, double b) { }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnCursor(FormInfo* f, int kind) { }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int OnTimer(FormInfo* f, int wait, IntPtr call) => 1;

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnKillTimer(FormInfo* f, int id) { }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static IntPtr OnPage(FormInfo* f, IntPtr doc, int index) => index == OpenPage.Index ? OpenPage.Page : 0;

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static IntPtr OnCurrentPage(FormInfo* f, IntPtr doc) => OpenPage.Page;

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int OnRotation(FormInfo* f, IntPtr page) => 0;

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnNamedAction(FormInfo* f, byte* name) { }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static SystemTime OnTime(FormInfo* f)
    {
        DateTime n = DateTime.Now;
        return new()
        {
            Year = (ushort)n.Year, Month = (ushort)n.Month, DayOfWeek = (ushort)n.DayOfWeek, Day = (ushort)n.Day,
            Hour = (ushort)n.Hour, Minute = (ushort)n.Minute, Second = (ushort)n.Second,
        };
    }

    // the library and the document

    [DllImport(Dll)] public static extern void FPDF_InitLibraryWithConfig(LibraryConfig* config);
    [DllImport(Dll)] public static extern IntPtr FPDF_LoadMemDocument64(byte* data, nuint size, byte* password);
    [DllImport(Dll)] public static extern uint FPDF_GetLastError();
    [DllImport(Dll)] public static extern void FPDF_CloseDocument(IntPtr doc);
    [DllImport(Dll)] public static extern int FPDF_GetPageCount(IntPtr doc);
    [DllImport(Dll)] public static extern IntPtr FPDF_LoadPage(IntPtr doc, int index);
    [DllImport(Dll)] public static extern void FPDF_ClosePage(IntPtr page);
    [DllImport(Dll)] public static extern float FPDF_GetPageWidthF(IntPtr page);
    [DllImport(Dll)] public static extern float FPDF_GetPageHeightF(IntPtr page);
    [DllImport(Dll)] public static extern int FPDF_GetPageSizeByIndexF(IntPtr doc, int index, SizeF* size);
    [DllImport(Dll)] public static extern int FPDF_DeviceToPage(IntPtr page, int x, int y, int w, int h, int rotate, int atX, int atY, double* pageX, double* pageY);
    [DllImport(Dll)] public static extern uint FPDF_GetDocPermissions(IntPtr doc);
    [DllImport(Dll)] public static extern int FPDF_GetSignatureCount(IntPtr doc);
    [DllImport(Dll)] public static extern int FPDF_GetFormType(IntPtr doc);

    // pictures of pages

    [DllImport(Dll)] public static extern IntPtr FPDFBitmap_CreateEx(int w, int h, int format, byte* bits, int stride);
    [DllImport(Dll)] public static extern int FPDFBitmap_FillRect(IntPtr bitmap, int x, int y, int w, int h, uint colour);
    [DllImport(Dll)] public static extern void FPDFBitmap_Destroy(IntPtr bitmap);
    [DllImport(Dll)] public static extern void FPDF_RenderPageBitmap(IntPtr bitmap, IntPtr page, int x, int y, int w, int h, int rotate, int flags);
    [DllImport(Dll)] public static extern void FPDF_FFLDraw(IntPtr form, IntPtr bitmap, IntPtr page, int x, int y, int w, int h, int rotate, int flags);

    // forms

    [DllImport(Dll)] public static extern IntPtr FPDFDOC_InitFormFillEnvironment(IntPtr doc, FormInfo* info);
    [DllImport(Dll)] public static extern void FPDFDOC_ExitFormFillEnvironment(IntPtr form);
    [DllImport(Dll)] public static extern void FPDF_SetFormFieldHighlightAlpha(IntPtr form, byte alpha);
    [DllImport(Dll)] public static extern void FORM_OnAfterLoadPage(IntPtr page, IntPtr form);
    [DllImport(Dll)] public static extern void FORM_OnBeforeClosePage(IntPtr page, IntPtr form);
    [DllImport(Dll)] public static extern int FORM_SetFocusedAnnot(IntPtr form, IntPtr annot);
    [DllImport(Dll)] public static extern int FORM_SelectAllText(IntPtr form, IntPtr page);
    [DllImport(Dll, CharSet = CharSet.Unicode)] public static extern void FORM_ReplaceSelection(IntPtr form, IntPtr page, string text);
    [DllImport(Dll)] public static extern int FORM_ForceToKillFocus(IntPtr form);
    [DllImport(Dll)] public static extern int FORM_SetIndexSelected(IntPtr form, IntPtr page, int index, int selected);
    [DllImport(Dll)] public static extern int FORM_OnChar(IntPtr form, IntPtr page, int letter, int modifier);

    [DllImport(Dll)] public static extern int FPDFPage_GetAnnotCount(IntPtr page);
    [DllImport(Dll)] public static extern IntPtr FPDFPage_GetAnnot(IntPtr page, int index);
    [DllImport(Dll)] public static extern void FPDFPage_CloseAnnot(IntPtr annot);
    [DllImport(Dll)] public static extern int FPDFAnnot_GetSubtype(IntPtr annot);
    [DllImport(Dll)] public static extern int FPDFAnnot_GetRect(IntPtr annot, RectF* rect);
    [DllImport(Dll)] public static extern int FPDFAnnot_GetFlags(IntPtr annot);
    [DllImport(Dll)] public static extern int FPDFAnnot_GetFormFieldType(IntPtr form, IntPtr annot);
    [DllImport(Dll)] public static extern int FPDFAnnot_GetFormFieldFlags(IntPtr form, IntPtr annot);
    [DllImport(Dll)] public static extern uint FPDFAnnot_GetFormFieldName(IntPtr form, IntPtr annot, char* text, uint bytes);
    [DllImport(Dll)] public static extern uint FPDFAnnot_GetFormFieldAlternateName(IntPtr form, IntPtr annot, char* text, uint bytes);
    [DllImport(Dll)] public static extern uint FPDFAnnot_GetFormFieldValue(IntPtr form, IntPtr annot, char* text, uint bytes);
    [DllImport(Dll)] public static extern int FPDFAnnot_GetOptionCount(IntPtr form, IntPtr annot);
    [DllImport(Dll)] public static extern uint FPDFAnnot_GetOptionLabel(IntPtr form, IntPtr annot, int index, char* text, uint bytes);
    [DllImport(Dll)] public static extern int FPDFAnnot_IsOptionSelected(IntPtr form, IntPtr annot, int index);
    [DllImport(Dll)] public static extern int FPDFAnnot_GetFontSize(IntPtr form, IntPtr annot, float* size);
    [DllImport(Dll)] public static extern int FPDFAnnot_IsChecked(IntPtr form, IntPtr annot);

    // words

    [DllImport(Dll)] public static extern IntPtr FPDFText_LoadPage(IntPtr page);
    [DllImport(Dll)] public static extern void FPDFText_ClosePage(IntPtr text);
    [DllImport(Dll)] public static extern int FPDFText_CountChars(IntPtr text);
    [DllImport(Dll)] public static extern int FPDFText_GetCharIndexAtPos(IntPtr text, double x, double y, double nearX, double nearY);
    [DllImport(Dll)] public static extern int FPDFText_CountRects(IntPtr text, int start, int count);
    [DllImport(Dll)] public static extern int FPDFText_GetRect(IntPtr text, int index, double* left, double* top, double* right, double* bottom);
    [DllImport(Dll)] public static extern int FPDFText_GetText(IntPtr text, int start, int count, char* into);
    [DllImport(Dll, CharSet = CharSet.Unicode)] public static extern IntPtr FPDFText_FindStart(IntPtr text, string what, uint flags, int start);
    [DllImport(Dll)] public static extern int FPDFText_FindNext(IntPtr find);
    [DllImport(Dll)] public static extern int FPDFText_GetSchResultIndex(IntPtr find);
    [DllImport(Dll)] public static extern int FPDFText_GetSchCount(IntPtr find);
    [DllImport(Dll)] public static extern void FPDFText_FindClose(IntPtr find);

    // making a new PDF

    [DllImport(Dll)] public static extern IntPtr FPDF_CreateNewDocument();
    [DllImport(Dll)] public static extern IntPtr FPDFPage_New(IntPtr doc, int index, double w, double h);
    [DllImport(Dll)] public static extern void FPDFPage_Delete(IntPtr doc, int index);
    [DllImport(Dll)] public static extern int FPDF_MovePages(IntPtr doc, int* pages, uint count, int to);
    [DllImport(Dll)] public static extern int FPDF_ImportPagesByIndex(IntPtr to, IntPtr from, int* pages, uint count, int at);
    [DllImport(Dll)] public static extern int FPDFPage_GetRotation(IntPtr page);
    [DllImport(Dll)] public static extern void FPDFPage_SetRotation(IntPtr page, int quarters);
    [DllImport(Dll)] public static extern int FPDFPage_Flatten(IntPtr page, int use);
    [DllImport(Dll)] public static extern int FPDFPage_InsertObject(IntPtr page, IntPtr thing);
    [DllImport(Dll)] public static extern int FPDFPage_GenerateContent(IntPtr page);
    [DllImport(Dll)] public static extern IntPtr FPDFPageObj_NewImageObj(IntPtr doc);
    [DllImport(Dll)] public static extern int FPDFImageObj_LoadJpegFileInline(IntPtr* pages, int count, IntPtr image, FileAccess* file);
    [DllImport(Dll)] public static extern int FPDFImageObj_SetBitmap(IntPtr* pages, int count, IntPtr image, IntPtr bitmap);
    [DllImport(Dll)] public static extern int FPDFPageObj_SetMatrix(IntPtr thing, MatrixF* matrix);
    [DllImport(Dll)] public static extern IntPtr FPDFText_LoadFont(IntPtr doc, byte* data, uint size, int type, int cid);
    [DllImport(Dll)] public static extern void FPDFFont_Close(IntPtr font);
    [DllImport(Dll)] public static extern IntPtr FPDFPageObj_CreateTextObj(IntPtr doc, IntPtr font, float size);
    [DllImport(Dll, CharSet = CharSet.Unicode)] public static extern int FPDFText_SetText(IntPtr thing, string text);
    [DllImport(Dll)] public static extern IntPtr FPDFPageObj_CreateNewPath(float x, float y);
    [DllImport(Dll)] public static extern int FPDFPath_LineTo(IntPtr path, float x, float y);
    [DllImport(Dll)] public static extern int FPDFPath_SetDrawMode(IntPtr path, int fill, int stroke);
    [DllImport(Dll)] public static extern int FPDFPageObj_SetStrokeColor(IntPtr thing, uint r, uint g, uint b, uint a);
    [DllImport(Dll)] public static extern int FPDFPageObj_SetStrokeWidth(IntPtr thing, float width);
    [DllImport(Dll)] public static extern int FPDFPageObj_SetLineCap(IntPtr thing, int cap);
    [DllImport(Dll)] public static extern int FPDF_SaveAsCopy(IntPtr doc, FileWrite* to, uint flags);
}
