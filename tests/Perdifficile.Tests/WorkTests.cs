using System.IO;
using PdfSharpCore.Pdf.IO;

namespace Perdifficile.Tests;

public sealed class WorkTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("perdifficile").FullName;
    private readonly string _original;

    public WorkTests()
    {
        _original = Path.Combine(_folder, "Cabin.pdf");
        File.WriteAllBytes(_original, Sample.Make());
    }

    public void Dispose() => Directory.Delete(_folder, true);

    private Work Open() => new(Files.Open(_original), _original);

    private static Work TurnFirst(Work work)
    {
        work.Change(work.Now.Turned(new HashSet<Guid> { work.Now.Sheets[0].Id }, 1));
        return work;
    }

    private string[] Names => [.. Directory.GetFiles(_folder).Select(f => Path.GetFileName(f)).Order()];

    [Fact]
    public async Task The_original_is_never_changed_and_the_copy_lies_beside_it()
    {
        using Work work = Open();
        await work.SaveNow();
        Assert.Equal(["Cabin.pdf"], Names);   // nothing is changed, so there is nothing to save

        TurnFirst(work);
        await work.SaveNow();

        Assert.Equal(["Cabin - edited.pdf", "Cabin.pdf"], Names);
        Assert.Equal(Sample.Make(), File.ReadAllBytes(_original));
        using Pdf copy = Files.Open(work.Copy!);
        Assert.Equal(842, copy.Sizes[0].Width);
        await Assert.ThrowsAsync<IOException>(() => work.Rename(_original.ToUpperInvariant()));
        Assert.Equal(Sample.Make(), File.ReadAllBytes(_original));
    }

    [Fact]
    public async Task A_copy_from_another_day_is_not_written_over()
    {
        string older = Path.Combine(_folder, "Cabin - edited.pdf");
        File.WriteAllText(older, "older");

        using Work work = TurnFirst(Open());
        await work.SaveNow();

        Assert.Equal("older", File.ReadAllText(older));
        Assert.Equal("Cabin - edited 2.pdf", Path.GetFileName(work.Copy));
    }

    [Fact]
    public async Task A_copy_that_is_held_by_another_program_is_told_and_saved_later()
    {
        using Work work = TurnFirst(Open());
        await work.SaveNow();
        using (new FileStream(work.Copy!, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            TurnFirst(work);
            await work.SaveNow();
            Assert.False(work.Safe);
            Assert.Contains("open in another program", work.Trouble);
        }

        await work.SaveNow();

        Assert.True(work.Safe);
        Assert.Null(work.Trouble);
        Assert.Equal(["Cabin - edited.pdf", "Cabin.pdf"], Names);   // no half copy is left
    }

    [Fact]
    public void Undo_empties_a_round_choice_and_redo_picks_it_again()
    {
        using Work work = Open();
        Field round = work.First.Fields(2).First(f => f.Kind == FieldKind.Round);
        bool Ticked() => work.First.Fields(2).Single(f => f.Index == round.Index).Ticked;

        work.Change(work.Now.FilledIn(work.First, round, "1"));
        Assert.True(Ticked());
        work.Undo();
        Assert.False(Ticked());
        work.Redo();
        Assert.True(Ticked());
    }

    [Fact]
    public async Task A_locked_pdf_needs_its_password_and_so_does_the_copy()
    {
        using (var pdf = PdfReader.Open(_original, PdfDocumentOpenMode.Modify))
        {
            pdf.SecuritySettings.UserPassword = "apple";
            pdf.Save(_original);
        }
        Assert.True(Assert.Throws<PdfException>(() => Files.Open(_original, "pear")).Password);

        using Work work = TurnFirst(new Work(Files.Open(_original, "apple"), _original));
        await work.SaveNow();

        Assert.True(Assert.Throws<PdfException>(() => Files.Open(work.Copy!)).Password);
        using Pdf copy = Files.Open(work.Copy!, "apple");
        Assert.Equal(4, copy.Count);
    }
}
