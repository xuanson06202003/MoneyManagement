namespace MoneyManagement.Views;

internal sealed record ChartSlice(Color Color, double Share);

internal sealed class SpendingChart(IReadOnlyList<ChartSlice> slices) : IDrawable
{
    public void Draw(ICanvas canvas, RectF rect)
    {
        var outer = Math.Min(rect.Width, rect.Height) / 2 - 6;
        if (outer <= 0)
            return;

        var inner = outer * .69f;
        var center = rect.Center;
        var start = -Math.PI / 2;
        foreach (var slice in slices)
        {
            var sweep = slice.Share * 2 * Math.PI;
            var gap = Math.Min(.025, sweep / 4);
            var from = start + gap;
            var to = start + sweep - gap;
            var steps = Math.Max(2, (int)Math.Ceiling((to - from) / .035));
            var shape = new PathF();
            shape.MoveTo(PointAt(from, outer));
            for (var step = 1; step <= steps; step++)
                shape.LineTo(PointAt(from + (to - from) * step / steps, outer));
            for (var step = steps; step >= 0; step--)
                shape.LineTo(PointAt(from + (to - from) * step / steps, inner));
            shape.Close();
            canvas.FillColor = slice.Color;
            canvas.FillPath(shape);
            start += sweep;
        }

        PointF PointAt(double angle, float radius) => new(center.X + radius * (float)Math.Cos(angle),
            center.Y + radius * (float)Math.Sin(angle));
    }
}
