using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Threading;

namespace Ilha;

/// <summary>
/// Um relógio só para o que se mexe sem parar (brilho, aura, personagem, onda e disco da música, arco do Claude,
/// estações). Cada quadro da ilha custa quase o mesmo ao driver de vídeo, seja qual for o tamanho da mudança (janela
/// transparente: a superfície da placa é travada e copiada de volta), e com um relógio por efeito os passos
/// desalinhados viravam quadros separados (~76 por segundo com música tocando, no --profile). Aqui todos mudam no
/// mesmo passo e o WPF desenha uma vez. O relógio bate no passo mais curto que alguém pediu, mas cada efeito só roda
/// no passo dele (sempre numa batida do relógio, então nunca vira quadro separado): as estações a 15 por segundo e o
/// vidro a 10 não rodam a 30 só porque a música pediu 30. Cada um recebe os segundos desde o passo anterior dele, então
/// anda na mesma velocidade em qualquer ritmo.
/// </summary>
static class Frames
{
    public static readonly TimeSpan Fast = TimeSpan.FromMilliseconds(33);

    sealed class Entry
    {
        public required Action<double> Frame;
        public double Every, Waited;   // segundos
    }

    static readonly DispatcherTimer Timer = new();
    static readonly Dictionary<object, Entry> Running = [];
    static readonly Stopwatch Clock = Stopwatch.StartNew();
    static Entry[] _entries = [];
    static double _last, _tick;

    static Frames()
    {
        Timer.Tick += (_, _) =>
        {
            double now = Clock.Elapsed.TotalSeconds, dt = now - _last;
            _last = now;
            foreach (var e in _entries)   // cópia: um efeito pode ligar ou desligar outro no meio
            {
                e.Waited += dt;
                if (!Due(e.Waited, e.Every, _tick)) continue;
                double waited = Math.Min(e.Waited, 0.25);
                e.Waited = 0;
                e.Frame(waited);
            }
        };
        // Relógio a 30: quem pede 15 roda a cada 2 batidas, quem pede 10 a cada 3, quem pede 30 em todas; relógio a
        // 15 com alguém pedindo 10 roda a 15 (nunca mais devagar que o pedido).
        Debug.Assert(!Due(0.033, 0.066, 0.033) && Due(0.066, 0.066, 0.033));
        Debug.Assert(!Due(0.066, 0.1, 0.033) && Due(0.099, 0.1, 0.033) && Due(0.033, 0.033, 0.033));
        Debug.Assert(Due(0.066, 0.1, 0.066));
    }

    /// <summary>Roda agora, a não ser que esperar mais uma batida ainda caiba no passo pedido.</summary>
    static bool Due(double waited, double every, double tick) => waited + tick > every + 0.001;

    /// <summary>Liga <paramref name="owner"/> (ou só muda o passo que ele pede). Ligando, roda na próxima batida.</summary>
    public static void Run(object owner, Action<double> frame, TimeSpan every)
    {
        if (Running.TryGetValue(owner, out var e))
        {
            e.Frame = frame;
            if (e.Every == every.TotalSeconds) return;
            e.Every = every.TotalSeconds;
        }
        else Running[owner] = new Entry { Frame = frame, Every = every.TotalSeconds, Waited = every.TotalSeconds };
        Update();
    }

    public static void Stop(object owner)
    {
        if (Running.Remove(owner)) Update();
    }

