using System.Text;

namespace Perdifficile.Tests;

/// <summary>A small PDF written by hand: 1 plain page, 2 a page with a turn of its own, 3 a form, 4 a page that leaves its drawing scale changed.</summary>
internal static class Sample
{
    public static byte[] Make(string word = "Apple")
    {
        string[] objects =
        [
            "<< /Type /Catalog /Pages 2 0 R /AcroForm << /Fields [12 0 R 13 0 R 14 0 R 17 0 R 18 0 R] /DA (/F1 12 Tf 0 g) /DR << /Font << /F1 7 0 R >> >> >> >>",
            "<< /Type /Pages /Kids [3 0 R 4 0 R 5 0 R 6 0 R] /Count 4 >>",
            Page("", 8), Page("/Rotate 90", 9), Page("/Annots [12 0 R 13 0 R 15 0 R 16 0 R 17 0 R 18 0 R]", 10), Page("", 11),
            "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding >>",
            Text($"BT /F1 24 Tf 72 700 Td ({word} first page) Tj ET"), Text($"BT /F1 24 Tf 72 700 Td ({word} sideways) Tj ET"),
            Text($"BT /F1 24 Tf 72 700 Td ({word} form) Tj ET"), Text($"0.5 0 0 0.5 100 100 cm BT /F1 48 Tf 72 700 Td ({word} untidy) Tj ET"),
            Widget("/FT /Tx /T (name) /TU (Your name) /DA (/F1 12 Tf 0 g)", "72 600 300 620"),
            Widget("/FT /Btn /T (agree) /AS /Off /MK << /CA (4) >> /DA (/ZaDb 0 Tf 0 g) /AP << /N << /Yes 19 0 R /Off 20 0 R >> >>", "72 560 90 578"),
            "<< /FT /Btn /Ff 49152 /T (cabin) /Kids [15 0 R 16 0 R] >>",
            Widget("/Parent 14 0 R /AS /Off /MK << /CA (l) >> /AP << /N << /small 19 0 R /Off 20 0 R >> >>", "72 520 90 538"),
            Widget("/Parent 14 0 R /AS /Off /MK << /CA (l) >> /AP << /N << /large 19 0 R /Off 20 0 R >> >>", "120 520 138 538"),
            Widget("/FT /Ch /Ff 131072 /T (week) /Opt [[(1) (Week one)] [(2) (Week two)]] /DA (/F1 12 Tf 0 g)", "72 480 300 500"),
            Widget("/FT /Tx /Ff 4096 /T (notes) /DA (/F1 12 Tf 0 g)", "72 400 300 460"),
            Look("0 0 18 18 re f"), Look(""),
        ];
        var pdf = new StringBuilder("%PDF-1.7\n");
        var at = new List<int>();
        for (int n = 0; n < objects.Length; n++)
        {
            at.Add(pdf.Length);
            pdf.Append($"{n + 1} 0 obj\n{objects[n]}\nendobj\n");
        }
        int table = pdf.Length;
        pdf.Append($"xref\n0 {objects.Length + 1}\n0000000000 65535 f \n");
        foreach (int offset in at) pdf.Append($"{offset:D10} 00000 n \n");
        pdf.Append($"trailer\n<< /Size {objects.Length + 1} /Root 1 0 R >>\nstartxref\n{table}\n%%EOF\n");
        return Encoding.Latin1.GetBytes(pdf.ToString());
    }

    private static string Page(string more, int content) =>
        $"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] /Resources << /Font << /F1 7 0 R >> >> /Contents {content} 0 R {more} >>";

    private static string Text(string commands) => $"<< /Length {commands.Length} >>\nstream\n{commands}\nendstream";

    private static string Look(string commands) => $"<< /Type /XObject /Subtype /Form /BBox [0 0 18 18] /Length {commands.Length} >>\nstream\n{commands}\nendstream";

    private static string Widget(string more, string box) => $"<< /Type /Annot /Subtype /Widget /F 4 /P 5 0 R /Rect [{box}] {more} >>";
}
