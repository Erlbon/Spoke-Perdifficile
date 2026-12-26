// Licensed under the Apache License 2.0.
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Perdifficile;

/// <summary>What a page looks like: PDFium's picture of it, and the marks on it drawn as they are saved.</summary>
internal static class Paper
{
    public static readonly Brush Ink = Brushes.Black;

    /// <summary>PDFium draws one page at a time, so what is no longer looked for is left out before it comes to it.</summary>
    private static readonly SemaphoreSlim One = new(1);

    public static async Task<BitmapSource?> Picture(Pdf pdf, int page, int width, int height, Func<bool> wanted)
    {
        await One.WaitAsync();
        try { return wanted() ? await Task.Run(() => pdf.Picture(page, width, height)) : null; }
        catch (Exception e) when (e is PdfException or ObjectDisposedException) { return null; }   // a damaged page stays white; a closed PDF is gone
        finally { One.Release(); }
    }

    public static void Draw(DrawingContext dc, Mark mark)
    {
        switch (mark.Kind)
        {
            case MarkKind.Text: Letters.For(mark.Text).Draw(dc, mark.Text, mark.Size, Ink); break;
            case MarkKind.Signature: dc.DrawImage(mark.Picture, new Rect(0, 0, mark.Width, mark.Height)); break;
            default:
                var pen = new Pen(Ink, mark.Width * Mark.StrokeShare) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
                foreach (Point[] stroke in Mark.Strokes(mark.Kind))
                    for (int n = 1; n < stroke.Length; n++)
                        dc.DrawLine(pen, new Point(stroke[n - 1].X * mark.Width, stroke[n - 1].Y * mark.Height), new Point(stroke[n].X * mark.Width, stroke[n].Y * mark.Height));
                break;
        }
    }

    /// <summary>From places on the page as the PDF shows it to places on the page as the user has turned it.</summary>
    public static Matrix Turned(Sheet sheet)
    {
        Matrix m = Matrix.Identity;
        m.Rotate(90 * sheet.Turn);
        Rect r = Rect.Transform(new Rect(sheet.Flat), m);
        m.Translate(-r.X, -r.Y);
        return m;
    }
}

/// <summary>A small page in the strip.</summary>
internal sealed class SmallPage : FrameworkElement
{
    public static readonly DependencyProperty SheetProperty = DependencyProperty.Register(nameof(Sheet), typeof(Sheet), typeof(SmallPage),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsRender, (o, _) => ((SmallPage)o).Look()));

    /// <summary>Counts up when a form is filled in, since PDFium draws that.</summary>
    public static readonly DependencyProperty InkProperty = DependencyProperty.Register(nameof(Ink), typeof(int), typeof(SmallPage), new PropertyMetadata(0, (o, _) => ((SmallPage)o).Look()));

    private const double Widest = 104, Tallest = 146;
    private ImageSource? _picture;
    private object? _asked;

    public Sheet? Sheet { get => (Sheet?)GetValue(SheetProperty); set => SetValue(SheetProperty, value); }
    public int Ink { get => (int)GetValue(InkProperty); set => SetValue(InkProperty, value); }

    private double Zoom => Math.Min(Widest / Sheet!.Shown.Width, Tallest / Sheet.Shown.Height);

    protected override Size MeasureOverride(Size availableSize) => Sheet is null ? default : new Size(Sheet.Shown.Width * Zoom, Sheet.Shown.Height * Zoom);

    private async void Look()
    {
        if (Sheet is not { } sheet) return;
        object asked = _asked = new();
        double fine = Zoom * VisualTreeHelper.GetDpi(this).DpiScaleX;
        BitmapSource? made = await Paper.Picture(sheet.Source, sheet.Page, Math.Max(1, (int)(sheet.Flat.Width * fine)), Math.Max(1, (int)(sheet.Flat.Height * fine)), () => _asked == asked);
        if (_asked != asked || made is null) return;
        _picture = made;
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        if (Sheet is not { } sheet) return;
        dc.DrawRectangle(Brushes.White, null, new Rect(RenderSize));
        dc.PushTransform(new ScaleTransform(Zoom, Zoom));
        dc.PushTransform(new MatrixTransform(Paper.Turned(sheet)));
        if (_picture is not null) dc.DrawImage(_picture, new Rect(sheet.Flat));
        foreach (Mark mark in sheet.Marks)
        {
            dc.PushTransform(new MatrixTransform(mark.Place));
            Paper.Draw(dc, mark);
            dc.Pop();
        }
    }
}

/// <summary>A mark on the large page, which can be moved with the mouse or the arrow keys, made larger or smaller, and taken away.</summary>
internal sealed class MarkView : FrameworkElement
{
    private const double Grip = 9, Edge = 5;
    private readonly PageView _page;
    private Point? _from;
    private bool _sizing;
    private Mark _shown;

    public Mark Mark { get; private set; }

    public MarkView(PageView page, Mark mark)
    {
        (_page, Mark, _shown) = (page, mark, mark);
        Focusable = true;
        FocusVisualStyle = null;
        Show(mark);
        AutomationProperties.SetName(this, mark.Kind switch
        {
            MarkKind.Text => $"Text: {mark.Text}", MarkKind.Signature => "Your signature", MarkKind.Tick => "Tick", _ => "Cross",
        });
        AutomationProperties.SetHelpText(this, "Move it with the arrow keys. Delete takes it away.");
        ToolTip = mark.Kind == MarkKind.Text ? "Drag to move. Double-click to change the words." : "Drag to move. Drag the corner to change the size.";
        ToolTipService.SetInitialShowDelay(this, 900);
        GotKeyboardFocus += (_, _) => { _page.Desk.Picked = this; InvalidateVisual(); };
        LostKeyboardFocus += (_, _) => InvalidateVisual();
    }

