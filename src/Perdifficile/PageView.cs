// Licensed under the Apache License 2.0.
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Perdifficile;

/// <summary>
/// One large page. Everything in it is laid out in points on the page as the PDF shows it, and the whole is then turned and made as large
/// as it is on the screen, so marks, form boxes and what is found need to know nothing of either.
/// </summary>
internal sealed class PageView : Grid
{
    /// <summary>A picture of more dots than this takes too long, and no eye sees the difference.</summary>
    private const double MostDots = 40e6;

    private readonly Grid _flat = new();
    private readonly Image _picture = new() { Stretch = Stretch.Fill };
    private readonly Highlights _light = new();
    private readonly Canvas _over = new() { Background = Brushes.Transparent };
    private readonly List<(Field Field, Control Box)> _boxes = [];
    private (Pdf, int, int Width, int Height, int Ink) _asked;
    private TextBox? _writing;
    private Point? _from;
    private bool _reading;
    private bool _setting, _laid;

    public Desk Desk { get; }
    public Sheet Sheet { get; private set; }
    public double Zoom { get; private set; } = 1;

    public PageView(Desk desk, Sheet sheet)
    {
        (Desk, Sheet) = (desk, sheet);
        HorizontalAlignment = HorizontalAlignment.Left;
        VerticalAlignment = VerticalAlignment.Top;
        Background = Brushes.White;
        RenderOptions.SetBitmapScalingMode(_picture, BitmapScalingMode.HighQuality);
        _flat.Children.Add(_picture);
        _flat.Children.Add(_light);
        _flat.Children.Add(_over);
        Children.Add(_flat);
    }

    // ---------- how it looks ----------

    /// <summary>Shows a page at a size. <paramref name="ink"/> counts up when a form is filled in.</summary>
    public void Show(Sheet sheet, Size size, int ink)
    {
        bool anew = sheet.Marks != Sheet.Marks || !_laid;
        Sheet = sheet;
        (Width, Height) = (size.Width, size.Height);
        (_flat.Width, _flat.Height) = (sheet.Flat.Width, sheet.Flat.Height);
        double across = size.Width / sheet.Shown.Width, down = size.Height / sheet.Shown.Height;
        if (sheet.Turn % 2 == 1) (across, down) = (down, across);
        bool resized = Math.Abs(Zoom - across) > 1e-6;
        Zoom = across;
        _flat.LayoutTransform = new TransformGroup { Children = { new ScaleTransform(across, down), new RotateTransform(90 * sheet.Turn) } };
        AutomationProperties.SetName(this, $"Page {Desk.NumberOf(sheet)}");

        double dpi = VisualTreeHelper.GetDpi(Desk).DpiScaleX, fine = Math.Min(1, Math.Sqrt(MostDots / Math.Max(1, size.Width * size.Height * dpi * dpi)));
        var asked = (sheet.Source, sheet.Page, (int)Math.Round(sheet.Flat.Width * across * dpi * fine), (int)Math.Round(sheet.Flat.Height * down * dpi * fine), ink);
        if (asked != _asked) Look(asked);
        if (anew) Lay();
        else if (resized) foreach (MarkView mark in _over.Children.OfType<MarkView>()) mark.Refresh();
    }

    private async void Look((Pdf Source, int Page, int Width, int Height, int Ink) asked)
    {
        bool inked = asked.Ink != _asked.Ink && _asked != default;
        _asked = asked;
        BitmapSource? made = await Paper.Picture(asked.Source, asked.Page, Math.Max(1, asked.Width), Math.Max(1, asked.Height), () => _asked == asked);
        if (made is not null && _asked == asked) _picture.Source = made;
        if (inked) ReadBoxes();
    }

    public void ShowFound(IReadOnlyList<Rect[]> found, int at) => _light.Show(found, at);

