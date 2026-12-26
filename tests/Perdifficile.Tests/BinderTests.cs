using System.IO;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Perdifficile.Tests;

public class BinderTests
{
    // The font files are reached through the program's own address, which WPF knows once there is an Application.
    static BinderTests() => _ = Application.ResourceAssembly;

    private static Pdf Open(string word = "Apple") => new(Sample.Make(word), word);

    private static (byte[] Bytes, Pdf Pdf) Bind(State state, Pdf first)
    {
        using var made = new MemoryStream();
        Binder.Bind(state, first, made);
        return (made.ToArray(), new Pdf(made.ToArray(), "copy"));
    }

    private static string Words(Pdf pdf, int page) => pdf.AllWords(page).Text.Trim();

    private static HashSet<Guid> Ids(State state, params int[] pages) => [.. pages.Select(p => state.Sheets[p].Id)];

    /// <summary>The box around everything dark in a part of the page, in points.</summary>
    private static Rect Ink(Pdf pdf, int page, Rect within)
    {
        Size size = pdf.Sizes[page];
        BitmapSource picture = pdf.Picture(page, (int)size.Width, (int)size.Height);
        var bits = new byte[picture.PixelWidth * picture.PixelHeight * 4];
        picture.CopyPixels(bits, picture.PixelWidth * 4, 0);
        Rect ink = Rect.Empty;
        for (int y = (int)within.Top; y < within.Bottom; y++)
            for (int x = (int)within.Left; x < within.Right; x++)
                if (bits[(y * picture.PixelWidth + x) * 4] < 128) ink.Union(new Point(x + 0.5, y + 0.5));
        return ink;
    }

    [Fact]
    public void Pages_are_sorted_turned_and_joined_with_another_pdf()
    {
        using Pdf apple = Open(), pear = Open("Pear");
        State state = State.Of(apple);
        state = state.Moved(Ids(state, 3), 0);
        state = state.Turned(Ids(state, 1), 1);
        state = state.Plus(State.Pages(pear).Take(2), 2);

        using Pdf copy = Bind(state, apple).Pdf;

        Assert.Equal(["Apple untidy", "Apple first page", "Pear first page", "Pear sideways", "Apple sideways", "Apple form"], Enumerable.Range(0, copy.Count).Select(n => Words(copy, n)));
        Assert.Equal(new Size(842, 595), copy.Sizes[1]);   // turned by the user
        Assert.Equal(new Size(842, 595), copy.Sizes[3]);   // turned already
        Assert.Equal(6, copy.Fields(5).Count);             // still a form
    }

    [Fact]
    public void A_page_that_is_taken_out_is_gone_from_the_file()
    {
        using Pdf apple = Open();
        State state = State.Of(apple);

        (byte[] bytes, Pdf copy) = Bind(state.Without(Ids(state, 0)), apple);

        using (copy) Assert.Equal(3, copy.Count);
        string file = Unpacked(bytes);
        Assert.DoesNotContain("first page", file);
        Assert.Contains("sideways", file);   // so the words would have been readable
    }

    /// <summary>The whole file as text, with its packed parts unpacked.</summary>
    private static string Unpacked(byte[] pdf)
    {
        string raw = Encoding.Latin1.GetString(pdf);
        var all = new StringBuilder(raw);
        foreach (Match m in Regex.Matches(raw, "stream\r?\n"))
        {
            if (m.Index > 2 && raw.Substring(m.Index - 3, 3) == "end") continue;
            try
            {
                using var part = new ZLibStream(new MemoryStream(pdf, m.Index + m.Length, pdf.Length - m.Index - m.Length), CompressionMode.Decompress);
                using var plain = new MemoryStream();
                part.CopyTo(plain);
                all.Append(Encoding.Latin1.GetString(plain.ToArray()));
            }
            catch (InvalidDataException) { }   // a part that is not packed is in the raw text already
        }
        return all.ToString();
    }

    [Fact]
    public void A_form_keeps_what_is_filled_in_and_can_be_filled_in_again()
    {
        using Pdf apple = Open();
        State state = State.Of(apple);
        Field Box(string name, int n = 0) => apple.Fields(2).Where(f => f.Name == name).ElementAt(n);
        state = state.FilledIn(apple, Box("name"), "Ærlig Åse Ødegård").FilledIn(apple, Box("agree"), "1").FilledIn(apple, Box("cabin"), "1")
            .FilledIn(apple, Box("cabin", 1), "1").FilledIn(apple, Box("week"), "Week two").FilledIn(apple, Box("notes"), "One\nTwo");

        using Pdf copy = Bind(state, apple).Pdf;

        List<Field> fields = copy.Fields(2);
        Assert.Equal(["Ærlig Åse Ødegård", "Week two", "One\nTwo"], fields.Where(f => f.Kind is FieldKind.Text or FieldKind.Choice).Select(f => f.Value));
        Assert.Equal([true, false, true], fields.Where(f => f.Kind is FieldKind.Tick or FieldKind.Round).Select(f => f.Ticked));
        Assert.False(Ink(copy, 2, fields[0].Box).IsEmpty);
        Assert.Equal("", Box("name").Value);   // the open one is only changed when it is told to
    }

