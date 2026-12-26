// Licensed under the Apache License 2.0.
using System.Collections.Immutable;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Perdifficile;

internal enum MarkKind { Text, Tick, Cross, Signature }

/// <summary>
/// Something the user put on a page. (<see cref="X"/>, <see cref="Y"/>) is its top left corner in points on the page as the PDF shows it,
/// and <see cref="Turn"/> the quarter turns about that corner that keep it upright on a page the user has turned.
/// </summary>
internal sealed record Mark(Guid Id, MarkKind Kind, double X, double Y, double Width, double Height, int Turn, string Text = "", double Size = 11, BitmapSource? Picture = null)
{
    /// <summary>From places in the mark, which starts at (0, 0), to places on the page.</summary>
    public Matrix Place
    {
        get
        {
            Matrix m = Matrix.Identity;
            m.Rotate(90 * Turn);
            m.Translate(X, Y);
            return m;
        }
    }

    public Rect Bounds => Rect.Transform(new Rect(0, 0, Width, Height), Place);

    /// <summary>The two strokes of a tick or a cross, in shares of its size.</summary>
    public static Point[][] Strokes(MarkKind kind) => kind == MarkKind.Tick
        ? [[new(0.08, 0.55), new(0.38, 0.88), new(0.95, 0.1)]]
        : [[new(0.1, 0.1), new(0.9, 0.9)], [new(0.9, 0.1), new(0.1, 0.9)]];

    public const double StrokeShare = 0.14;
}

/// <summary>A page of the document as it is now: which page of which PDF, how the user has turned it and what is put on it.</summary>
internal sealed record Sheet(Guid Id, Pdf Source, int Page, int Turn, ImmutableList<Mark> Marks)
{
    /// <summary>The page's size before the user turned it.</summary>
    public Size Flat => Source.Sizes[Page];

    public Size Shown => Turn % 2 == 0 ? Flat : new Size(Flat.Height, Flat.Width);
}

/// <summary>A filled-in box of a form.</summary>
internal sealed record Filled(Pdf Source, int Page, int Index, string Name, string Value);

/// <summary>The whole document at one moment. A change makes a new one, and Undo goes back to an old one.</summary>
internal sealed record State(ImmutableList<Sheet> Sheets, ImmutableList<Filled> Form)
{
    public static State Of(Pdf pdf) => new([.. Pages(pdf)], []);

    public static IEnumerable<Sheet> Pages(Pdf pdf) => Enumerable.Range(0, pdf.Count).Select(n => new Sheet(Guid.NewGuid(), pdf, n, 0, []));

    public State With(Sheet changed) => this with { Sheets = Sheets.SetItem(Sheets.FindIndex(s => s.Id == changed.Id), changed) };

    public State Turned(IReadOnlySet<Guid> which, int by) =>
        this with { Sheets = [.. Sheets.Select(s => which.Contains(s.Id) ? s with { Turn = (s.Turn + by + 4) % 4 } : s)] };

    public State Without(IReadOnlySet<Guid> which) => this with { Sheets = Sheets.RemoveAll(s => which.Contains(s.Id)) };

    /// <summary>Puts new pages in front of the page at <paramref name="at"/>.</summary>
    public State Plus(IEnumerable<Sheet> more, int at) => this with { Sheets = Sheets.InsertRange(at, more) };

    /// <summary>Moves pages, in the order they have, to the gap before the page that is at <paramref name="gap"/> now.</summary>
    public State Moved(IReadOnlySet<Guid> which, int gap)
    {
        List<Sheet> moving = [.. Sheets.Where(s => which.Contains(s.Id))];
        int before = Sheets.Take(gap).Count(s => !which.Contains(s.Id));
        return this with { Sheets = Sheets.RemoveAll(s => which.Contains(s.Id)).InsertRange(before, moving) };
    }

    /// <summary>One round choice is picked at a time, so a new pick takes the place of the others with its name.</summary>
    public State FilledIn(Pdf source, Field field, string value) => this with
    {
        Form = Form.RemoveAll(f => f.Source == source && (f.Page == field.Page && f.Index == field.Index || field.Kind == FieldKind.Round && f.Name == field.Name))
            .Add(new Filled(source, field.Page, field.Index, field.Name, value)),
    };
}