    /// <summary>Puts the marks and, when forms are filled in, the form's boxes on the page.</summary>
    public void Lay()
    {
        _laid = true;
        FinishWriting();
        Guid? picked = Desk.Picked?.Mark.Id;
        bool hadKeys = Desk.Picked?.IsKeyboardFocused == true;
        _over.Children.Clear();
        _boxes.Clear();
        _light.Pick([]);
        if (Desk.Tool == Tool.Fill && Sheet.Source.MayFill) LayBoxes();
        foreach (Mark mark in Sheet.Marks)
        {
            var view = new MarkView(this, mark) { IsHitTestVisible = Desk.Marking, Focusable = Desk.Marking };
            _over.Children.Add(view);
            if (mark.Id != picked) continue;
            Desk.Picked = view;
            if (hadKeys) view.Loaded += (_, _) => view.Focus();
        }
        _over.Cursor = Desk.Tool switch { Tool.Read => Cursors.IBeam, Tool.Fill when Desk.Putting is not null => Cursors.Cross, _ => null };
    }

    /// <summary>Where the mouse is, in points on the page as the PDF shows it.</summary>
    public Point FlatPlace(MouseEventArgs e) => e.GetPosition(_over);

    // ---------- marks ----------

    /// <summary>Keeps the middle of a mark on the page.</summary>
    public Mark Kept(Mark mark)
    {
        Rect box = mark.Bounds;
        var middle = new Point(box.X + box.Width / 2, box.Y + box.Height / 2);
        double x = Math.Clamp(middle.X, 0, Sheet.Flat.Width) - middle.X, y = Math.Clamp(middle.Y, 0, Sheet.Flat.Height) - middle.Y;
        return mark with { X = mark.X + x, Y = mark.Y + y };
    }

    public void PickMark(Guid id) => _over.Children.OfType<MarkView>().FirstOrDefault(v => v.Mark.Id == id)?.Focus();

    public void Replace(Mark mark) => Desk.Change(Sheet with { Marks = [.. Sheet.Marks.Select(m => m.Id == mark.Id ? mark : m)] });

    public void TakeAway(Mark mark)
    {
        Desk.Picked = null;
        Desk.Change(Sheet with { Marks = Sheet.Marks.RemoveAll(m => m.Id == mark.Id) });
        Desk.Focus();
    }

    /// <summary>A new mark that stands upright for the user, with its middle at a place on the page.</summary>
    public Mark Upright(MarkKind kind, Point middle, Size size, string text = "", double letters = 11, BitmapSource? picture = null)
    {
        var mark = new Mark(Guid.NewGuid(), kind, 0, 0, size.Width, size.Height, (4 - Sheet.Turn) % 4, text, letters, picture);
        Rect box = mark.Bounds;
        return mark with { X = middle.X - box.X - box.Width / 2, Y = middle.Y - box.Y - box.Height / 2 };
    }

    /// <summary>The part of the page the user sees now, in points on the page as the PDF shows it.</summary>
    public Rect Seen()
    {
        Rect window = new(0, 0, Desk.ViewportWidth, Desk.ViewportHeight), page = new(0, 0, Sheet.Flat.Width, Sheet.Flat.Height);
        window = Desk.TransformToDescendant(_over)!.TransformBounds(window);
        window.Intersect(page);
        return window.IsEmpty ? page : window;
    }

