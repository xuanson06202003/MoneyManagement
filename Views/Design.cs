using Microsoft.Maui.Controls.Shapes;

namespace MoneyManagement.Views;

internal static class Design
{
    public static readonly Color Canvas = Color.FromArgb("#F7F6EF");
    public static readonly Color Ink = Color.FromArgb("#18192B");
    public static readonly Color Muted = Color.FromArgb("#5F6172");
    public static readonly Color Line = Color.FromArgb("#E7E5ED");
    public static readonly Color White = Colors.White;
    public static readonly Color Purple = Color.FromArgb("#5739CA");
    public static readonly Color Lavender = Color.FromArgb("#EEEBFF");
    public static readonly Color Lime = Color.FromArgb("#DAFA76");
    public static readonly Color Mint = Color.FromArgb("#E3F4DD");
    public static readonly Color Green = Color.FromArgb("#225D42");
    public static readonly Color Rose = Color.FromArgb("#FCEAE7");
    public static readonly Color Red = Color.FromArgb("#A74138");

    public static Label Copy(string text, double size = 14, Color? color = null, bool bold = false) => new()
    {
        Text = text,
        FontSize = size,
        FontFamily = bold ? "OpenSansSemibold" : "OpenSansRegular",
        TextColor = color ?? Ink,
        LineBreakMode = LineBreakMode.WordWrap
    };

    public static Label Caption(string text, Color? color = null)
    {
        var label = Copy(text, 11, color ?? Muted, true);
        label.CharacterSpacing = 1.05;
        return label;
    }

    public static Label Heading(string text, double size = 23)
    {
        var label = Copy(text, size, bold: true);
        label.CharacterSpacing = -.65;
        SemanticProperties.SetHeadingLevel(label, SemanticHeadingLevel.Level2);
        return label;
    }

    public static Border Card(View content, Color? background = null, double radius = 22,
        Thickness? padding = null, Color? stroke = null) => new()
    {
        Content = content,
        BackgroundColor = background ?? White,
        Stroke = stroke ?? Colors.Transparent,
        StrokeThickness = 1,
        StrokeShape = new RoundRectangle { CornerRadius = radius },
        Padding = padding ?? new Thickness(18)
    };

    public static Border Badge(string text, Color? background = null, Color? color = null) =>
        Card(Copy(text, 12, color ?? Purple, true), background ?? Lavender, 18, new Thickness(11, 6))
            .WithAlignment(LayoutOptions.Start);

    public static Border WithAlignment(this Border border, LayoutOptions alignment)
    {
        border.HorizontalOptions = alignment;
        return border;
    }

    public static VerticalStackLayout Stack(double spacing, params View[] views)
    {
        var stack = new VerticalStackLayout { Spacing = spacing };
        foreach (var view in views)
            stack.Add(view);
        return stack;
    }

    public static Grid Row(View left, View right, string columns = "*,Auto", double spacing = 10)
    {
        var definitions = new ColumnDefinitionCollection();
        foreach (var length in columns.Split(','))
            definitions.Add(new ColumnDefinition { Width = length == "*" ? GridLength.Star : GridLength.Auto });
        var row = new Grid { ColumnDefinitions = definitions, ColumnSpacing = spacing };
        row.Add(left);
        row.Add(right, 1);
        return row;
    }

    public static Button Action(string text, Func<Task> action, Color? background = null,
        Color? color = null, double height = 46)
    {
        var button = CreateButton(text, background, color, height);
        button.Clicked += async (_, _) =>
        {
            button.IsEnabled = false;
            try { await action(); }
            finally { button.IsEnabled = true; }
        };
        return button;
    }

    public static Button CreateButton(string text, Color? background = null, Color? color = null, double height = 46) => new()
    {
        Text = text, HeightRequest = height, MinimumHeightRequest = height,
        CornerRadius = 15, Padding = new Thickness(14, 0), FontSize = 14,
        BackgroundColor = background ?? Purple, TextColor = color ?? White,
        FontFamily = "OpenSansSemibold", BorderWidth = 0
    };

    public static View Link(string text, Func<Task> clicked) => Action(text, clicked, Lavender, Purple, 44);

    public static View Meter(double ratio, Color fill, Color? track = null)
    {
        var clamped = Math.Clamp(ratio, 0, 1);
        var meter = new Grid
        {
            HeightRequest = 8,
            ColumnDefinitions = [new ColumnDefinition(new GridLength(clamped, GridUnitType.Star)),
                new ColumnDefinition(new GridLength(1 - clamped, GridUnitType.Star))]
        };
        var background = Card(new ContentView(), track ?? Lavender, 5, 0);
        Grid.SetColumnSpan(background, 2);
        meter.Add(background);
        if (clamped > 0)
            meter.Add(Card(new ContentView(), fill, 5, 0), 0);
        return meter;
    }

