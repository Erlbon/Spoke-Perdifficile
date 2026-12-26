// Licensed under the Apache License 2.0.
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Perdifficile;

internal enum Tool { Read, Pages, Fill, Sign, Scan }

/// <summary>The large pages under each other. Only the pages near the part that is seen are there, so a long PDF costs no more than a short one.</summary>
internal sealed class Desk : ScrollViewer
{
    private const double Gap = 16, Edge = 22, TrueSize = 96.0 / 72, WidestFit = 1.5, Least = 0.2, Most = 8;

    private readonly Canvas _pages = new();
    private readonly Dictionary<Guid, PageView> _views = [];
    private List<(Sheet Sheet, Rect Box)> _places = [];
    private State? _state;
    private double? _zoom;   // none: as wide as there is room for
    private int _ink;
    private Guid _current;
    private MarkView? _picked;
    private Tool _tool;
    private MarkKind? _putting;
    private IReadOnlyDictionary<Guid, List<Rect[]>> _found = new Dictionary<Guid, List<Rect[]>>();
    private (Guid Page, int At) _foundAt;

    public event Action<Sheet>? Changed;
    public event Action<Sheet, Field, string>? FilledIn;
    public event Action? CurrentChanged, PickedChanged, ZoomChanged;

    public Desk()
    {
        Content = _pages;
        Focusable = true;
        FocusVisualStyle = null;
        HorizontalScrollBarVisibility = ScrollBarVisibility.Auto;
        VerticalScrollBarVisibility = ScrollBarVisibility.Visible;   // no jump in the size when it comes and goes
        UseLayoutRounding = true;
        ScrollChanged += (_, e) =>
        {
            if (e.ViewportWidthChange != 0 && _zoom is null) Place(); else Fill();
            if (e.VerticalChange != 0) FindCurrent();
        };
    }

    public bool MayChange { get; set; } = true;

    /// <summary>The words the user has marked with the mouse.</summary>
    public string PickedWords { get; set; } = "";

    /// <summary>The marks can be moved.</summary>
    public bool Marking => Tool is Tool.Fill or Tool.Sign && MayChange;

    public Tool Tool
    {
        get => _tool;
        set
        {
            if (value == _tool) return;
            (_tool, _putting) = (value, null);
            PickedWords = "";
            Picked = null;
            foreach (PageView view in _views.Values) { view.Lay(); ShowFound(view); }
        }
    }

    /// <summary>What a click on a page puts there.</summary>
    public MarkKind? Putting
    {
        get => _putting;
        set
        {
            _putting = value;
            foreach (PageView view in _views.Values) view.Lay();
        }
    }

    public MarkView? Picked
    {
        get => _picked;
        set
        {
            if (value == _picked) return;
            MarkView? old = _picked;
            _picked = value;
            old?.Refresh();
            value?.Refresh();
            PickedChanged?.Invoke();
        }
    }

    public Guid Current
    {
        get => _current;
        set
        {
            if (value == _current) return;
            _current = value;
            CurrentChanged?.Invoke();
        }
    }

    public PageView? CurrentView => _views.GetValueOrDefault(_current);

    public int NumberOf(Sheet sheet) => _state!.Sheets.FindIndex(s => s.Id == sheet.Id) + 1;

    public void Change(Sheet sheet) => Changed?.Invoke(sheet);

    public void FillIn(Sheet sheet, Field field, string value) => FilledIn?.Invoke(sheet, field, value);

    // ---------- where the pages lie ----------

    public void Show(State? state)
    {
        if (state is not null && _state is not null && !ReferenceEquals(state.Form, _state.Form)) _ink++;
        _state = state;
        foreach (Guid gone in _views.Keys.Where(id => state?.Sheets.Any(s => s.Id == id) != true).ToList()) Remove(gone);
        Place();
        if (state is null) return;
        if (!state.Sheets.Any(s => s.Id == _current)) FindCurrent();
        CurrentChanged?.Invoke();
    }

    /// <summary>Another document: nothing of the old one stays.</summary>
    public void Clear()
    {
        Picked = null;
        PickedWords = "";
        _found = new Dictionary<Guid, List<Rect[]>>();
        Show(null);
        _current = default;
        ScrollToTop();
    }

    private double Fit => _state is null ? TrueSize
        : Math.Min(TrueSize * WidestFit, Math.Max(80, ViewportWidth - 2 * Edge) / _state.Sheets.Max(s => s.Shown.Width));

    public double Zoom => _zoom ?? Fit;

    public int Percent => (int)Math.Round(100 * Zoom / TrueSize);

    /// <summary>Makes the pages a step larger or smaller. None goes back to as wide as there is room for.</summary>
    public void ZoomBy(double? step, Point? around = null)
    {
        double old = Zoom;
        _zoom = step is { } by ? Math.Clamp(old * by, Least * TrueSize, Most * TrueSize) : null;
        Point at = around ?? new Point(ViewportWidth / 2, ViewportHeight / 2);
        double x = HorizontalOffset + at.X, y = VerticalOffset + at.Y, grown = Zoom / old;
        Place();
        UpdateLayout();
        ScrollToHorizontalOffset(x * grown - at.X);
        ScrollToVerticalOffset(y * grown - at.Y);
    }

    public void ZoomToPage()
    {
        if (_state?.Sheets.Find(s => s.Id == _current) is not { } sheet) return;
        _zoom = Math.Min((ViewportHeight - 2 * Gap) / sheet.Shown.Height, (ViewportWidth - 2 * Edge) / sheet.Shown.Width);
        Place();
        UpdateLayout();
        GoTo(sheet.Id);
    }