    static void Update()
    {
        _entries = [.. Running.Values];
        if (_entries.Length == 0) { Timer.Stop(); return; }
        double every = double.MaxValue;
        foreach (var e in _entries) every = Math.Min(every, e.Every);
        var interval = TimeSpan.FromSeconds(every);
        _tick = every;
        if (Timer.Interval != interval) Timer.Interval = interval;
        if (!Timer.IsEnabled) { _last = Clock.Elapsed.TotalSeconds; Timer.Start(); }
    }
}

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
    // Cores da personalização: pincéis compartilhados e não congelados; ApplyTheme muda a cor e a ilha inteira acompanha.
    public static readonly SolidColorBrush Text = new(Color.FromRgb(0xF5, 0xF5, 0xF5)), Dim = new(Color.FromRgb(0xB4, 0xB4, 0xB4)),
        Accent = new(Color.FromRgb(0xF5, 0xF5, 0xF5)),
        // Cor do fundo da ilha: texto dos botões ligados (claro sobre escuro, e o contrário no tema claro).
        Back = new(Colors.Black),
        // Fundo de botões, trilhos de barra e capa vazia: a cor do texto a 20%, aparece sobre o vidro claro ou escuro.
        Track = new(Color.FromArgb(0x33, 0xF5, 0xF5, 0xF5));

    /// <summary>Recurso dinâmico da fonte do texto (Ui.WithFont, IslandWindow.xaml). FontFamily não é Freezable: o recurso não a congela.</summary>
    public const string FontKey = "IlhaFont";

    static Ui()
    {
        Debug.Assert(Dimmed(Color.FromRgb(0xF5, 0xF5, 0xF5)) == Color.FromRgb(0xB4, 0xB4, 0xB4));
        Debug.Assert(IsLight(Color.FromRgb(0xF2, 0xF2, 0xF7)) && !IsLight(Color.FromRgb(0x0A, 0x1A, 0x33)) && !IsLight(Colors.Black));
    }

    /// <summary>Cor clara (fundo do tema claro)? Pela luminância percebida.</summary>
    public static bool IsLight(Color c) => (0.299 * c.R + 0.587 * c.G + 0.114 * c.B) / 255 > 0.6;

    /// <summary>
    /// A ilha se mexe? Segue "Mostrar animações" do Windows (movimento reduzido), a não ser que o usuário peça
    /// animações sempre na aba Aparência. Lido de novo a cada Settings.Changed.
    /// </summary>
    public static bool Motion { get; private set; } = SystemParameters.ClientAreaAnimation;

    /// <summary>Aplica a fonte, as cores e o movimento das Configurações. Roda no início e a cada Settings.Changed.</summary>
    public static void ApplyTheme()
    {
        Motion = Settings.AlwaysAnimate || SystemParameters.ClientAreaAnimation;
        Text.Color = Rgb(Settings.TextColor);
        Dim.Color = Dimmed(Text.Color);
        Accent.Color = Rgb(Settings.AccentColor);
        Back.Color = Rgb(Settings.BackgroundColor);
        Track.Color = Color.FromArgb(0x33, Text.Color.R, Text.Color.G, Text.Color.B);
        var resources = Application.Current.Resources;
        // Trocar o recurso refaz o layout de tudo: só quando a fonte mudou (os sliders disparam Changed a cada passo).
        string font = Settings.FontName + ", Segoe UI";
        if ((resources[FontKey] as FontFamily)?.Source != font) resources[FontKey] = new FontFamily(font);
    }

    public static Color Rgb(int rgb) => Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);

    // Texto secundário: a mesma cor do texto, mais apagada (0xF5 vira 0xB4, como era antes).
    static Color Dimmed(Color c) => Color.FromRgb((byte)(c.R * 0.735), (byte)(c.G * 0.735), (byte)(c.B * 0.735));

    /// <summary>Faz o elemento usar a fonte escolhida nas Configurações, mudando na hora.</summary>
    public static T WithFont<T>(T element) where T : FrameworkElement
    {
        element.SetResourceReference(TextElement.FontFamilyProperty, FontKey);
        return element;
    }

    public static Brush Gray(byte v) => Frozen(new SolidColorBrush(Color.FromRgb(v, v, v)));

    // Cores de estado, iguais em toda a ilha: laranja = precisa de você/alerta, azul = trabalhando, verde = pronto/câmera,
    // vermelho = favorito/notificação. Congeladas: não seguem o tema.
    public static readonly SolidColorBrush Orange = Fixed(0xFF9F0A), Blue = Fixed(0x0A84FF), Green = Fixed(0x30D158), Red = Fixed(0xEF4444);

    static SolidColorBrush Fixed(int rgb) => Frozen(new SolidColorBrush(Rgb(rgb)));

    /// <summary>Congela e devolve o mesmo objeto (pincéis, easings fixos).</summary>
    public static T Frozen<T>(T f) where T : Freezable { f.Freeze(); return f; }

    /// <summary>Fonte dos ícones, a mesma do estilo dos botões (IslandWindow.xaml).</summary>
    public static readonly FontFamily IconFont = new("Segoe Fluent Icons, Segoe MDL2 Assets");

    /// <summary>Ícone em texto (glifo do Segoe Fluent Icons), centrado na vertical.</summary>
    public static TextBlock Glyph(string glyph, double size, Brush color) => new()
    {
        FontFamily = IconFont, FontSize = size, Text = glyph, Foreground = color, VerticalAlignment = VerticalAlignment.Center,
    };

    /// <summary>Ícone do Windows do arquivo ou pasta; sem ícone do Shell, o glifo de pasta ou de arquivo.</summary>
    public static FrameworkElement FileIcon(string path, double size, double glyphSize)
    {
        if (Native.FileIcon(path) is { } icon)
            return new Image { Width = size, Height = size, Source = icon, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        var glyph = Glyph(System.IO.Directory.Exists(path) ? "\uE8B7" : "\uE8A5", glyphSize, Text);
        glyph.HorizontalAlignment = HorizontalAlignment.Center;
        return glyph;
    }

    /// <summary>Abre arquivo, pasta, atalho ou link no programa padrão do Windows. false se nenhum programa abre.</summary>
    public static bool Open(string target)
    {
        try { Process.Start(new ProcessStartInfo(target) { UseShellExecute = true }); return true; }
        catch (System.ComponentModel.Win32Exception) { return false; }
    }

    public static TextBlock Label(double size, Brush color, FontWeight? weight = null) => new()
    {
        FontSize = size,
        Foreground = color,
        FontWeight = weight ?? FontWeights.Normal,
        TextTrimming = TextTrimming.CharacterEllipsis,
        VerticalAlignment = VerticalAlignment.Center,
    };

    /// <summary>Arco de anel de progresso num quadrado de lado <paramref name="size"/>, do topo no sentido horário (fração 0 a 1).</summary>
    public static Geometry Arc(double fraction, double size, double thickness)
    {
        double r = (size - thickness) / 2, c = size / 2;
        if (fraction >= 0.999) return new EllipseGeometry(new Point(c, c), r, r);
        if (fraction <= 0.001) return Geometry.Empty;
        double a = fraction * 2 * Math.PI;
        var end = new Point(c + r * Math.Sin(a), c - r * Math.Cos(a));
        var figure = new PathFigure { StartPoint = new Point(c, c - r), Segments = { new ArcSegment(end, new Size(r, r), 0, fraction > 0.5, SweepDirection.Clockwise, true) } };
        return new PathGeometry { Figures = { figure } };
    }

    /// <summary>"4:32" ou "1:02:03".</summary>
    public static string Clock(TimeSpan t) => t.ToString(t.TotalHours >= 1 ? @"h\:mm\:ss" : @"m\:ss");

    /// <summary>Botão no estilo dos recursos da IslandWindow. <paramref name="content"/> é um glifo do Segoe Fluent Icons, ou texto se <paramref name="text"/>.</summary>
    public static Button Button(string content, double size, Action onClick, bool text = false)
    {
        var b = new Button { Content = content, FontSize = size };
        if (text) { WithFont(b); b.Background = Track; }
        b.Click += (_, _) => onClick();
        return b;
    }

    /// <summary>Botão de texto numa fila que quebra linha (WrapPanel): a margem separa dos vizinhos.</summary>
    public static Button Chip(string text, Action onClick, double size = 12)
    {
        var b = Button(text, size, onClick, text: true);
        b.Margin = new Thickness(0, 0, 6, 4);
        return b;
    }

    /// <summary>Ligado = aceso: fundo na cor do texto, texto na cor do fundo da ilha.</summary>
    public static void Light(Button b, bool on)
    {
        b.Background = on ? Text : Track;
        b.Foreground = on ? Back : Text;
    }
}
