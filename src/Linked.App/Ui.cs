using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

namespace Linked.App;

/// <summary>A small line icon that takes the text color around it.</summary>
public sealed class Icon : FrameworkElement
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
        ["lock"] = P("M4.7 7 H11.3 A1.2 1.2 0 0 1 12.5 8.2 V12.3 A1.2 1.2 0 0 1 11.3 13.5 H4.7 A1.2 1.2 0 0 1 3.5 12.3 V8.2 A1.2 1.2 0 0 1 4.7 7 Z M5.5 7 V5 A2.5 2.5 0 0 1 10.5 5 V7"),
        ["filter"] = P("M2.5 3.5 H13.5 L9.5 8.5 V12.5 L6.5 13.5 V8.5 Z"),
        ["close"] = P("M4 4 L12 12 M12 4 L4 12"),
    };

    public static readonly DependencyProperty KindProperty = DependencyProperty.Register(nameof(Kind), typeof(string), typeof(Icon), new FrameworkPropertyMetadata("", FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty SizeProperty = DependencyProperty.Register(nameof(Size), typeof(double), typeof(Icon), new FrameworkPropertyMetadata(16d, FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty ForegroundProperty = TextElement.ForegroundProperty.AddOwner(typeof(Icon), new FrameworkPropertyMetadata(Brushes.White, FrameworkPropertyMetadataOptions.AffectsRender | FrameworkPropertyMetadataOptions.Inherits));

    public string Kind { get => (string)GetValue(KindProperty); set => SetValue(KindProperty, value); }
    public double Size { get => (double)GetValue(SizeProperty); set => SetValue(SizeProperty, value); }
    public Brush Foreground { get => (Brush)GetValue(ForegroundProperty); set => SetValue(ForegroundProperty, value); }

    public Icon() { VerticalAlignment = VerticalAlignment.Center; HorizontalAlignment = HorizontalAlignment.Center; }
    protected override Size MeasureOverride(Size s) => new(Size, Size);
    protected override Size ArrangeOverride(Size s) => new(Size, Size);
    protected override void OnRender(DrawingContext dc)
    {
        if (!Shapes.TryGetValue(Kind, out var g)) return;
        var k = Size / 16;
        dc.PushTransform(new ScaleTransform(k, k));
        dc.DrawGeometry(null, new Pen(Foreground, (Size > 24 ? 1 : 1.3) * (Size > 24 ? 0.8 : 1)) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round }, g);
        dc.Pop();
    }

    private static Geometry P(string d) { var g = Geometry.Parse(d); g.Freeze(); return g; }
}

public static class Ui
{
    public static readonly DependencyProperty RadiusProperty = DependencyProperty.RegisterAttached("Radius", typeof(CornerRadius), typeof(Ui), new FrameworkPropertyMetadata(new CornerRadius(5)));
    public static CornerRadius GetRadius(DependencyObject o) => (CornerRadius)o.GetValue(RadiusProperty);
    public static void SetRadius(DependencyObject o, CornerRadius v) => o.SetValue(RadiusProperty, v);

    /// <summary>Gray example text shown in an empty box.</summary>
    public static readonly DependencyProperty HintProperty = DependencyProperty.RegisterAttached("Hint", typeof(string), typeof(Ui), new FrameworkPropertyMetadata(""));
    public static string GetHint(DependencyObject o) => (string)o.GetValue(HintProperty);
    public static void SetHint(DependencyObject o, string v) => o.SetValue(HintProperty, v);

    public static readonly DependencyProperty TextProperty = DependencyProperty.RegisterAttached("Text", typeof(string), typeof(Ui), new PropertyMetadata("", Mark));
    public static string GetText(DependencyObject o) => (string)o.GetValue(TextProperty);
    public static void SetText(DependencyObject o, string v) => o.SetValue(TextProperty, v);
    public static readonly DependencyProperty FindProperty = DependencyProperty.RegisterAttached("Find", typeof(string), typeof(Ui), new PropertyMetadata("", Mark));
    public static string GetFind(DependencyObject o) => (string)o.GetValue(FindProperty);
    public static void SetFind(DependencyObject o, string v) => o.SetValue(FindProperty, v);

    /// <summary>Shows the text with the searched words highlighted.</summary>
    private static void Mark(DependencyObject o, DependencyPropertyChangedEventArgs e)
    {
        if (o is not TextBlock t) return;
        var text = GetText(t) ?? "";
        var words = (GetFind(t) ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries);
        t.Inlines.Clear();
        var at = 0;
        while (at < text.Length)
        {
            var (start, length) = (-1, 0);
            foreach (var w in words)
            {
                var i = text.IndexOf(w, at, StringComparison.OrdinalIgnoreCase);
                if (i >= 0 && (start < 0 || i < start)) (start, length) = (i, w.Length);
            }
            if (start < 0) break;
            if (start > at) t.Inlines.Add(new Run(text[at..start]));
            t.Inlines.Add(new Run(text.Substring(start, length)) { Background = Marker, Foreground = MarkerText });
            at = start + length;
        }
        if (at < text.Length) t.Inlines.Add(new Run(text[at..]));
    }

    private static readonly Brush Marker = Solid("#6B5300"), MarkerText = Solid("#FFE083");
    public static SolidColorBrush Solid(string hex) { var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex)); b.Freeze(); return b; }
    /// <summary>Runs for mouse, keyboard and screen readers alike.</summary>
    public static void OnToggle(CheckBox c, Action<bool> set) { c.Checked += (_, _) => set(true); c.Unchecked += (_, _) => set(false); }
    public static void Show(this UIElement e, bool visible) => e.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
}