    private bool Picked => _page.Desk.Picked == this;

    public void Refresh() => InvalidateVisual();

    private void Show(Mark mark)
    {
        _shown = mark;
        (Width, Height) = (mark.Width, mark.Height);
        RenderTransform = new MatrixTransform(mark.Place);
        InvalidateVisual();
    }

    private double Unit => 1 / _page.Zoom;   // one unit of the screen, in points

    /// <summary>The picked mark's frame, a little outside it so that a small tick can still be seen.</summary>
    private Rect Frame => new(-Edge * Unit, -Edge * Unit, Width + 2 * Edge * Unit, Height + 2 * Edge * Unit);

    private Rect GripBox => new(Frame.Right - Grip * Unit / 2, Frame.Bottom - Grip * Unit / 2, Grip * Unit, Grip * Unit);

    protected override void OnRender(DrawingContext dc)
    {
        dc.DrawRectangle(Brushes.Transparent, null, Frame);
        Paper.Draw(dc, _shown);
        if (!Picked) return;
        var line = (Brush)FindResource("PageAccent");
        dc.DrawRectangle(null, new Pen(line, 1.2 * Unit) { DashStyle = new DashStyle([4, 3], 0) }, Frame);
        if (Mark.Kind != MarkKind.Text) dc.DrawRectangle(Brushes.White, new Pen(line, 1.4 * Unit), GripBox);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        Rect grip = GripBox;
        grip.Inflate(3 * Unit, 3 * Unit);
        if (_from is not { } from)
        {
            Cursor = Mark.Kind != MarkKind.Text && Picked && grip.Contains(e.GetPosition(this)) ? Cursors.SizeNWSE : Cursors.SizeAll;
            return;
        }
        Vector by = _page.FlatPlace(e) - from;
        if (_sizing)
        {
            Matrix back = Mark.Place;
            back.Invert();
            Vector local = back.Transform(by);
            double scale = Math.Max(Math.Max((Mark.Width + local.X) / Mark.Width, (Mark.Height + local.Y) / Mark.Height), 6 / Math.Min(Mark.Width, Mark.Height));
            Show(Mark with { Width = Mark.Width * scale, Height = Mark.Height * scale });
        }
        else Show(_page.Kept(Mark with { X = Mark.X + by.X, Y = Mark.Y + by.Y }));
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        e.Handled = true;
        if (e.ClickCount == 2 && Mark.Kind == MarkKind.Text) { _page.Write(Mark, false); return; }
        Rect grip = GripBox;
        grip.Inflate(3 * Unit, 3 * Unit);
        _sizing = Mark.Kind != MarkKind.Text && Picked && grip.Contains(e.GetPosition(this));
        Focus();
        _from = _page.FlatPlace(e);
        CaptureMouse();
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        if (_from is null) return;
        _from = null;
        ReleaseMouseCapture();
        if (_shown != Mark) _page.Replace(_shown);
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        // Taken away in the middle of a drag, for example by Alt+Tab: it goes back to where it was.
        if (_from is null) return;
        _from = null;
        Show(Mark);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        double step = Keyboard.Modifiers == ModifierKeys.Shift ? 10 : 1;
        Vector? by = e.Key switch { Key.Left => new(-step, 0), Key.Right => new(step, 0), Key.Up => new(0, -step), Key.Down => new(0, step), _ => null };
        if (by is { } move)
        {
            // Up is up on the page as the user sees it.
            Matrix turn = Matrix.Identity;
            turn.Rotate(-90 * _page.Sheet.Turn);
            move = turn.Transform(move);
            _page.Replace(_page.Kept(Mark with { X = Mark.X + move.X, Y = Mark.Y + move.Y }));
        }
        else if (e.Key is Key.Delete or Key.Back) _page.TakeAway(Mark);
        else if (e.Key is Key.Enter or Key.F2 && Mark.Kind == MarkKind.Text) _page.Write(Mark, false);
        else if (e.Key == Key.Escape) { _page.Desk.Picked = null; _page.Desk.Focus(); }
        else return;
        e.Handled = true;
    }

    protected override System.Windows.Automation.Peers.AutomationPeer OnCreateAutomationPeer() => new Peer(this);

    private sealed class Peer(MarkView owner) : System.Windows.Automation.Peers.FrameworkElementAutomationPeer(owner)
    {
        protected override string GetClassNameCore() => "Mark";
        protected override System.Windows.Automation.Peers.AutomationControlType GetAutomationControlTypeCore() => System.Windows.Automation.Peers.AutomationControlType.Thumb;
    }
}

/// <summary>The places that are found or marked, over the page's picture.</summary>
internal sealed class Highlights : FrameworkElement
{
    private IReadOnlyList<Rect[]> _found = [];
    private Rect[] _picked = [];
    private int _at = -1;

    public Highlights() => IsHitTestVisible = false;

    public void Show(IReadOnlyList<Rect[]> found, int at)
    {
        (_found, _at) = (found, at);
        InvalidateVisual();
    }

    public void Pick(Rect[] boxes)
    {
        _picked = boxes;
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        for (int n = 0; n < _found.Count; n++)
            foreach (Rect box in _found[n]) dc.DrawRectangle((Brush)FindResource(n == _at ? "PageFoundNow" : "PageFound"), null, box);
        foreach (Rect box in _picked) dc.DrawRectangle((Brush)FindResource("PagePicked"), null, box);
    }
}