    public static View IconTile(string icon, Color background, Color foreground, double size = 43) =>
        new Border
        {
            WidthRequest = size, HeightRequest = size, StrokeThickness = 0,
            BackgroundColor = background, StrokeShape = new RoundRectangle { CornerRadius = size / 3.2 },
            Padding = (size - 21) / 2, Content = Icon(icon, foreground)
        };

    public static GraphicsView Icon(string name, Color color) => new()
    {
        Drawable = new LineIcon(name, color), WidthRequest = 21, HeightRequest = 21, InputTransparent = true
    };

    private sealed class LineIcon(string name, Color ink) : IDrawable
    {
        public void Draw(ICanvas canvas, RectF rect)
        {
            canvas.StrokeColor = ink;
            canvas.FillColor = ink;
            canvas.StrokeSize = 1.7f;
            canvas.StrokeLineCap = LineCap.Round;
            canvas.StrokeLineJoin = LineJoin.Round;
            canvas.Translate(rect.Width / 2 - 10, rect.Height / 2 - 10);

            void Trace(params (float X, float Y)[] points)
            {
                var shape = new PathF();
                shape.MoveTo(points[0].X, points[0].Y);
                foreach (var (x, y) in points.Skip(1))
                    shape.LineTo(x, y);
                canvas.DrawPath(shape);
            }

            switch (name)
            {
                case "home":
                    Trace((2, 9), (10, 2), (18, 9), (18, 18), (12, 18), (12, 12),
                        (8, 12), (8, 18), (2, 18), (2, 9));
                    break;
                case "ledger":
                    Trace((4, 2), (16, 2), (16, 18), (4, 18), (4, 2));
                    canvas.DrawLine(7, 7, 13, 7);
                    canvas.DrawLine(7, 11, 13, 11);
                    canvas.DrawLine(7, 15, 11, 15);
                    break;
                case "bill":
                    Trace((3, 2), (17, 2), (17, 18), (13.5f, 15.8f), (10, 18), (6.5f, 15.8f), (3, 18), (3, 2));
                    canvas.DrawLine(7, 7, 13, 7);
                    canvas.DrawLine(7, 11, 11, 11);
                    break;
                case "settings":
                    canvas.DrawLine(2, 5, 18, 5);
                    canvas.DrawLine(2, 10, 18, 10);
                    canvas.DrawLine(2, 15, 18, 15);
                    canvas.FillCircle(8, 5, 2.4f);
                    canvas.FillCircle(14, 10, 2.4f);
                    canvas.FillCircle(6, 15, 2.4f);
                    break;
                case "income":
                    Trace((4, 15), (16, 3), (16, 11));
                    canvas.DrawLine(16, 3, 8, 3);
                    break;
                case "expense":
                    Trace((4, 4), (16, 16), (8, 16));
                    canvas.DrawLine(16, 16, 16, 8);
                    break;
                case "target":
                    canvas.DrawCircle(10, 10, 7.5f);
                    canvas.DrawCircle(10, 10, 4);
                    canvas.FillCircle(10, 10, 1);
                    break;
                default:
                    Trace((3, 13), (8, 8), (11, 11), (17, 4));
                    Trace((12, 4), (17, 4), (17, 9));
                    break;
            }
        }
    }
}

internal sealed class OrbitArt : IDrawable
{
    public void Draw(ICanvas canvas, RectF rect)
    {
        var right = rect.Right;
        canvas.Translate(right - 100, 65);
        canvas.Rotate(-29);
        canvas.StrokeSize = 1;
        canvas.StrokeColor = Color.FromArgb("#51506E");
        for (var index = 0; index < 4; index++)
            canvas.DrawEllipse(-25 + index * 5, -36 + index * 9, 207 - index * 4, 71 - index * 7);

        canvas.FillColor = Design.Lime;
        canvas.FillCircle(58, -29, 4);
        canvas.FillCircle(116, 22, 2);
        canvas.FillColor = Color.FromArgb("#9A86FE");
        canvas.FillCircle(11, 22, 3);
        canvas.FillCircle(104, -35, 3);

        canvas.StrokeColor = Design.Lime;
        canvas.StrokeSize = 1.4f;
        canvas.DrawLine(123, -54, 123, -38);
        canvas.DrawLine(115, -46, 131, -46);
    }
}
