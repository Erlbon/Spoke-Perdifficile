// Licensed under the Apache License 2.0.
using System.IO;
using System.Windows;
using System.Windows.Media;

namespace Perdifficile;

/// <summary>
/// The letters for what the user writes on a page. The screen and the saved PDF use the same font and the same widths, so what is seen
/// is what is saved. Atkinson Hyperlegible Next, or Windows' own Segoe UI when a letter is not in it (Greek, Cyrillic).
/// </summary>
internal sealed class Letters
{
    private static readonly Lazy<Letters> Own = new(() => new Letters(new Uri("pack://application:,,,/Perdifficile;component/Fonts/AtkinsonHyperlegibleNext-Regular.ttf")));
    private static readonly Lazy<Letters> Wide = new(() => new Letters(new Uri(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Fonts), "segoeui.ttf"))));

    private readonly GlyphTypeface _face;

    public byte[] Bytes { get; }

    private Letters(Uri file)
    {
        _face = new GlyphTypeface(file);
        using Stream s = _face.GetFontStream();
        using var m = new MemoryStream();
        s.CopyTo(m);
        Bytes = m.ToArray();
    }

    public static Letters For(string text) =>
        text.EnumerateRunes().All(r => r.Value < 32 || Own.Value._face.CharacterToGlyphMap.ContainsKey(r.Value)) ? Own.Value : Wide.Value;

    public static string[] Lines(string text) => text.Replace("\r\n", "\n").Split('\n');

    public double Baseline(double size) => _face.Baseline * size;

    public double LineHeight(double size) => _face.Height * size;

    public Size Measure(string text, double size)
    {
        string[] lines = Lines(text);
        return new Size(Math.Max(size / 2, lines.Max(l => Widths(l, size).Sum())), lines.Length * LineHeight(size));
    }

    private ushort[] Shapes(string line) => [.. line.EnumerateRunes().Select(r => _face.CharacterToGlyphMap.TryGetValue(r.Value, out ushort g) ? g : (ushort)0)];

    private double[] Widths(string line, double size) => [.. Shapes(line).Select(g => _face.AdvanceWidths[g] * size)];

    public void Draw(DrawingContext dc, string text, double size, Brush ink)
    {
        double y = Baseline(size);
        foreach (string line in Lines(text))
        {
            if (line.Length > 0) dc.DrawGlyphRun(ink, new GlyphRun(_face, 0, false, size, 1, Shapes(line), new Point(0, y), Widths(line, size), null, null, null, null, null, null));
            y += LineHeight(size);
        }
    }
}