    private void Place()
    {
        _places = [];
        double dpi = VisualTreeHelper.GetDpi(this).DpiScaleX, zoom = Zoom, y = Gap;
        // On whole dots of the screen, or every letter is blurred.
        double Dots(double units) => Math.Round(units * dpi) / dpi;
        if (_state is not null)
        {
            double widest = Math.Max(ViewportWidth, _state.Sheets.Max(s => s.Shown.Width) * zoom + 2 * Edge);
            foreach (Sheet sheet in _state.Sheets)
            {
                double w = Dots(sheet.Shown.Width * zoom), h = Dots(sheet.Shown.Height * zoom);
                _places.Add((sheet, new Rect(Dots((widest - w) / 2), y, w, h)));
                y = Dots(y + h + Gap);
            }
            _pages.Width = widest;
        }
        _pages.Height = y;
        Fill();
        ZoomChanged?.Invoke();
    }

    private void Fill()
    {
        double near = Math.Max(400, ViewportHeight);
        foreach ((Sheet sheet, Rect box) in _places)
        {
            bool seen = box.Bottom > VerticalOffset - near && box.Top < VerticalOffset + ViewportHeight + near;
            bool there = _views.TryGetValue(sheet.Id, out PageView? view);
            // The page the user is typing on stays, however far away it is scrolled.
            if (!seen && !(there && view!.IsKeyboardFocusWithin)) { if (there) Remove(sheet.Id); continue; }
            if (view is null)
            {
                _views[sheet.Id] = view = new PageView(this, sheet);
                _pages.Children.Add(view);
                ShowFound(view);
            }
            Canvas.SetLeft(view, box.X);
            Canvas.SetTop(view, box.Y);
            view.Show(sheet, box.Size, _ink);
        }
    }

    private void Remove(Guid id)
    {
        if (!_views.Remove(id, out PageView? view)) return;
        if (Picked is { } picked && view.IsAncestorOf(picked)) Picked = null;
        _pages.Children.Remove(view);
    }

    private void FindCurrent()
    {
        if (_places.Count == 0) return;
        // The page that lies across a line a third down is the one that is read; at the very end it is the last.
        double line = VerticalOffset + ViewportHeight / 3;
        Current = VerticalOffset >= ScrollableHeight - 1 && ScrollableHeight > 0 ? _places[^1].Sheet.Id
            : (_places.FirstOrDefault(p => p.Box.Bottom + Gap > line).Sheet ?? _places[^1].Sheet).Id;
    }

    public void GoTo(Guid page)
    {
        int n = _places.FindIndex(p => p.Sheet.Id == page);
        if (n < 0) return;
        ScrollToVerticalOffset(_places[n].Box.Y - Gap / 2);
        UpdateLayout();
        Current = page;
    }

    public void Step(int by)
    {
        int n = _places.FindIndex(p => p.Sheet.Id == _current);
        if (_places.Count > 0) GoTo(_places[Math.Clamp(n + by, 0, _places.Count - 1)].Sheet.Id);
    }

    // ---------- what is found ----------

    public void ShowFound(IReadOnlyDictionary<Guid, List<Rect[]>> found, Guid page, int at)
    {
        (_found, _foundAt) = (found, (page, at));
        foreach (PageView view in _views.Values) ShowFound(view);
        int n = _places.FindIndex(p => p.Sheet.Id == page);
        if (n < 0 || !found.TryGetValue(page, out List<Rect[]>? here) || here[at].Length == 0) return;
        Rect box = Rect.Transform(here[at][0], Paper.Turned(_places[n].Sheet));
        double zoom = _places[n].Box.Width / _places[n].Sheet.Shown.Width, top = _places[n].Box.Y + box.Y * zoom, left = _places[n].Box.X + box.X * zoom;
        if (top < VerticalOffset + 40 || top > VerticalOffset + ViewportHeight - 60) ScrollToVerticalOffset(top - ViewportHeight / 3);
        if (left < HorizontalOffset || left + box.Width * zoom > HorizontalOffset + ViewportWidth) ScrollToHorizontalOffset(left - ViewportWidth / 3);
    }

    private void ShowFound(PageView view) =>
        view.ShowFound(Tool == Tool.Read && _found.TryGetValue(view.Sheet.Id, out List<Rect[]>? here) ? here : [], _foundAt.Page == view.Sheet.Id ? _foundAt.At : -1);

    // ---------- the wheel and the keys ----------

    protected override void OnPreviewMouseWheel(MouseWheelEventArgs e)
    {
        if (Keyboard.Modifiers != ModifierKeys.Control) { base.OnPreviewMouseWheel(e); return; }
        ZoomBy(e.Delta > 0 ? 1.15 : 1 / 1.15, e.GetPosition(this));
        e.Handled = true;
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.PageDown when Keyboard.Modifiers == ModifierKeys.Control: Step(1); break;
            case Key.PageUp when Keyboard.Modifiers == ModifierKeys.Control: Step(-1); break;
            case Key.Home: ScrollToTop(); break;
            case Key.End: ScrollToBottom(); break;
            case Key.Space: PageDown(); break;
            default: base.OnKeyDown(e); return;
        }
        e.Handled = true;
    }

    public void FinishWriting()
    {
        foreach (PageView view in _views.Values.ToList()) view.FinishWriting();
        // A form's box tells what is in it when it is left.
        if (_views.Values.Any(v => v.IsKeyboardFocusWithin)) Focus();
    }

    public void PickNoWords()
    {
        PickedWords = "";
        foreach (PageView view in _views.Values) view.PickNone();
    }
}
