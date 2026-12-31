// Licensed under the Apache License 2.0.
// The other half of the window: sorting pages, filling in, signing and scanning.

using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;
using NAPS2.Scan;
using NAPS2.Scan.Exceptions;
using Roda.Common;

namespace Perdifficile;

/// <summary>A page in the strip.</summary>
internal sealed class StripItem(Sheet sheet, int number) : INotifyPropertyChanged
{
    private int _ink;

    public Sheet Sheet { get => sheet; set { if (value != sheet) { sheet = value; Tell(); } } }
    public int Number { get => number; set { if (value != number) { number = value; Tell(); Tell(nameof(Name)); } } }
    public int Ink { get => _ink; set { if (value != _ink) { _ink = value; Tell(); } } }
    public string Name => RodaLanguage.Text($"Page {number}");

    public event PropertyChangedEventHandler? PropertyChanged;

    private void Tell([CallerMemberName] string? what = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(what));
}

internal sealed partial class MainWindow
{
    private readonly ObservableCollection<StripItem> _strip = [];
    private object? _formShown;
    private bool _following;

    private void OnTool(object sender, RoutedEventArgs e)
    {
        if (!IsInitialized) return;
        Desk.FinishWriting();
        Desk.Tool = Enum.Parse<Tool>((string)((RadioButton)sender).Tag);
        ShowTool();
        ToolPane.Visibility = _work is not null || Desk.Tool == Tool.Scan ? Visibility.Visible : Visibility.Collapsed;
        if (Desk.Tool == Tool.Scan && _scanner is null) LookForScanners();
        if (Desk.Tool == Tool.Sign) ShowSignature();
        if (Desk.Tool == Tool.Fill) Dispatcher.BeginInvoke(ShowForm, DispatcherPriority.Background);
    }

    private void ShowTool()
    {
        foreach ((UIElement panel, Tool tool) in new (UIElement, Tool)[] { (ReadPanel, Tool.Read), (PagesPanel, Tool.Pages), (FillPanel, Tool.Fill), (SignPanel, Tool.Sign), (ScanPanel, Tool.Scan) })
            panel.Visibility = Desk.Tool == tool ? Visibility.Visible : Visibility.Collapsed;
        // A tool the PDF's maker has locked cannot stay picked when such a PDF is opened.
        if (_work is not null && (Desk.Tool is Tool.Pages or Tool.Sign && !_work.First.MayChange || Desk.Tool == Tool.Fill && !_work.First.MayFill)) ReadTool.IsChecked = true;
        PutRow.Visibility = Desk.MayChange ? Visibility.Visible : Visibility.Collapsed;
        foreach (var put in new[] { PutText, PutTick, PutCross }) put.IsChecked = Desk.Putting?.ToString() == (string)put.Tag;
        ShowPutHint();
        ShowScanChoices();
        ShowPageButtons();
        if (FindBox.Text.Length == 0) FoundText.Text = "Finds words on every page.";
    }

    // ---------- the strip of pages ----------

    private void ShowStrip(State state)
    {
        bool inked = !ReferenceEquals(_formShown, state.Form);
        _formShown = state.Form;
        for (int n = 0; n < state.Sheets.Count; n++)
        {
            Sheet sheet = state.Sheets[n];
            int at = n;
            while (at < _strip.Count && _strip[at].Sheet.Id != sheet.Id) at++;
            if (at == _strip.Count) _strip.Insert(n, new StripItem(sheet, n + 1));
            else if (at != n) _strip.Move(at, n);
            (_strip[n].Sheet, _strip[n].Number) = (sheet, n + 1);
            if (inked) _strip[n].Ink++;
        }
        while (_strip.Count > state.Sheets.Count) _strip.RemoveAt(_strip.Count - 1);
    }

