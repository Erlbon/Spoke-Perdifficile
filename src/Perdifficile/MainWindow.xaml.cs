// Licensed under the Apache License 2.0.
// Perdifficile's window: all the pages on the left, the page that is read in the middle, the tool on the right. This half opens, saves,
// prints, and reads; the tools that change something are in MainWindow.Tools.cs.

using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Printing;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;
using Microsoft.Win32;

namespace Perdifficile;

internal sealed partial class MainWindow : Window
{
    private readonly DispatcherTimer _findSoon = new() { Interval = TimeSpan.FromMilliseconds(250) };
    private Work? _work;
    private string? _locked;       // a file that waits for its password
    private bool _signatureTold;   // the user knows that a change breaks the digital signature
    private bool _done, _leaving;
    private List<(Guid Page, int At)> _hits = [];
    private int _hit;

    public MainWindow(string? file)
    {
        InitializeComponent();
        WindowIcon.Follow(this);
        Logo.Source = WindowIcon.Picture(!Perdifficile.Look.Palette.Dark, 24);
        Strip.ItemsSource = _strip;
        Desk.CurrentChanged += ShowCurrent;
        Desk.ZoomChanged += () => ZoomText.Text = $"{Desk.Percent}%";
        Desk.PickedChanged += ShowPutHint;
        Desk.Changed += sheet => Do(_work!.Now.With(sheet));
        Desk.FilledIn += (sheet, field, value) => Do(_work!.Now.FilledIn(sheet.Source, field, value));
        _findSoon.Tick += (_, _) => { _findSoon.Stop(); Find(); };
        StateChanged += (_, _) =>
        {
            // A maximized window reaches past the screen by the width of its frame.
            All.Margin = new Thickness(WindowState == WindowState.Maximized ? 15 : 8);
            MaxButton.ToolTip = WindowState == WindowState.Maximized ? "Restore" : "Maximize";
        };
        // Windows shuts down and gives a program a few seconds: enough for the last change, not for questions.
        Application.Current.SessionEnding += (_, _) => { Desk.FinishWriting(); _work?.SaveAtOnce(); _done = true; };
        ShowWork();
        Loaded += async (_, _) => { if (file is not null) await OpenFile(file); };
    }

    private IntPtr Handle => new WindowInteropHelper(this).Handle;

    // ---------- opening ----------

    private async void OnOpen(object sender, RoutedEventArgs e) => await AskAndOpen();

    private async Task AskAndOpen()
    {
        var ask = new OpenFileDialog { Title = "Open a PDF", Filter = $"PDF|*.pdf|Pictures|{string.Join(';', Files.Pictures.Select(p => "*" + p))}|All files|*.*" };
        if (ask.ShowDialog(this) == true) await OpenFile(ask.FileName);
    }

    /// <summary>Opens a file in place of the one that is open. What was changed in that one is saved first.</summary>
    internal async Task OpenFile(string file, string? password = null)
    {
        if (!await Leave()) return;
        ShowNotice(null);
        try
        {
            Pdf pdf = await Task.Run(() => Files.Open(file, password));
            _locked = null;
            Begin(new Work(pdf, Path.GetFullPath(file)));
        }
        catch (PdfException e) when (e.Password)
        {
            Begin(null);
            (_locked, EmptyText.Text) = (file, $"{Path.GetFileName(file)} is locked");
            EmptyMore.Text = password is null ? "Type its password to open it." : "That was not the password. Try again.";
            (EmptyButtons.Visibility, PasswordRow.Visibility) = (Visibility.Collapsed, Visibility.Visible);
            PasswordBox.Clear();
            PasswordBox.Focus();
        }
        catch (Exception e) when (e is PdfException or IOException or UnauthorizedAccessException)
        {
            Begin(null);
            ShowNotice($"{Path.GetFileName(file)} did not open. {e.Message}", ("OK", () => { }));
        }
    }

    private async void OnPassword(object sender, RoutedEventArgs e)
    {
        if (_locked is { } file) await OpenFile(file, PasswordBox.Password);
    }