    /// <summary>Opens a place to write in on the page itself. Nothing is changed until the user is done.</summary>
    public void Write(Mark mark, bool fresh)
    {
        FinishWriting();
        foreach (MarkView old in _over.Children.OfType<MarkView>().Where(v => v.Mark.Id == mark.Id)) old.Visibility = Visibility.Hidden;
        const double InsideATextBox = 2;   // WPF's own margin to the left of the first letter
        Letters letters = Letters.For(mark.Text);
        var box = new TextBox
        {
            Style = (Style)FindResource("PageWriting"), Text = mark.Text, FontSize = mark.Size, AcceptsReturn = true, MinWidth = 40, Tag = (mark, fresh),
            RenderTransform = new MatrixTransform(new Matrix(1, 0, 0, 1, -InsideATextBox, 0) * mark.Place),
        };
        TextBlock.SetLineHeight(box, letters.LineHeight(mark.Size));
        AutomationProperties.SetName(box, "Write here");
        box.LostKeyboardFocus += (_, e) => { if (e.NewFocus is not System.Windows.Controls.ContextMenu and not MenuItem) FinishWriting(); };
        box.PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape) return;
            e.Handled = true;
            FinishWriting();
            Desk.Focus();
        };
        _writing = box;
        _over.Children.Add(box);
        box.Loaded += (_, _) => { box.Focus(); box.SelectAll(); };
    }

    public void FinishWriting()
    {
        if (_writing is not { } box) return;
        _writing = null;
        _over.Children.Remove(box);
        (Mark mark, bool fresh) = ((Mark, bool))box.Tag;
        foreach (MarkView old in _over.Children.OfType<MarkView>()) old.Visibility = Visibility.Visible;
        string text = box.Text.Replace("\r\n", "\n").TrimEnd();
        if (text == mark.Text && !fresh || text.Length == 0 && fresh) return;
        if (text.Length == 0) { TakeAway(mark); return; }
        Size size = Letters.For(text).Measure(text, mark.Size);
        mark = mark with { Text = text, Width = size.Width, Height = size.Height };
        if (!fresh) { Replace(mark); return; }
        Desk.Change(Sheet with { Marks = Sheet.Marks.Add(mark) });
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        Point at = FlatPlace(e);
        // A click beside what is being written only ends that.
        if (_writing is not null) { Desk.Focus(); e.Handled = true; return; }
        Desk.Picked = null;
        Desk.Focus();
        if (Desk.Tool == Tool.Read && Sheet.Source.MayCopy)
        {
            _from = at;
            Desk.PickedWords = "";
            _light.Pick([]);
            CaptureMouse();
        }
        else if (Desk.Tool == Tool.Fill && Desk.Putting is { } kind && Desk.MayChange)
        {
            if (kind == MarkKind.Text)
            {
                const double Size = 11;
                Size line = Letters.For("").Measure("", Size);
                Mark mark = Upright(kind, at, line, "", Size);
                Write(mark, true);
            }
            else
            {
                const double Size = 12;
                Mark mark = Kept(Upright(kind, at, new Size(Size, Size)));
                Desk.Change(Sheet with { Marks = Sheet.Marks.Add(mark) });
            }
        }
        e.Handled = true;
    }

    // ---------- words ----------

    protected override async void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_from is null || _reading) return;
        // One question at a time: a page with a great many words takes a moment.
        _reading = true;
        Point to = FlatPlace(e), from = _from.Value;
        if ((to - from).Length > 2)
        {
            Sheet sheet = Sheet;
            (string text, Rect[] boxes) = await Task.Run(() => sheet.Source.Between(sheet.Page, from, to));
            Pick(text, boxes);
        }
        _reading = false;
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        if (_from is null) return;
        _from = null;
        ReleaseMouseCapture();
    }

    private void Pick(string text, Rect[] boxes)
    {
        Desk.PickedWords = text;
        _light.Pick(boxes);
    }

    public void PickAll()
    {
        (string text, Rect[] boxes) = Sheet.Source.AllWords(Sheet.Page);
        Pick(text, boxes);
    }

    public void PickNone() => _light.Pick([]);

    // ---------- the form ----------

    private void LayBoxes()
    {
        List<Field> fields;
        try { fields = Sheet.Source.Fields(Sheet.Page); }
        catch (PdfException) { return; }   // a damaged page has no form to fill in
        foreach (Field field in fields.Where(f => !f.ReadOnly).OrderBy(f => Math.Round(f.Box.Y / 8)).ThenBy(f => f.Box.X))
        {
            Control box = field.Kind switch
            {
                FieldKind.Text when field.Secret => Secret(field),
                FieldKind.Text => Line(field),
                FieldKind.Choice => Choice(field),
                FieldKind.List => List(field),
                _ => Tick(field),
            };
            (box.Width, box.Height) = (field.Box.Width, field.Box.Height);
            Canvas.SetLeft(box, field.Box.X);
            Canvas.SetTop(box, field.Box.Y);
            AutomationProperties.SetName(box, field.Label.Length > 0 ? field.Label : "Box to fill in");
            if (field.Label.Length > 0 && field.Label != field.Name) box.ToolTip = field.Label;
            box.GotKeyboardFocus += (_, _) => Desk.Current = Sheet.Id;
            _boxes.Add((field, box));
            _over.Children.Add(box);
        }
        ReadBoxes();
    }

    private static double LettersFor(Field field) => field.Size > 0 ? field.Size : field.ManyLines ? 11 : Math.Clamp(field.Box.Height * 0.66, 4, 14);

    private void Tell(Field field, string value)
    {
        if (!_setting) Desk.FillIn(Sheet, field, value);
    }

    private TextBox Line(Field field)
    {
        var box = new TextBox { Style = (Style)FindResource("PageBox"), FontSize = LettersFor(field) };
        if (field.ManyLines) (box.AcceptsReturn, box.TextWrapping, box.VerticalContentAlignment) = (true, TextWrapping.Wrap, VerticalAlignment.Top);
        void Done() { if (box.Text.Replace("\r\n", "\n") != NowOf(field).Value) Tell(field, box.Text.Replace("\r\n", "\n")); }
        box.LostKeyboardFocus += (_, _) => Done();
        box.KeyDown += (_, e) => { if (e.Key == Key.Enter && !field.ManyLines) Done(); };
        return box;
    }

    private PasswordBox Secret(Field field)
    {
        var box = new PasswordBox { Style = (Style)FindResource("PageSecret"), FontSize = LettersFor(field) };
        box.LostKeyboardFocus += (_, _) => { if (box.Password != NowOf(field).Value) Tell(field, box.Password); };
        return box;
    }

    private ComboBox Choice(Field field)
    {
        var box = new ComboBox { Style = (Style)FindResource("PageChoice"), FontSize = LettersFor(field), ItemsSource = field.Options, IsEditable = field.OwnWords, StaysOpenOnEdit = true };
        box.SelectionChanged += (_, _) => { if (box.SelectedItem is string picked && picked != NowOf(field).Value) Tell(field, picked); };
        if (field.OwnWords) box.LostKeyboardFocus += (_, _) => { if (!box.IsKeyboardFocusWithin && box.Text != NowOf(field).Value) Tell(field, box.Text); };
        return box;
    }

    private ListBox List(Field field)
    {
        var box = new ListBox { Style = (Style)FindResource("PageList"), FontSize = LettersFor(field), ItemsSource = field.Options };
        box.SelectionChanged += (_, _) => { if (box.SelectedItem is string picked && picked != NowOf(field).Value) Tell(field, picked); };
        return box;
    }

    /// <summary>PDFium draws the tick itself, so this is only the place to press.</summary>
    private ToggleButton Tick(Field field)
    {
        var box = new ToggleButton { Style = (Style)FindResource("PageTick") };
        box.Click += (_, _) =>
        {
            if (field.Kind == FieldKind.Round && NowOf(field).Ticked) { box.IsChecked = true; return; }   // a round choice is left by picking another
            Tell(field, box.IsChecked == true ? "1" : "");
        };
        return box;
    }

    private Field NowOf(Field field) => _boxes.FirstOrDefault(b => b.Field.Index == field.Index).Field ?? field;

    /// <summary>Shows what the form holds now, except in the box the user is in.</summary>
    private void ReadBoxes()
    {
        if (_boxes.Count == 0) return;
        List<Field> fields;
        try { fields = Sheet.Source.Fields(Sheet.Page); }
        catch (Exception e) when (e is PdfException or ObjectDisposedException) { return; }
        _setting = true;
        for (int n = 0; n < _boxes.Count; n++)
        {
            Control box = _boxes[n].Box;
            Field field = fields.First(f => f.Index == _boxes[n].Field.Index);
            _boxes[n] = (field, box);
            switch (box)
            {
                case ToggleButton tick: tick.IsChecked = field.Ticked; break;
                case TextBox text when !text.IsKeyboardFocused: text.Text = field.Value; break;
                case PasswordBox secret when !secret.IsKeyboardFocused: secret.Password = field.Value; break;
                case ComboBox choice when !choice.IsKeyboardFocusWithin || !field.OwnWords:
                    choice.SelectedItem = field.Options.Contains(field.Value) ? field.Value : null;
                    if (field.OwnWords) choice.Text = field.Value;
                    break;
                case ListBox list: list.SelectedItem = field.Value; break;
            }
        }
        _setting = false;
    }

    public int BoxCount => _boxes.Count;
}