    [Fact]
    public void A_filled_in_page_from_another_pdf_keeps_what_is_written()
    {
        using Pdf apple = Open(), pear = Open("Pear");
        State state = State.Of(apple).Plus(State.Pages(pear).Skip(2).Take(1), 0).FilledIn(pear, pear.Fields(2)[0], "Kari");

        using Pdf copy = Bind(state, apple).Pdf;

        Assert.Contains("Kari", Words(copy, 0));
        Assert.Empty(copy.Fields(0));
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(0, 1)]
    [InlineData(1, 0)]   // the page has a turn of its own
    [InlineData(1, 3)]
    [InlineData(3, 0)]   // the page leaves its drawing scale changed
    public void Marks_land_where_they_were_put(int page, int turn)
    {
        using Pdf apple = Open();
        State state = State.Of(apple);
        Sheet sheet = state.Sheets[page] with { Turn = turn };
        var dot = new WriteableBitmap(BitmapSource.Create(1, 1, 96, 96, PixelFormats.Bgra32, null, new byte[] { 0, 0, 0, 255 }, 4));
        Size flat = sheet.Flat;
        var signature = new Mark(Guid.NewGuid(), MarkKind.Signature, flat.Width - 200, flat.Height - 100, 60, 20, 0, Picture: dot);
        var tick = new Mark(Guid.NewGuid(), MarkKind.Tick, 40, flat.Height - 60, 20, 20, 0);
        Size size = Letters.For("Ødegård").Measure("Ødegård", 20);
        var text = new Mark(Guid.NewGuid(), MarkKind.Text, 300, flat.Height - 200, size.Width, size.Height, 0, "Ødegård", 20);
        state = state.With(sheet with { Marks = [signature, tick, text] });

        // Turned back, the copy must have the marks where the flat page had them.
        using Pdf copy = Bind(state, apple).Pdf;
        State upright = State.Of(copy);
        using Pdf flatCopy = Bind(upright.Turned(Ids(upright, page), 4 - turn), copy).Pdf;

        foreach (Mark mark in new[] { signature, tick, text })
        {
            Rect around = mark.Bounds;
            around.Inflate(15, 15);
            Rect ink = Ink(flatCopy, page, around);
            Assert.False(ink.IsEmpty);
            Rect allowed = mark.Bounds;
            allowed.Inflate(2, 2);
            Assert.True(allowed.Contains(ink), $"{mark.Kind}: ink {ink}, mark {mark.Bounds}");
            Assert.True(ink.Width > mark.Width * 0.7 && ink.Height > mark.Height * 0.5, $"{mark.Kind}: ink {ink}, mark {mark.Bounds}");
        }
        Assert.Contains("Ødegård", Words(copy, page));
        Assert.Contains("Apple", Words(copy, page));
    }

    [Fact]
    public void Words_are_found_where_they_are()
    {
        using Pdf apple = Open();
        for (int page = 0; page < apple.Count; page++)
        {
            Rect box = Assert.Single(Assert.Single(apple.Find(page, "apple")));
            Rect ink = Ink(apple, page, box);
            Assert.True(ink.Width > box.Width * 0.8 && ink.Height > box.Height * 0.5, $"page {page + 1}: ink {ink}, found {box}");
            var middle = new Vector(0, box.Height / 2);
            // On a page that is turned the words run downwards.
            (Point from, Point to) = page == 1 ? (new Point(box.X + box.Width / 2, box.Y + 1), new Point(box.X + box.Width / 2, box.Bottom - 2)) : (box.TopLeft + middle + new Vector(1, 0), box.TopRight + middle - new Vector(2, 0));
            Assert.Equal("Apple", apple.Between(page, from, to).Text);
        }
    }

    [Fact]
    public void A_picture_becomes_a_page()
    {
        var jpeg = new JpegBitmapEncoder();
        jpeg.Frames.Add(BitmapFrame.Create(BitmapSource.Create(100, 200, 96, 96, PixelFormats.Gray8, null, new byte[100 * 200], 100)));
        using var file = new MemoryStream();
        jpeg.Save(file);

        using var pdf = new Pdf(Binder.FromPicture(file.ToArray(), new Size(300, 600)), "scan");

        Assert.Equal(new Size(300, 600), Assert.Single(pdf.Sizes));
        Assert.Equal(new Rect(0.5, 0.5, 299, 599), Ink(pdf, 0, new Rect(0, 0, 300, 600)));
    }
}