    private void OnPasswordKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) OnPassword(sender, e);
    }

    /// <summary>Shows another document, or none.</summary>
    private void Begin(Work? work)
    {
        _work?.Dispose();
        _work = work;
        (_signatureTold, _pending) = (false, null);
        _strip.Clear();
        Desk.Clear();
        FindBox.Clear();
        if (work is not null) work.Told += ShowSaved;
        ShowWork();
        if (work is null) return;
        Desk.Current = work.Now.Sheets[0].Id;
        Desk.Focus();
        Tell(work);
    }

    /// <summary>What the user must know about a PDF before doing anything with it.</summary>
    private void Tell(Work work)
    {
        Pdf pdf = work.First;
        if (pdf.AdobeForm) ShowNotice("This form is made for Adobe's own programs, and Perdifficile cannot show or fill it in. Adobe Reader can.", ("OK", () => { }));
        else if (!pdf.MayChange)
            ShowNotice($"Its maker has locked this PDF. You can read it{(pdf.MayFill ? ", fill it in" : "")}{(pdf.MayPrint ? " and print it" : "")}, but not change its pages{(pdf.MayPrint ? "" : " or print it")}.", ("OK", () => { }));
        else if (pdf.DigitallySigned)
            ShowNotice("This PDF has a digital signature. Perdifficile does not check whether it is valid.", ("OK", () => { }));
    }

    protected override void OnDragOver(DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    protected override async void OnDrop(DragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is not string[] files || files.Length == 0) return;
        e.Handled = true;
        // On the pages to the left, or with the tool for pages, files are added; anywhere else the file is opened.
        if (_work is not null && (StripPane.IsMouseOver || StripPane.IsAncestorOf((DependencyObject)e.OriginalSource) || Desk.Tool == Tool.Pages)) await Add(files);
        else
        {
            await OpenFile(files[0]);
            if (_work is not null && files.Length > 1) await Add(files.Skip(1));
        }
    }

    // ---------- changing and saving ----------

    private State? _pending;

    /// <summary>Every change goes through here. The first one to a PDF with a digital signature waits for the user's word.</summary>
    private void Do(State next)
    {
        if (_work is not { } work) return;
        if (work.First.DigitallySigned && !_signatureTold)
        {
            _pending = next;
            ShowNotice("This PDF has a digital signature, and a change breaks it. The original keeps it; your copy will not.",
                ("Change my copy", () => { _signatureTold = true; if (_pending is { } waited) Do(waited); _pending = null; }),
                ("Leave it as it is", () => { _pending = null; Desk.Show(work.Now); foreach (StripItem item in _strip) item.Ink++; Desk.CurrentView?.Lay(); }));
            return;
        }
        work.Change(next);
        ShowWork();
    }

    private void OnUndo(object sender, RoutedEventArgs e) => Undo();

    private void Undo()
    {
        Desk.FinishWriting();
        if (_work?.CanUndo != true) return;
        _work.Undo();
        Desk.Picked = null;
        ShowWork();
    }

    private void Redo()
    {
        Desk.FinishWriting();
        if (_work?.CanRedo != true) return;
        _work.Redo();
        Desk.Picked = null;
        ShowWork();
    }

    /// <summary>Brings the whole window in line with the document.</summary>
    private void ShowWork()
    {
        bool there = _work is not null;
        foreach (UIElement part in new UIElement[] { StripPane, Desk }) part.Visibility = there ? Visibility.Visible : Visibility.Collapsed;
        ToolPane.Visibility = there || Desk.Tool == Tool.Scan ? Visibility.Visible : Visibility.Collapsed;
        Empty.Visibility = there ? Visibility.Collapsed : Visibility.Visible;
        if (!there)
        {
            (EmptyText.Text, EmptyMore.Text) = ("Drop a PDF here", "Read it, sort its pages, fill it in, sign it. The original is never changed.");
            (EmptyButtons.Visibility, PasswordRow.Visibility) = (Visibility.Visible, Visibility.Collapsed);
        }

        bool change = _work?.First.MayChange == true;
        Desk.MayChange = change;
        ReadTool.IsEnabled = there;
        PagesTool.IsEnabled = SignTool.IsEnabled = change;
        FillTool.IsEnabled = there && _work!.First.MayFill;
        PagesTool.ToolTip = SignTool.ToolTip = there && !change ? "Its maker has locked this PDF against changes" : null;
        PrintButton.IsEnabled = there && _work!.First.MayPrint;
        UndoButton.IsEnabled = _work?.CanUndo == true;
        if (there)
        {
            ShowStrip(_work!.Now);
            Desk.Show(_work.Now);
        }
        CopyHint.Text = _work?.First.MayCopy == false ? "Its maker has locked the words in this PDF, so they cannot be copied." : "Drag over words to mark them. Ctrl+C copies them.";
        ShowSaved();
        ShowCurrent();
        ShowTool();
    }

    private void ShowSaved()
    {
        NameText.Text = _work?.Name ?? "Perdifficile";
        Title = _work is null ? "Perdifficile" : $"{_work.Name} - Perdifficile";
        CopyRow.Visibility = _work?.Copy is null ? Visibility.Collapsed : Visibility.Visible;
        RecycleTick.Visibility = _work?.Original is null ? Visibility.Collapsed : Visibility.Visible;
        if (_work is not { } work) { SavedText.Text = ""; return; }
        string copy = Path.GetFileName(work.Copy) ?? "";
        bool elsewhere = work.Copy is not null && Path.GetDirectoryName(work.Copy) != Path.GetDirectoryName(work.Original);
        SavedText.Text = work.Trouble is not null ? "The last change is not saved."
            : work.Copy is null ? work.Changed || work.Original is null ? "Saving..." : "Nothing is changed."
            : $"Saved in {copy}{(elsewhere ? $", in {Path.GetFileName(Path.GetDirectoryName(work.Copy))}" : "")}.{(work.Original is null ? "" : " The original is unchanged.")}";
        SavedText.ToolTip = work.Copy;
        if (work.Trouble is { } trouble && !_leaving) ShowTrouble(trouble, []);
        else if (_troubled && work.Trouble is null) ShowNotice(null);
    }

    private bool _troubled;

    private void ShowTrouble(string trouble, (string, Action)[] more)
    {
        ShowNotice($"The last change is not saved. {trouble}", [("Try again", async () => await _work!.SaveNow()), ("Save it elsewhere...", async () => await Rename()), .. more]);
        _troubled = true;
    }

    /// <summary>One line above the page, with the way on as buttons. Any of them takes it away.</summary>
    private void ShowNotice(string? text, params (string Label, Action Do)[] ways)
    {
        _troubled = false;
        NoticeButtons.Children.Clear();
        Notice.Visibility = text is null ? Visibility.Collapsed : Visibility.Visible;
        NoticeText.Text = text ?? "";
        foreach ((string label, Action act) in ways)
        {
            var button = new Button { Style = (Style)FindResource(ways[0].Label == label ? "RodaButtonHot" : "RodaButton"), Content = label, Margin = new Thickness(8, 0, 0, 0) };
            button.Click += (_, _) => { ShowNotice(null); act(); };
            NoticeButtons.Children.Add(button);
        }
    }

    private async void OnRename(object sender, RoutedEventArgs e) => await Rename();

    private async Task Rename()
    {
        if (_work is not { } work) return;
        Desk.FinishWriting();
        var ask = new SaveFileDialog
        {
            Title = "Name your copy", Filter = "PDF|*.pdf", DefaultExt = ".pdf", FileName = work.Name + ".pdf",
            InitialDirectory = Path.GetDirectoryName(work.Copy ?? work.Original),
        };
        if (ask.ShowDialog(this) != true) return;
        try { await work.Rename(ask.FileName); }
        catch (Exception x) when (x is IOException or UnauthorizedAccessException or PdfException) { ShowNotice(x.Message, ("Pick another...", async () => await Rename()), ("Leave it", () => { })); }
    }

    private void OnFolder(object sender, RoutedEventArgs e)
    {
        if (_work?.Copy is { } copy) Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{copy}\"") { UseShellExecute = true });
    }

    /// <summary>Saves the last change, and puts the original in the Recycle Bin when that is ticked. False when the user has to decide something first.</summary>
    private async Task<bool> Leave()
    {
        Desk.FinishWriting();
        _scanning?.Cancel();
        if (_work is not { } work) return true;
        _leaving = true;
        await work.SaveNow();
        _leaving = false;
        if (!work.Safe)
        {
            ShowTrouble(work.Trouble ?? "", [("Close without it", () => { Begin(null); })]);
            return false;
        }
        if (RecycleTick.IsChecked == true && work is { Original: { } original, Copy: not null } && File.Exists(original)) Files.Recycle(original, Handle);
        return true;
    }

    protected override async void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        if (_done) return;
        e.Cancel = true;
        if (!await Leave()) return;
        _done = true;
        _work?.Dispose();
        _scanner?.Dispose();
        _ = Dispatcher.BeginInvoke(Close);
    }

    // ---------- printing ----------

    private async void OnPrint(object sender, RoutedEventArgs e) => await Print();

    private async Task Print()
    {
        if (_work is not { First.MayPrint: true } work) return;
        Desk.FinishWriting();
        var ask = new PrintDialog { UserPageRangeEnabled = true, MinPage = 1, MaxPage = (uint)work.Now.Sheets.Count };
        if (ask.ShowDialog() != true) return;
        State now = work.Now;
        if (ask.PageRangeSelection == PageRangeSelection.UserPages)
        {
            int from = Math.Clamp(ask.PageRange.PageFrom, 1, now.Sheets.Count), to = Math.Clamp(ask.PageRange.PageTo, from, now.Sheets.Count);
            now = now with { Sheets = now.Sheets.GetRange(from - 1, to - from + 1) };
        }
        PrintCapabilities can = ask.PrintQueue.GetPrintCapabilities(ask.PrintTicket);
        var paper = new Size(ask.PrintableAreaWidth, ask.PrintableAreaHeight);
        Rect reach = can.PageImageableArea is { } area ? new(area.OriginWidth, area.OriginHeight, area.ExtentWidth, area.ExtentHeight) : new(paper);
        try
        {
            using Pdf whole = await Task.Run(() =>
            {
                using var made = new MemoryStream();
                Binder.Bind(now, work.First, made);
                return new Pdf(made.ToArray(), work.Name);
            });
            ask.PrintDocument(new Printing(whole, paper, reach), work.Name);
        }
        catch (Exception x) when (x is PrintSystemException or PdfException) { ShowNotice($"It was not printed. {x.Message}", ("OK", () => { })); }
    }

    // ---------- reading ----------

    private void ShowCurrent()
    {
        if (_work is not { } work) { PageText.Text = ""; return; }
        int at = work.Now.Sheets.FindIndex(s => s.Id == Desk.Current);
        PageText.Text = at < 0 ? "" : $"Page {at + 1} of {work.Now.Sheets.Count}";
        FollowInStrip(at);
        if (Desk.Tool == Tool.Fill) Dispatcher.BeginInvoke(ShowForm, DispatcherPriority.Background);
        ShowPageButtons();
    }

    private void OnFindText(object sender, TextChangedEventArgs e)
    {
        _findSoon.Stop();
        _findSoon.Start();
    }

    private async void Find()
    {
        string what = FindBox.Text.Trim();
        const int Shortest = 2;
        if (_work is not { } work || what.Length < Shortest)
        {
            _hits = [];
            Desk.ShowFound(new Dictionary<Guid, List<Rect[]>>(), default, -1);
            (FoundText.Text, FoundSteps.Visibility) = ("Finds words on every page.", Visibility.Collapsed);
            return;
        }
        FoundText.Text = "Looking...";
        State now = work.Now;
        Dictionary<Guid, List<Rect[]>> found;
        try { found = await Task.Run(() => now.Sheets.ToDictionary(s => s.Id, s => FindOn(s, what))); }
        catch (ObjectDisposedException) { return; }
        if (work != _work || what != FindBox.Text.Trim()) return;
        _hits = [.. now.Sheets.SelectMany(s => found[s.Id].Select((_, n) => (s.Id, n)))];
        // From the page the user is on, not from the front.
        int current = now.Sheets.FindIndex(s => s.Id == Desk.Current);
        _hit = Math.Max(0, _hits.FindIndex(h => now.Sheets.FindIndex(s => s.Id == h.Page) >= current));
        _found = found;
        ShowHit();
    }

    private Dictionary<Guid, List<Rect[]>> _found = [];

    private static List<Rect[]> FindOn(Sheet sheet, string what)
    {
        try { return sheet.Source.Find(sheet.Page, what); }
        catch (PdfException) { return []; }   // a damaged page has no words
    }

    private void ShowHit()
    {
        FoundSteps.Visibility = _hits.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
        FoundText.Text = _hits.Count == 0 ? "Not found. In a scan, the words are only a picture." : _hits.Count == 1 ? "1 place." : $"{_hit + 1} of {_hits.Count} places.";
        Desk.ShowFound(_found, _hits.Count == 0 ? default : _hits[_hit].Page, _hits.Count == 0 ? -1 : _hits[_hit].At);
    }

    private void NextHit(int by)
    {
        if (_hits.Count == 0) return;
        _hit = (_hit + by + _hits.Count) % _hits.Count;
        ShowHit();
    }

    private void OnFindNext(object sender, RoutedEventArgs e) => NextHit(1);

    private void OnFindBack(object sender, RoutedEventArgs e) => NextHit(-1);

    private void OnFindKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) NextHit(Keyboard.Modifiers == ModifierKeys.Shift ? -1 : 1);
        else if (e.Key == Key.Escape) { FindBox.Clear(); Desk.Focus(); }
    }

    private void OnSmaller(object sender, RoutedEventArgs e) => Desk.ZoomBy(1 / 1.25);

    private void OnLarger(object sender, RoutedEventArgs e) => Desk.ZoomBy(1.25);

    private void OnFitWidth(object sender, RoutedEventArgs e) => Desk.ZoomBy(null);

    private void OnFitPage(object sender, RoutedEventArgs e) => Desk.ZoomToPage();

    // ---------- keys ----------

    protected override async void OnPreviewKeyDown(KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e);
        bool writing = Keyboard.FocusedElement is TextBox or System.Windows.Controls.PasswordBox;
        if (Keyboard.Modifiers != ModifierKeys.Control) return;
        switch (e.Key)
        {
            case Key.O: e.Handled = true; await AskAndOpen(); return;
            case Key.P: e.Handled = true; await Print(); return;
            case Key.Z when !writing: Undo(); break;
            case Key.Y when !writing: Redo(); break;
            case Key.F when _work is not null: ReadTool.IsChecked = true; FindBox.Focus(); FindBox.SelectAll(); break;
            case Key.C when !writing && Desk.PickedWords.Length > 0: Copy(Desk.PickedWords); break;
            case Key.A when !writing && Desk.Tool == Tool.Read && !Strip.IsKeyboardFocusWithin && _work?.First.MayCopy == true: Desk.PickNoWords(); Desk.CurrentView?.PickAll(); break;
            case Key.OemPlus or Key.Add: Desk.ZoomBy(1.25); break;
            case Key.OemMinus or Key.Subtract: Desk.ZoomBy(1 / 1.25); break;
            case Key.D0 or Key.NumPad0: Desk.ZoomBy(null); break;
            default: return;
        }
        e.Handled = true;
    }

    private static void Copy(string text)
    {
        // Another program may hold the clipboard for a moment.
        for (int tries = 0; ; tries++)
        {
            try { Clipboard.SetText(text); return; }
            catch (System.Runtime.InteropServices.COMException) when (tries < 5) { Thread.Sleep(40); }
        }
    }

    // ---------- the window ----------

    private void OnMinimize(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

    private void OnMaximize(object sender, RoutedEventArgs e) => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;

    private void OnClose(object sender, RoutedEventArgs e) => Close();

    private void OnAbout(object sender, RoutedEventArgs e) => AboutWindow.ShowFor(this);
}
