using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using Avalonia.VisualTree;

namespace NPC2.Gui.Views;

// Each row draws only its slice of the tree lines; slices meet because they stretch over the ListBoxItem padding. Lane k is the k-th LaneWidth column.
public sealed class NpcTreeLines : Control
{
    public static readonly StyledProperty<IReadOnlyList<bool>?> GuidesProperty =
        AvaloniaProperty.Register<NpcTreeLines, IReadOnlyList<bool>?>(nameof(Guides));

    public static readonly StyledProperty<bool> HasChildrenProperty =
        AvaloniaProperty.Register<NpcTreeLines, bool>(nameof(HasChildren));

    public static readonly StyledProperty<bool> IsExpandedProperty =
        AvaloniaProperty.Register<NpcTreeLines, bool>(nameof(IsExpanded));

    // The row template's outer Border insets the content (selection-bar mode); lanes are drawn back out by that much to stay straight past the selected row.
    public static readonly StyledProperty<Thickness> RowInsetProperty =
        AvaloniaProperty.Register<NpcTreeLines, Thickness>(nameof(RowInset));

    public static readonly StyledProperty<Thickness> RowBorderProperty =
        AvaloniaProperty.Register<NpcTreeLines, Thickness>(nameof(RowBorder));

    public const double LaneWidth = 14;
    private const double LineThickness = 2;
    private const double CornerRadius = 4;
    private const double DotRadius = 3;
    private const double ArrowHalfHeight = 6;

    // Mid-saturation hues that read on both the light and dark themes.
    private static readonly Pen[] Pens = CreatePens("#4FA3E0", "#B065D8", "#E0A030", "#3FB27F", "#E05A6A", "#2BB5B5");

    static NpcTreeLines()
    {
        AffectsRender<NpcTreeLines>(GuidesProperty, HasChildrenProperty, IsExpandedProperty, RowInsetProperty, RowBorderProperty);
    }

    public IReadOnlyList<bool>? Guides
    {
        get => GetValue(GuidesProperty);
        set => SetValue(GuidesProperty, value);
    }

    public bool HasChildren
    {
        get => GetValue(HasChildrenProperty);
        set => SetValue(HasChildrenProperty, value);
    }

    public bool IsExpanded
    {
        get => GetValue(IsExpandedProperty);
        set => SetValue(IsExpandedProperty, value);
    }

    public Thickness RowInset
    {
        get => GetValue(RowInsetProperty);
        set => SetValue(RowInsetProperty, value);
    }

    public Thickness RowBorder
    {
        get => GetValue(RowBorderProperty);
        set => SetValue(RowBorderProperty, value);
    }

    private static Pen[] CreatePens(params string[] hex) =>
        hex.Select(h => new Pen(new ImmutableSolidColorBrush(Color.Parse(h)), LineThickness, lineCap: PenLineCap.Flat)).ToArray();

    private static Pen PenFor(int lane) => Pens[lane % Pens.Length];

    protected override Size MeasureOverride(Size availableSize) => new(0, 0);

    public override void Render(DrawingContext context)
    {
        IReadOnlyList<bool>? guides = Guides;
        int depth = guides?.Count ?? 0;
        bool ownLane = HasChildren && IsExpanded;
        if (depth == 0 && !ownLane)
        {
            return;
        }

        double shift = RowInset.Left + RowBorder.Left;
        double cy = Math.Round(Bounds.Height / 2);
        (double top, double bottom) = VerticalExtent();
        double LaneX(int lane) => lane * LaneWidth + LaneWidth / 2 - shift;

        for (int k = 0; k < depth - 1; k++)
        {
            if (guides![k])
            {
                context.DrawLine(PenFor(k), new Point(LaneX(k), top), new Point(LaneX(k), bottom));
            }
        }

        if (depth > 0)
        {
            int lane = depth - 1;
            Pen pen = PenFor(lane);
            double x = LaneX(lane);
            double ownX = depth * LaneWidth + LaneWidth / 2;
            double endX = HasChildren ? ownX - 5 : ownX;

            if (guides![lane])
            {
                context.DrawLine(pen, new Point(x, top), new Point(x, bottom));
            }

            var elbow = new StreamGeometry();
            using (StreamGeometryContext ctx = elbow.Open())
            {
                ctx.BeginFigure(new Point(x, top), false);
                ctx.LineTo(new Point(x, cy - CornerRadius));
                ctx.ArcTo(new Point(x + CornerRadius, cy), new Size(CornerRadius, CornerRadius), 0, false, SweepDirection.CounterClockwise);
                ctx.LineTo(new Point(Math.Max(endX, x + CornerRadius), cy));
                ctx.EndFigure(false);
            }

            context.DrawGeometry(null, pen, elbow);

            if (!HasChildren)
            {
                context.DrawEllipse(pen.Brush, null, new Point(ownX, cy), DotRadius, DotRadius);
            }
        }

        if (ownLane)
        {
            double x = LaneX(depth);
            context.DrawLine(PenFor(depth), new Point(x, cy + ArrowHalfHeight), new Point(x, bottom));
        }
    }

    // Top and bottom of the hosting ListBoxItem in local coordinates, so a lane spans the item's padding and joins the next row.
    private (double Top, double Bottom) VerticalExtent()
    {
        ListBoxItem? item = this.FindAncestorOfType<ListBoxItem>();
        if (item == null || this.TranslatePoint(new Point(0, 0), item) is not { } origin)
        {
            return (0, Bounds.Height);
        }

        return (-origin.Y, item.Bounds.Height - origin.Y);
    }
}
