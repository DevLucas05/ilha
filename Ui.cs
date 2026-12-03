using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Ilha;

/// <summary>
/// Barra fina que dá para arrastar: posição da música, volume. Arrastando dispara Changed (ao vivo); ao soltar,
/// Committed. Marca o clique como tratado, para não virar arraste nem trava da ilha.
/// </summary>
sealed class ScrubBar : Grid
{
    readonly ScaleTransform _fill = new(0, 1);
    bool _dragging;

    public event Action<double>? Changed, Committed;

    public ScrubBar(Brush fill)
    {
        Height = 16;
        Background = Brushes.Transparent;   // área de clique maior que a barra de 4 px
        Cursor = System.Windows.Input.Cursors.Hand;
        Children.Add(new Border { Height = 4, Background = Ui.Track, CornerRadius = new CornerRadius(2), VerticalAlignment = VerticalAlignment.Center });
        Children.Add(new Border { Height = 4, Background = fill, CornerRadius = new CornerRadius(2), VerticalAlignment = VerticalAlignment.Center, RenderTransform = _fill });
        MouseLeftButtonDown += (_, e) => { _dragging = true; CaptureMouse(); MoveTo(e); e.Handled = true; };
        MouseMove += (_, e) => { if (_dragging) MoveTo(e); };
        MouseLeftButtonUp += (_, e) =>
        {
            if (!_dragging) return;
            _dragging = false;
            ReleaseMouseCapture();
            Committed?.Invoke(Value);
            e.Handled = true;
        };
        LostMouseCapture += (_, _) => _dragging = false;
    }

    /// <summary>0 a 1. Enquanto o usuário arrasta, mudanças vindas de fora são ignoradas.</summary>
    public double Value
    {
        get => _fill.ScaleX;
        set { if (!_dragging) _fill.ScaleX = Math.Clamp(value, 0, 1); }
    }

    void MoveTo(System.Windows.Input.MouseEventArgs e)
    {
        _fill.ScaleX = ActualWidth > 0 ? Math.Clamp(e.GetPosition(this).X / ActualWidth, 0, 1) : 0;
        Changed?.Invoke(_fill.ScaleX);
    }
}

/// <summary>Peças de interface repetidas entre os módulos.</summary>
static class Ui
{
    public static readonly Brush Text = Gray(0xF5), Dim = Gray(0xB4);

    /// <summary>Fundo de botões, trilhos de barra e capa vazia: branco translúcido, que aparece sobre o vidro claro ou escuro.</summary>
    public static readonly Brush Track = Frozen(new SolidColorBrush(Color.FromArgb(0x33, 0xFF, 0xFF, 0xFF)));

    static Brush Frozen(SolidColorBrush b) { b.Freeze(); return b; }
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
