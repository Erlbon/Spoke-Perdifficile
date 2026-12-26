// Licensed under the Apache License 2.0.
using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;

namespace Perdifficile;

/// <summary>
/// The pages of a finished PDF for Windows' printing, each as a picture of 300 dots to the inch, made when the printer asks for it.
/// A page keeps its true size, and is made smaller only when the printer cannot reach that far out on the paper.
/// </summary>
internal sealed class Printing(Pdf pdf, Size paper, Rect reach) : DocumentPaginator
{
    private const double PointsToUnits = 96.0 / 72, DotsToAPoint = 300.0 / 72;

    public override bool IsPageCountValid => true;
    public override int PageCount => pdf.Count;
    public override Size PageSize { get => paper; set { } }
    public override IDocumentPaginatorSource? Source => null;

    public override DocumentPage GetPage(int number)
    {
        Size page = pdf.Sizes[number];
        bool turned = page.Width > page.Height != paper.Width > paper.Height;
        double w = page.Width * PointsToUnits, h = page.Height * PointsToUnits;
        (double across, double down) = turned ? (h, w) : (w, h);
        double scale = Math.Min(1, Math.Min(reach.Width / across, reach.Height / down));

        var drawing = new DrawingVisual();
        using (DrawingContext dc = drawing.RenderOpen())
        {
            dc.PushTransform(new TranslateTransform(reach.X + reach.Width / 2, reach.Y + reach.Height / 2));
            if (turned) dc.PushTransform(new RotateTransform(90));
            dc.PushTransform(new ScaleTransform(scale, scale));
            dc.DrawImage(pdf.Picture(number, (int)(page.Width * DotsToAPoint), (int)(page.Height * DotsToAPoint)), new Rect(-w / 2, -h / 2, w, h));
        }
        return new DocumentPage(drawing, paper, new Rect(paper), new Rect(paper));
    }
}
