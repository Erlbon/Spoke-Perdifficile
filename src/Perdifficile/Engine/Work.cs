// Licensed under the Apache License 2.0.
using System.IO;
using System.Text.RegularExpressions;

namespace Perdifficile;

/// <summary>
/// The document the user has open: how it is now, the way back, and the copy that is saved after every change. The file that was opened
/// is only read, once. Used from the window's thread; the copy itself is made in the background.
/// </summary>
internal sealed partial class Work : IDisposable
{
    private static readonly TimeSpan Rest = TimeSpan.FromMilliseconds(500);

    private readonly List<State> _states;
    private int _at;
    private Task _saving = Task.CompletedTask;
    private Task<string>? _writing;
    private bool _waiting;
    private State? _saved;

    /// <summary>The PDF the others go into.</summary>
    public Pdf First { get; }

    /// <summary>The file that was opened. None for a new scan.</summary>
    public string? Original { get; }

    /// <summary>Where the copy is saved. None until something is changed.</summary>
    public string? Copy { get; private set; }

    /// <summary>Why the last change is not saved.</summary>
    public string? Trouble { get; private set; }

    public State Now => _states[_at];
    public bool CanUndo => _at > 0;
    public bool CanRedo => _at < _states.Count - 1;

    /// <summary>The user has changed something, and not taken it back.</summary>
    public bool Changed => _at > 0;

    /// <summary>Every change is in the copy.</summary>
    public bool Safe => Copy is null ? !Changed && Original is not null : ReferenceEquals(_saved, Now);

    /// <summary>A copy was saved, or could not be.</summary>
    public event Action? Told;

    public Work(Pdf first, string? original)
    {
        (First, Original) = (first, original);
        _states = [State.Of(first)];
        if (original is null) Save();
    }

    public string Name => Path.GetFileNameWithoutExtension(Copy ?? Original ?? First.Name);

    public void Change(State next)
    {
        foreach (Filled f in next.Form.Except(Now.Form)) f.Source.Fill(f.Page, f.Index, f.Value);
        _states.RemoveRange(_at + 1, _states.Count - _at - 1);
        _states.Add(next);
        _at++;
        Save();
    }

    public void Undo() => Go(_at - 1);

    public void Redo() => Go(_at + 1);

    private void Go(int to)
    {
        State old = Now, next = _states[to];
        _at = to;
        if (!old.Form.SequenceEqual(next.Form))
        {
            // A round choice cannot be emptied again by a click, so a form starts over and is filled in up to here.
            foreach (Pdf pdf in old.Form.Concat(next.Form).Select(f => f.Source).Distinct()) pdf.StartOver();
            foreach (Filled f in next.Form) f.Source.Fill(f.Page, f.Index, f.Value);
        }
        Save();
    }

    // ---------- the copy ----------

    /// <summary>Saves soon, and only the newest: a user who types quickly does not start a new copy for every word.</summary>
    private async void Save()
    {
        if (_waiting) return;
        _waiting = true;
        await Task.Delay(Rest);
        if (!_waiting) return;   // somebody could not wait
        await SaveNow();
    }

    /// <summary>Saves the document as it is now. When it cannot, <see cref="Trouble"/> says why.</summary>
    public async Task SaveNow()
    {
        _waiting = false;
        while (!_saving.IsCompleted) await _saving;
        if (Safe) return;
        _saving = Put(Now);
        await _saving;
    }

    /// <summary>Saves before it returns, for when Windows shuts down and waits for nothing else.</summary>
    public void SaveAtOnce()
    {
        try
        {
            if (_writing is not null) Copy = _writing.Result;
            if (!Safe) Copy = Write(Now, Copy, Original, First);
        }
        catch (Exception e) when (e is AggregateException or IOException or UnauthorizedAccessException or PdfException) { }   // nobody is left to tell
    }

    private async Task Put(State state)
    {
        try
        {
            Copy = await (_writing = Task.Run(() => Write(state, Copy, Original, First)));
            (_saved, Trouble) = (state, null);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or PdfException)
        {
            Trouble = e is PdfException ? e.Message
                : Copy is not null && IsHeld(e) ? $"{Path.GetFileName(Copy)} is open in another program. Close it there."
                : e.Message;
        }
        Told?.Invoke();
    }

    /// <summary>Another program holds the file, or does not let it be replaced.</summary>
    private static bool IsHeld(Exception e) => e is UnauthorizedAccessException || (e.HResult & 0xFFFF) is 32 or 33;

    private static string Write(State state, string? copy, string? original, Pdf first)
    {
        bool claimed = copy is null;
        if (copy is null)
        {
            string name = original is null ? first.Name : Plain(Path.GetFileNameWithoutExtension(original)) + (IsSigned(state) ? " - signed" : " - edited");
            string documents = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
            try { copy = Claim(original is null ? documents : Path.GetDirectoryName(original)!, name); }
            // Beside a file on a CD, or in somebody else's folder, nothing can be written.
            catch (Exception e) when (original is not null && e is UnauthorizedAccessException or IOException) { copy = Claim(documents, name); }
        }
        try { WriteTo(state, first, copy); }
        catch
        {
            if (claimed) File.Delete(copy);
            throw;
        }
        return copy;
    }

    public static void WriteTo(State state, Pdf first, string file)
    {
        // The new copy is whole before it takes the old one's place.
        string half = file + ".part";
        try
        {
            using (FileStream to = File.Create(half)) Binder.Bind(state, first, to);
            File.Move(half, file, true);
        }
        catch
        {
            File.Delete(half);
            throw;
        }
    }

    private static bool IsSigned(State state) => state.Sheets.Any(s => s.Marks.Any(m => m.Kind == MarkKind.Signature));

    /// <summary>A name without what an earlier round put behind it.</summary>
    internal static string Plain(string name) => Ending().Replace(name, "");

    [GeneratedRegex(@" - (edited|signed)( \d+)?$")]
    private static partial Regex Ending();

    /// <summary>Takes a name nobody has yet. An empty file holds it until the copy is there.</summary>
    private static string Claim(string folder, string name)
    {
        for (int n = 1; ; n++)
        {
            string file = Path.Combine(folder, n == 1 ? $"{name}.pdf" : $"{name} {n}.pdf");
            try
            {
                new FileStream(file, FileMode.CreateNew).Dispose();
                return file;
            }
            catch (IOException) when (File.Exists(file)) { }
        }
    }

    /// <summary>Moves the copy to a name of the user's own. What is there already is replaced: Windows has asked.</summary>
    public async Task Rename(string to)
    {
        await SaveNow();
        if (Original is not null && string.Equals(Path.GetFullPath(to), Path.GetFullPath(Original), StringComparison.OrdinalIgnoreCase))
            throw new IOException("That is the original, and it is never changed. Pick another name.");
        if (Copy is { } old && Safe) await Task.Run(() => File.Move(old, to, true));
        else
        {
            State now = Now;
            await Task.Run(() => WriteTo(now, First, to));
            (_saved, Trouble) = (now, null);
        }
        Copy = to;
        Told?.Invoke();
    }

    public void Dispose()
    {
        foreach (Pdf pdf in _states.SelectMany(s => s.Sheets).Select(s => s.Source).Append(First).Distinct()) pdf.Dispose();
    }
}
