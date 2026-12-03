using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Ilha;

/// <summary>Peças de interface repetidas entre os módulos.</summary>
static class Ui
{
    public static readonly Brush Text = Gray(0xF5), Dim = Gray(0x9A), Track = Gray(0x2E);
    public static readonly FontFamily TextFont = new("Segoe UI Variable Text, Segoe UI");

    public static Brush Gray(byte v)
    {
        var b = new SolidColorBrush(Color.FromRgb(v, v, v));
        b.Freeze();
        return b;
    }

    public static TextBlock Label(double size, Brush color, FontWeight? weight = null) => new()
    {
        FontSize = size,
        Foreground = color,
        FontWeight = weight ?? FontWeights.Normal,
        TextTrimming = TextTrimming.CharacterEllipsis,
        VerticalAlignment = VerticalAlignment.Center,
    };

    /// <summary>"4:32" ou "1:02:03".</summary>
    public static string Clock(TimeSpan t) => t.ToString(t.TotalHours >= 1 ? @"h\:mm\:ss" : @"m\:ss");

    /// <summary>Botão no estilo dos recursos da IslandWindow. <paramref name="content"/> é um glifo do Segoe Fluent Icons, ou texto se <paramref name="text"/>.</summary>
    public static Button Button(string content, double size, Action onClick, bool text = false)
    {
        var b = new Button { Content = content, FontSize = size };
        if (text) { b.FontFamily = TextFont; b.Background = Track; }
        b.Click += (_, _) => onClick();
        return b;
    }
}
