using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Media;

namespace Linked.Mac;

/// <summary>A small line icon that takes the text color around it.</summary>
public sealed class Icon : Control
{
    private static readonly Dictionary<string, Geometry> Shapes = new()
    {
        ["folder"] = P("M2 4.5 A1.5 1.5 0 0 1 3.5 3 H6 L7.5 4.5 H12.5 A1.5 1.5 0 0 1 14 6 V11.5 A1.5 1.5 0 0 1 12.5 13 H3.5 A1.5 1.5 0 0 1 2 11.5 Z"),
        ["tag"] = P("M2 8.5 V3 H7.5 L14 9.5 L9.5 14 Z M4.2 6 A0.8 0.8 0 1 0 5.8 6 A0.8 0.8 0 1 0 4.2 6"),
        ["gear"] = P("M5.8 8 A2.2 2.2 0 1 0 10.2 8 A2.2 2.2 0 1 0 5.8 8 M8 1.5 V3.5 M8 12.5 V14.5 M1.5 8 H3.5 M12.5 8 H14.5 M3.4 3.4 L4.8 4.8 M11.2 11.2 L12.6 12.6 M3.4 12.6 L4.8 11.2 M11.2 4.8 L12.6 3.4"),
        ["import"] = P("M8 2 V10 M5 7 L8 10 L11 7 M3 13 H13"),
        ["export"] = P("M8 10 V2 M5 5 L8 2 L11 5 M3 13 H13"),
        ["search"] = P("M2.5 7 A4.5 4.5 0 1 0 11.5 7 A4.5 4.5 0 1 0 2.5 7 M10.5 10.5 L14 14"),
        ["plus"] = P("M8 3 V13 M3 8 H13"),
        ["edit"] = P("M3 13 L4 10 L11 3 L13 5 L6 12 Z"),
        ["trash"] = P("M3 4.5 H13 M6 4.5 V3 H10 V4.5 M4.5 4.5 L5 13.5 H11 L11.5 4.5"),
        ["open"] = P("M9 3 H13 V7 M13 3 L7 9 M12 9 V13 H3 V4 H7"),
        ["bookmark"] = P("M4 2 H12 V14 L8 11 L4 14 Z"),
        ["back"] = P("M10 3 L5 8 L10 13"),
        ["check"] = P("M3 8.5 L6 11.5 L13 4.5"),
        ["file"] = P("M4 2 H9 L12 5 V14 H4 Z M9 2 V5 H12"),
        ["dots"] = P("M3 8 H4 M7.5 8 H8.5 M12 8 H13"),
        ["close"] = P("M4 4 L12 12 M12 4 L4 12"),
    };

    public static readonly StyledProperty<string> KindProperty = AvaloniaProperty.Register<Icon, string>(nameof(Kind), "");
    public static readonly StyledProperty<double> SizeProperty = AvaloniaProperty.Register<Icon, double>(nameof(Size), 16d);
    public static readonly StyledProperty<IBrush?> ForegroundProperty = TextElement.ForegroundProperty.AddOwner<Icon>();

    static Icon()
    {
        AffectsRender<Icon>(KindProperty, SizeProperty, ForegroundProperty);
        AffectsMeasure<Icon>(SizeProperty);
    }

    public string Kind { get => GetValue(KindProperty); set => SetValue(KindProperty, value); }
    public double Size { get => GetValue(SizeProperty); set => SetValue(SizeProperty, value); }
    public IBrush? Foreground { get => GetValue(ForegroundProperty); set => SetValue(ForegroundProperty, value); }

    public Icon() { VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center; HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Center; IsHitTestVisible = false; }
    public Icon(string kind, double size = 16) : this() { Kind = kind; Size = size; }

    protected override Size MeasureOverride(Size s) => new(Size, Size);

    public override void Render(DrawingContext dc)
    {
        if (!Shapes.TryGetValue(Kind, out var g)) return;
        var k = Size / 16;
        var thick = Size > 24 ? 0.8 : 1.3;
        using (dc.PushTransform(Matrix.CreateScale(k, k)))
            dc.DrawGeometry(null, new Pen(Foreground ?? Brushes.White, thick, null, PenLineCap.Round, PenLineJoin.Round), g);
    }

    private static Geometry P(string d) => Geometry.Parse(d);
}

public static class Ui
{
    public static readonly IBrush Mute = Solid("#9B9B9B"), Sub = Solid("#C8C8C8"), Accent = Solid("#0A84FF"), Line = Solid("#3D3D3D"), CardLine = Solid("#404040");
    private static readonly IBrush Marker = Solid("#6B5300"), MarkerText = Solid("#FFE083");

    public static IBrush Solid(string hex) => new SolidColorBrush(Color.Parse(hex));

    public static T Show<T>(this T e, bool visible) where T : Control { e.IsVisible = visible; return e; }

    public static TextBlock Text(string text, string style = "dim") { var t = new TextBlock { Text = text }; t.Classes.Add(style); return t; }

    public static T With<T>(this T c, string cls) where T : Control { c.Classes.Add(cls); return c; }

    /// <summary>Fills the text block with the text, the searched words highlighted.</summary>
    public static TextBlock Mark(this TextBlock t, string text, string find)
    {
        var words = find.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0) { t.Text = text; return t; }
        var at = 0;
        var parts = new InlineCollection();
        while (at < text.Length)
        {
            var (start, length) = (-1, 0);
            foreach (var w in words)
            {
                var i = text.IndexOf(w, at, StringComparison.OrdinalIgnoreCase);
                if (i >= 0 && (start < 0 || i < start)) (start, length) = (i, w.Length);
            }
            if (start < 0) break;
            if (start > at) parts.Add(new Run(text[at..start]));
            parts.Add(new Run(text.Substring(start, length)) { Background = Marker, Foreground = MarkerText });
            at = start + length;
        }
        if (at < text.Length) parts.Add(new Run(text[at..]));
        t.Inlines = parts;
        return t;
    }

    public static Button IconText(string icon, string text, params string[] classes)
    {
        var b = new Button { Content = new StackPanel { Orientation = Avalonia.Layout.Orientation.Horizontal, Spacing = 7, Children = { new Icon(icon), new TextBlock { Text = text } } } };
        foreach (var c in classes) b.Classes.Add(c);
        Avalonia.Automation.AutomationProperties.SetName(b, text);
        return b;
    }
}