    /// <summary>The strip shows the page that is read, unless the user has picked several.</summary>
    private void FollowInStrip(int at)
    {
        if (at < 0 || at >= _strip.Count || Strip.SelectedItems.Count > 1) return;
        _following = true;
        Strip.SelectedIndex = at;
        Strip.ScrollIntoView(_strip[at]);
        _following = false;
    }

    private void OnStripPicked(object sender, SelectionChangedEventArgs e)
    {
        ShowPageButtons();
        if (!_following && e.AddedItems.Count == 1 && _work is not null) Desk.GoTo(((StripItem)e.AddedItems[0]!).Sheet.Id);
    }

    private HashSet<Guid> PickedPages => Strip.SelectedItems.Count > 0 ? [.. Strip.SelectedItems.Cast<StripItem>().Select(i => i.Sheet.Id)] : [Desk.Current];

    private void OnStripKey(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Delete || Desk.Tool != Tool.Pages || !OutButton.IsEnabled) return;
        TakeOut();
        e.Handled = true;
    }

    // Dragging pages is done with the mouse alone, not as Windows' drag and drop: nothing can be dropped in the wrong program.

    private Point _down;
    private StripItem? _held;
    private bool _dragging;
    private int _gap;

    private void OnStripDown(object sender, MouseButtonEventArgs e)
    {
        _held = ItemUnder(e.OriginalSource);
        _down = e.GetPosition(Strip);
        // Several pages stay picked while they are dragged; a plain click picks one of them when the button comes up.
        if (_held is not null && Keyboard.Modifiers == ModifierKeys.None && Strip.SelectedItems.Count > 1 && Strip.SelectedItems.Contains(_held)) e.Handled = true;
    }

    private static StripItem? ItemUnder(object source)
    {
        for (var at = source as DependencyObject; at is not null and not ListBox; at = VisualTreeHelper.GetParent(at))
            if (at is ListBoxItem item) return item.DataContext as StripItem;
        return null;
    }

    private void OnStripMove(object sender, MouseEventArgs e)
    {
        if (_held is null || e.LeftButton != MouseButtonState.Pressed || _work?.First.MayChange != true) return;
        Point at = e.GetPosition(Strip);
        if (!_dragging)
        {
            if (Math.Abs(at.Y - _down.Y) < SystemParameters.MinimumVerticalDragDistance * 1.5 && Math.Abs(at.X - _down.X) < SystemParameters.MinimumHorizontalDragDistance * 1.5) return;
            _dragging = Strip.CaptureMouse();
            if (Desk.Tool != Tool.Pages) PagesTool.IsChecked = true;
        }
        e.Handled = true;
        const double NearTheEdge = 30;
        ScrollViewer? roll = Inside<ScrollViewer>(Strip);
        if (at.Y < NearTheEdge) roll?.ScrollToVerticalOffset(roll.VerticalOffset - 14);
        else if (at.Y > Strip.ActualHeight - NearTheEdge) roll?.ScrollToVerticalOffset(roll.VerticalOffset + 14);

        double line = 0;
        for (int n = 0; n < _strip.Count; n++)
        {
            if (Strip.ItemContainerGenerator.ContainerFromIndex(n) is not ListBoxItem item) continue;
            double top = item.TranslatePoint(default, Strip).Y;
            (_gap, line) = (n, top);
            if (at.Y < top + item.ActualHeight / 2) break;
            (_gap, line) = (n + 1, top + item.ActualHeight + item.Margin.Bottom);
        }
        GapLine.Margin = new Thickness(0, Math.Clamp(line - 5, 0, Strip.ActualHeight - 4), 12, 0);
        GapLine.Visibility = Visibility.Visible;
    }

    private static T? Inside<T>(DependencyObject from) where T : DependencyObject
    {
        for (int n = 0; n < VisualTreeHelper.GetChildrenCount(from); n++)
        {
            DependencyObject child = VisualTreeHelper.GetChild(from, n);
            if (child is T found || (found = Inside<T>(child)!) is not null) return found;
        }
        return null;
    }

    private void OnStripUp(object sender, MouseButtonEventArgs e)
    {
        if (_held is not { } held) return;
        bool dropped = _dragging;
        EndDrag();
        if (dropped)
        {
            e.Handled = true;
            HashSet<Guid> moving = Strip.SelectedItems.Contains(held) ? PickedPages : [held.Sheet.Id];
            Move(moving, _gap);
        }
        else if (Keyboard.Modifiers == ModifierKeys.None && Strip.SelectedItems.Count > 1 && Strip.SelectedItems.Contains(held)) Strip.SelectedItem = held;
    }

    private void OnStripLost(object sender, MouseEventArgs e)
    {
        if (_dragging && !Strip.IsMouseCaptured) EndDrag();
    }

    private void EndDrag()
    {
        (_held, _dragging) = (null, false);
        GapLine.Visibility = Visibility.Collapsed;
        if (Strip.IsMouseCaptured) Strip.ReleaseMouseCapture();
    }

    // ---------- sorting pages ----------

    private void ShowPageButtons()
    {
        int picked = Math.Max(1, Strip.SelectedItems.Count), all = _strip.Count;
        OutButton.Content = picked == 1 ? "Take out this page" : $"Take out these {picked} pages";
        AloneButton.Content = picked == 1 ? "Save this page alone..." : $"Save these {picked} pages alone...";
        OutButton.IsEnabled = picked < all;
        OutButton.ToolTip = picked < all ? null : "A PDF needs at least one page";
        if (_work is not { } work) return;
        HashSet<Guid> pages = PickedPages;
        List<int> at = [.. work.Now.Sheets.Select((s, n) => (s.Id, n)).Where(p => pages.Contains(p.Id)).Select(p => p.n)];
        UpButton.IsEnabled = at.Count > 0 && at[^1] >= at.Count;
        DownButton.IsEnabled = at.Count > 0 && at[0] < all - at.Count;
    }

    private void Move(HashSet<Guid> pages, int gap)
    {
        State now = _work!.Now, next = now.Moved(pages, gap);
        if (!next.Sheets.SequenceEqual(now.Sheets)) Do(next);
    }

    private void OnMoveUp(object sender, RoutedEventArgs e)
    {
        HashSet<Guid> pages = PickedPages;
        Move(pages, Math.Max(0, _work!.Now.Sheets.FindIndex(s => pages.Contains(s.Id)) - 1));
        Desk.GoTo(Desk.Current);
    }

    private void OnMoveDown(object sender, RoutedEventArgs e)
    {
        HashSet<Guid> pages = PickedPages;
        Move(pages, Math.Min(_strip.Count, _work!.Now.Sheets.FindLastIndex(s => pages.Contains(s.Id)) + 2));
        Desk.GoTo(Desk.Current);
    }

    private void OnTurnLeft(object sender, RoutedEventArgs e) => Do(_work!.Now.Turned(PickedPages, -1));

    private void OnTurnRight(object sender, RoutedEventArgs e) => Do(_work!.Now.Turned(PickedPages, 1));

    private void OnTakeOut(object sender, RoutedEventArgs e) => TakeOut();

    private void TakeOut()
    {
        HashSet<Guid> pages = PickedPages;
        State now = _work!.Now;
        int at = now.Sheets.FindIndex(s => pages.Contains(s.Id));
        State next = now.Without(pages);
        Do(next);
        if (ReferenceEquals(_work.Now, next)) Desk.GoTo(next.Sheets[Math.Min(at, next.Sheets.Count - 1)].Id);
    }

    private async void OnSaveAlone(object sender, RoutedEventArgs e)
    {
        Work work = _work!;
        HashSet<Guid> pages = PickedPages;
        State now = work.Now, part = now with { Sheets = now.Sheets.RemoveAll(s => !pages.Contains(s.Id)) };
        string numbers = string.Join(", ", now.Sheets.Select((s, n) => (s, n)).Where(p => pages.Contains(p.s.Id)).Select(p => p.n + 1));
        string near = work.Copy ?? work.Original!;
        var ask = new SaveFileDialog
        {
            Title = RodaLanguage.Text(part.Sheets.Count == 1 ? "Save this page alone" : "Save these pages alone"), Filter = "PDF|*.pdf", DefaultExt = ".pdf",
            InitialDirectory = Path.GetDirectoryName(near), FileName = $"{Work.Plain(work.Name)} - page{(part.Sheets.Count == 1 ? "" : "s")} {(numbers.Length < 30 ? numbers : "picked")}.pdf",
        };
        if (ask.ShowDialog(this) != true) return;
        string to = Path.GetFullPath(ask.FileName);
        if (new[] { work.Original, work.Copy }.Any(f => f is not null && string.Equals(Path.GetFullPath(f), to, StringComparison.OrdinalIgnoreCase)))
        {
            ShowNotice("That is the PDF you have open. Pick another name.", ("OK", () => { }));
            return;
        }
        try
        {
            await Task.Run(() => Work.WriteTo(part, work.First, to));
            ShowNotice($"Saved in {Path.GetFileName(to)}. Nothing was taken out of the PDF you have open.", ("OK", () => { }));
        }
        catch (Exception x) when (x is IOException or UnauthorizedAccessException or PdfException) { ShowNotice($"It was not saved. {x.Message}", ("OK", () => { })); }
    }

    private async void OnAdd(object sender, RoutedEventArgs e)
    {
        var ask = new OpenFileDialog { Title = RodaLanguage.Text("Add a PDF or a picture"), Multiselect = true, Filter = $"{RodaLanguage.Text("PDFs and pictures")}|*.pdf;{string.Join(';', Files.Pictures.Select(p => "*" + p))}|{RodaLanguage.Text("All files")}|*.*" };
        if (ask.ShowDialog(this) == true) await Add(ask.FileNames);
    }

    /// <summary>Puts all the pages of other files in after the page the user is on.</summary>
    internal async Task Add(IEnumerable<string> files)
    {
        Work work = _work!;
        if (!work.First.MayChange) return;
        var more = new List<Sheet>();
        var refused = new List<string>();
        foreach (string file in files)
        {
            try
            {
                Pdf pdf = await Task.Run(() => Files.Open(file));
                if (pdf.MayChange) { more.AddRange(State.Pages(pdf)); continue; }
                pdf.Dispose();
                refused.Add($"{Path.GetFileName(file)} is locked by its maker, so its pages cannot be put in another PDF.");
            }
            catch (PdfException x) when (x.Password) { refused.Add($"{Path.GetFileName(file)} is locked with a password. Open it alone first."); }
            catch (Exception x) when (x is PdfException or IOException or UnauthorizedAccessException) { refused.Add($"{Path.GetFileName(file)} was not added. {x.Message}"); }
        }
        if (work != _work) { foreach (Pdf late in more.Select(s => s.Source).Distinct()) late.Dispose(); return; }
        PutIn(more);
        if (refused.Count > 0) ShowNotice(string.Join(" ", refused), ("OK", () => { }));
    }

    private void PutIn(List<Sheet> more)
    {
        if (more.Count == 0) return;
        State now = _work!.Now;
        Strip.SelectedItems.Clear();
        Do(now.Plus(more, now.Sheets.FindIndex(s => s.Id == Desk.Current) + 1));
        Desk.GoTo(more[0].Id);
    }

    // ---------- filling in ----------

    private void ShowForm()
    {
        if (_work is null || Desk.Tool != Tool.Fill) return;
        int boxes = Desk.CurrentView?.BoxCount ?? 0;
        FormText.Text = boxes == 0 ? "This page has no form boxes. You can write anywhere on it with the buttons below."
            : $"{boxes} {(boxes == 1 ? "box" : "boxes")} on this page. Tab goes to the next one.";
    }

    private void OnPut(object sender, RoutedEventArgs e)
    {
        var put = (System.Windows.Controls.Primitives.ToggleButton)sender;
        Desk.Picked = null;
        Desk.Putting = put.IsChecked == true ? Enum.Parse<MarkKind>((string)put.Tag) : null;
        foreach (var other in new[] { PutText, PutTick, PutCross }) if (other != put) other.IsChecked = false;
        ShowPutHint();
    }

    private void ShowPutHint()
    {
        PutHint.Text = Desk.Picked is { } picked ? picked.Mark.Kind == MarkKind.Text ? "Drag it, or use the arrow keys. Enter changes the words. Delete takes it away." : "Drag it, or use the arrow keys. Delete takes it away."
            : Desk.Putting switch
            {
                MarkKind.Text => "Click on the page where it shall start.", MarkKind.Tick or MarkKind.Cross => "Click on the page, once for each.", _ => "For papers without form boxes.",
            };
    }

    // ---------- signing ----------

    private BitmapSource? _signature;

    private void ShowSignature(bool drawing = false)
    {
        _signature ??= Signature.Load();
        SignaturePicture.Source = _signature;
        bool have = _signature is not null && !drawing;
        (HaveSignature.Visibility, NewSignature.Visibility) = have ? (Visibility.Visible, Visibility.Collapsed) : (Visibility.Collapsed, Visibility.Visible);
        CancelDraw.Visibility = _signature is null ? Visibility.Collapsed : Visibility.Visible;
        if (have) return;
        Pad.Strokes.Clear();
        Pad.DefaultDrawingAttributes = new() { Color = Color.FromRgb(0x14, 0x1E, 0x46), Width = 2.2, Height = 2.2, FitToCurve = true };
        UseButton.IsEnabled = WipeButton.IsEnabled = false;
    }

    private void OnDrawNew(object sender, RoutedEventArgs e) => ShowSignature(true);

    private void OnCancelDraw(object sender, RoutedEventArgs e) => ShowSignature();

    private void OnStroke(object sender, InkCanvasStrokeCollectedEventArgs e) => UseButton.IsEnabled = WipeButton.IsEnabled = true;

    private void OnWipe(object sender, RoutedEventArgs e) => ShowSignature(true);

    private void OnUseDrawn(object sender, RoutedEventArgs e) => KeepSignature(Signature.FromStrokes(Pad.Strokes));

    private async void OnSignatureFile(object sender, RoutedEventArgs e)
    {
        var ask = new OpenFileDialog { Title = RodaLanguage.Text("A photo or a scan of your signature on white paper"), Filter = $"{RodaLanguage.Text("Pictures")}|{string.Join(';', Files.Pictures.Select(p => "*" + p))}" };
        if (ask.ShowDialog(this) != true) return;
        try
        {
            BitmapSource? ink = await Task.Run(() => Signature.FromPicture(Files.Picture(ask.FileName)));
            if (ink is null) ShowNotice("No signature was found in the picture. Write it with a dark pen on white paper, and let it fill most of the picture.", ("OK", () => { }));
            else KeepSignature(ink);
        }
        catch (Exception x) when (x is PdfException or IOException or UnauthorizedAccessException) { ShowNotice($"The picture did not open. {x.Message}", ("OK", () => { })); }
    }

    private void KeepSignature(BitmapSource picture)
    {
        _signature = picture;
        try { Signature.Keep(picture); }
        catch (Exception x) when (x is IOException or UnauthorizedAccessException) { ShowNotice($"You can use the signature now, but it could not be kept for the next time. {x.Message}", ("OK", () => { })); }
        ShowSignature();
    }

    private void OnForget(object sender, RoutedEventArgs e) => ShowNotice("Forget your signature? It cannot be brought back, but you can always draw a new one.",
        ("Forget it", () => { Signature.Forget(); _signature = null; ShowSignature(); }), ("Keep it", () => { }));

    private void OnSign(object sender, RoutedEventArgs e)
    {
        if (Desk.CurrentView is not { } page || _signature is not { } picture) return;
        const double Usual = 150, Tallest = 60;   // points: about 5 by 2 cm
        double scale = Math.Min(Usual / picture.PixelWidth, Tallest / picture.PixelHeight);
        Put(page, page.Upright(MarkKind.Signature, Middle(page, 0.6), new Size(picture.PixelWidth * scale, picture.PixelHeight * scale), picture: picture));
    }

    private void OnDate(object sender, RoutedEventArgs e)
    {
        if (Desk.CurrentView is not { } page) return;
        const double Size = 11;
        string today = DateTime.Today.ToString("d");
        // Beside the signature when there is one on the page.
        Mark? signature = page.Sheet.Marks.LastOrDefault(m => m.Kind == MarkKind.Signature);
        Mark date = page.Upright(MarkKind.Text, Middle(page, 0.7), Letters.For(today).Measure(today, Size), today, Size);
        if (signature is not null)
        {
            Mark At(double x, double y) => date with { X = signature.Place.Transform(new Point(x, y)).X, Y = signature.Place.Transform(new Point(x, y)).Y, Turn = signature.Turn };
            Mark beside = At(signature.Width + 12, signature.Height * 0.8 - date.Height);
            date = new Rect(page.Sheet.Flat).Contains(beside.Bounds) ? beside : page.Kept(At(0, signature.Height + 4));
        }
        Put(page, date);
    }

    /// <summary>A place in what is seen of the page: in the middle across, and some way down.</summary>
    private static Point Middle(PageView page, double down)
    {
        Rect seen = page.Seen();
        Matrix turn = Paper.Turned(page.Sheet), back = turn;
        back.Invert();
        Rect upright = Rect.Transform(seen, turn);
        return back.Transform(new Point(upright.X + upright.Width / 2, upright.Y + upright.Height * down));
    }

    /// <summary>Puts a mark on the page and picks it, so that the arrow keys move it at once.</summary>
    private void Put(PageView page, Mark mark)
    {
        Desk.Change(page.Sheet with { Marks = page.Sheet.Marks.Add(mark) });
        page.PickMark(mark.Id);
    }

    // ---------- scanning ----------

    private Scanner? _scanner;
    private ScanDevice? _device;
    private CancellationTokenSource? _looking, _scanning;

    private void OnStartScan(object sender, RoutedEventArgs e) => ScanTool.IsChecked = true;

    private void OnLookAgain(object sender, RoutedEventArgs e) => LookForScanners();

    private async void LookForScanners()
    {
        _looking?.Cancel();
        CancellationTokenSource round = _looking = new();
        if (_scanner is null)
        {
            _scanner = new Scanner();
            _scanner.Progress += (page, share) => Dispatcher.BeginInvoke(() => { if (_scanning is { IsCancellationRequested: false } && share > 0) ScanText.Text = $"Page {page}: {share:0%}"; });
        }
        _device = null;
        Scanners.Children.Clear();
        ScanText.Text = "";
        ShowScanChoices();
        LookingText.Text = "Looking for scanners...";
        try
        {
            await foreach (ScanDevice device in _scanner.Find(round.Token))
            {
                if (round != _looking) return;
                if (Scanners.Children.OfType<RadioButton>().Any(r => ((ScanDevice)r.Tag).Name == device.Name)) continue;
                var choice = new RadioButton { Style = (Style)FindResource("Choice"), GroupName = "Scanner", Tag = device, Margin = new Thickness(0, 0, 0, 2), Content = new TextBlock { Text = device.Name, TextTrimming = TextTrimming.CharacterEllipsis } };
                choice.Checked += (_, _) => PickScanner(device);
                Scanners.Children.Add(choice);
                if (_device is null) choice.IsChecked = true;
            }
        }
        catch (Exception x) when (x is ScanDriverException or OperationCanceledException) { }   // the ones that were found are there
        if (round != _looking) return;
        LookingText.Text = _device is null ? "No scanner was found. Is it switched on, and on the same network as this PC?" : "";
    }

    private async void PickScanner(ScanDevice device)
    {
        _device = device;
        ShowScanChoices();
        PaperSourceCaps? can = null;
        try { can = await _scanner!.Can(device, default); }
        catch (Exception x) when (x is ScanDriverException) { }   // it tells when it is asked to scan
        if (_device != device || can is null) return;
        FeederChoice.Visibility = can.SupportsFeeder ? Visibility.Visible : Visibility.Collapsed;
        BothChoice.Visibility = can.SupportsDuplex ? Visibility.Visible : Visibility.Collapsed;
        GlassChoice.Visibility = can.SupportsFlatbed ? Visibility.Visible : Visibility.Collapsed;
        if (!can.SupportsFlatbed) FeederChoice.IsChecked = true;
        else if (!can.SupportsFeeder) GlassChoice.IsChecked = true;
    }

    private void OnScanFrom(object sender, RoutedEventArgs e)
    {
        if (IsInitialized) ShowScanChoices();
    }

    private void ShowScanChoices()
    {
        ScanChoices.Visibility = _device is null ? Visibility.Collapsed : Visibility.Visible;
        IntoChoices.Visibility = _work is null ? Visibility.Collapsed : Visibility.Visible;
        IntoThis.IsEnabled = _work?.First.MayChange == true;
        if (_work is not null && !IntoThis.IsEnabled) IntoNew.IsChecked = true;
        ScanButton.Content = GlassChoice.IsChecked == true ? "Scan this page" : "Scan the stack";
        bool busy = _scanning is not null;
        ScanButton.IsEnabled = LookAgain.IsEnabled = Scanners.IsEnabled = !busy;
        StopButton.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnStopScan(object sender, RoutedEventArgs e)
    {
        _scanning?.Cancel();
        ScanText.Text = "Stopping...";
    }

    private async void OnScan(object sender, RoutedEventArgs e)
    {
        if (_device is not { } device) return;
        // A new PDF starts with the first page, so the one that is open is saved and left first.
        if (_work is not null && IntoNew.IsChecked == true && !await Leave()) return;
        bool fresh = _work is null || IntoNew.IsChecked == true;
        PaperSource from = GlassChoice.IsChecked == true ? PaperSource.Flatbed : BothChoice.IsChecked == true ? PaperSource.Duplex : PaperSource.Feeder;
        using var stop = new CancellationTokenSource();
        _scanning = stop;
        ScanText.Text = "Scanning...";
        ShowScanChoices();
        int pages = 0;
        string? wrong = null;
        try
        {
            await foreach (byte[] page in _scanner!.Scan(device, from, ColourChoice.IsChecked == true, stop.Token))
            {
                if (stop.IsCancellationRequested) break;   // some scanners finish the stack all the same
                var pdf = new Pdf(page, string.Create(CultureInfo.InvariantCulture, $"Scan {DateTime.Now:d MMM yyyy}"));
                pages++;
                if (fresh)
                {
                    fresh = false;
                    Begin(new Work(pdf, null));
                    IntoThis.IsChecked = true;   // the next page belongs with this one
                }
                else PutIn([.. State.Pages(pdf)]);
                ScanText.Text = "Scanning...";
            }
        }
        catch (ScanDriverException x) { wrong = Scanner.Reason(x); }
        catch (OperationCanceledException) { }
        _scanning = null;
        ScanText.Text = wrong is not null ? wrong : stop.IsCancellationRequested ? $"Stopped. {pages} {(pages == 1 ? "page" : "pages")} came in." : pages == 0 ? "Nothing was scanned."
            : from == PaperSource.Flatbed ? "Done. Put the next page on the glass, or go on to another tool." : $"Done. {pages} {(pages == 1 ? "page" : "pages")} came in.";
        ShowScanChoices();
    }
}
