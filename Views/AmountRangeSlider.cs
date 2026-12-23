using static MoneyManagement.Views.Design;

namespace MoneyManagement.Views;

internal sealed class AmountRangeSlider : GraphicsView
{
    private const float Inset = 19;
    private readonly int fractionDigits;
    private bool dragging;
    private bool lowerThumb;

    public AmountRangeSlider(decimal maximum, decimal? lower, decimal? upper, int fractionDigits)
    {
        Limit = maximum;
        Lower = lower ?? 0;
        Upper = upper ?? maximum;
        this.fractionDigits = fractionDigits;
        HeightRequest = 52;
        Drawable = new Track(this);
        StartInteraction += (_, args) =>
        {
            if (args.Touches.Length != 1 || Width <= Inset * 2)
                return;

            var x = args.Touches[0].X;
            var lowerX = XFor(Lower);
            var upperX = XFor(Upper);
            lowerThumb = lowerX == upperX ? x < lowerX : Math.Abs(x - lowerX) <= Math.Abs(x - upperX);
            dragging = true;
            Move(x);
        };
        DragInteraction += (_, args) =>
        {
            if (dragging && args.Touches.Length == 1)
                Move(args.Touches[0].X);
        };
        EndInteraction += (_, _) => dragging = false;
        CancelInteraction += (_, _) => dragging = false;
    }

    public decimal Limit { get; }
    public decimal Lower { get; private set; }
    public decimal Upper { get; private set; }
    public event EventHandler? RangeChanged;

    public bool TrySetBound(bool lower, decimal value)
    {
        if (value < (lower ? 0 : Lower) || value > (lower ? Upper : Limit))
            return false;

        SetBound(lower, value);
        return true;
    }

    private void Move(double x)
    {
        var fraction = Math.Clamp((x - Inset) / (Width - Inset * 2), 0, 1);
        var value = Math.Round(Limit * (decimal)fraction, fractionDigits, MidpointRounding.AwayFromZero);
        SetBound(lowerThumb, lowerThumb ? Math.Min(value, Upper) : Math.Max(value, Lower));
    }

    private void SetBound(bool lower, decimal value)
    {
        if (lower)
            Lower = value;
        else
            Upper = value;

        Invalidate();
        RangeChanged?.Invoke(this, EventArgs.Empty);
    }

    private float XFor(decimal value) => Inset + (float)(value / Limit) * ((float)Width - Inset * 2);

    private sealed class Track(AmountRangeSlider slider) : IDrawable
    {
        public void Draw(ICanvas canvas, RectF rect)
        {
            if (rect.Width <= Inset * 2)
                return;

            var y = rect.Height / 2;
            var start = slider.XFor(slider.Lower);
            var end = slider.XFor(slider.Upper);
            canvas.StrokeLineCap = LineCap.Round;
            canvas.StrokeSize = 6;
            canvas.StrokeColor = Line;
            canvas.DrawLine(Inset, y, rect.Width - Inset, y);
            canvas.StrokeColor = Purple;
            if (end > start)
                canvas.DrawLine(start, y, end, y);
            DrawThumb(canvas, start, y);
            DrawThumb(canvas, end, y);
        }

        private static void DrawThumb(ICanvas canvas, float x, float y)
        {
            canvas.FillColor = White;
            canvas.FillCircle(x, y, 12);
            canvas.StrokeColor = Purple;
            canvas.StrokeSize = 2.5f;
            canvas.DrawCircle(x, y, 12);
        }
    }
}
