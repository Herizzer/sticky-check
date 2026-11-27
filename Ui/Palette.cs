using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Shapes;

namespace StickyCheck;

public static class Palette
{
    public static readonly Color Ink = Color.FromRgb(0x3A, 0x2E, 0x0E);
    public static readonly Color InkSoft = Color.FromRgb(0x6B, 0x58, 0x1E);
    public static readonly Color Muted = Color.FromRgb(0x9A, 0x86, 0x4C);
    public static readonly Color Accent = Color.FromRgb(0x1E, 0x8A, 0x63);
    public static readonly Color Strike = Color.FromRgb(0x4A, 0x3C, 0x14);

    public static readonly SolidColorBrush InkBrush = Freeze(new SolidColorBrush(Ink));
    public static readonly SolidColorBrush InkSoftBrush = Freeze(new SolidColorBrush(InkSoft));
    public static readonly SolidColorBrush MutedBrush = Freeze(new SolidColorBrush(Muted));
    public static readonly SolidColorBrush AccentBrush = Freeze(new SolidColorBrush(Accent));
    public static readonly SolidColorBrush StrikeBrush = Freeze(new SolidColorBrush(Strike));
    public static readonly SolidColorBrush RingBrush = Freeze(new SolidColorBrush(Color.FromRgb(0xB9, 0xA0, 0x54)));

    public static readonly FontFamily UiFont = new("Microsoft YaHei UI");

    private static SolidColorBrush Freeze(SolidColorBrush b) { b.Freeze(); return b; }

    public static Color ThemeColor(string theme) => (theme ?? "").ToLowerInvariant() switch
    {
        "green" => Color.FromRgb(0x4F, 0xA9, 0x72),
        "pink" => Color.FromRgb(0xE0, 0x6E, 0x95),
        "purple" => Color.FromRgb(0x9A, 0x6F, 0xD4),
        "blue" => Color.FromRgb(0x4E, 0x94, 0xDC),
        "orange" => Color.FromRgb(0xE0, 0x86, 0x35),
        "gray" => Color.FromRgb(0x98, 0x98, 0x98),
        "teal" => Color.FromRgb(0x35, 0xA8, 0xA0),
        _ => Color.FromRgb(0xD9, 0xA8, 0x2E),
    };

    public static TextBlock Text(string text, double size, Color color, FontWeight? weight = null)
        => new()
        {
            Text = text,
            FontFamily = UiFont,
            FontSize = size,
            Foreground = new SolidColorBrush(color),
            FontWeight = weight ?? FontWeights.Normal,
            TextTrimming = TextTrimming.CharacterEllipsis,
        };

    public static void FillInlines(TextBlock target, IEnumerable<TextSpan> spans, bool muted = false)
    {
        target.Inlines.Clear();
        foreach (var s in spans)
        {
            if (s.Text.Length == 0) continue;
            target.Inlines.Add(new Run(s.Text)
            {
                FontWeight = s.Bold ? FontWeights.SemiBold : FontWeights.Normal,
                FontStyle = s.Italic ? FontStyles.Italic : FontStyles.Normal,
            });
        }
        if (target.Inlines.Count == 0) target.Inlines.Add(new Run(""));
    }

    public static Path CheckPath(double size, Brush stroke)
    {
        var geo = Geometry.Parse("M 1.2,6 L 4.5,9.4 L 10.8,1.8");
        return new Path
        {
            Data = geo,
            Stroke = stroke,
            StrokeThickness = 2.0,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            StrokeLineJoin = PenLineJoin.Round,
            Stretch = Stretch.None,
            Width = 12,
            Height = 11,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            SnapsToDevicePixels = true,
        };
    }
}
