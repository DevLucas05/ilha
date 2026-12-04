using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;

namespace Ilha;

/// <summary>
/// Personagem ao lado da ilha compacta, como no Atoll (desenhado em código, sem imagem): os olhos seguem o cursor,
/// dança quando há som tocando, pisca, dorme quando o PC fica ocioso e muda de emoção a cada clique.
/// Quem chama é o quadro da aura (IslandWindow), que já lê o pico do som; aqui só se desenha.
/// </summary>
sealed class PetLayer : Canvas
{
    public enum Mood { Normal, Happy, Surprised, Love, Angry, Dizzy, Sleeping }
    static readonly Mood[] ClickMoods = [Mood.Happy, Mood.Surprised, Mood.Love, Mood.Angry, Mood.Dizzy];
    public const double W = 28, H = 26;
    const long SleepAfterMs = 60_000;
    static readonly Point[] EyeAt = [new(10, 15), new(18, 15)];
    static readonly Brush Heart = Frozen(Color.FromRgb(0xFF, 0x5A, 0x7A));
    static readonly Brush CatFur = Frozen(Color.FromRgb(0x2B, 0x2B, 0x30));

    readonly Path _body = new() { StrokeThickness = 1 };
    readonly Ellipse[] _whites = [Eye(3.2, 3.6, Brushes.White), Eye(3.2, 3.6, Brushes.White)];
    readonly Ellipse[] _pupils = [Eye(1.8, 1.8, Brushes.Black), Eye(1.8, 1.8, Brushes.Black)];
    readonly Path[] _glyphs = [Glyph(), Glyph()];
    readonly Path _mouth = new() { StrokeThickness = 1.2, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round };
    readonly Path _brows = new() { StrokeThickness = 1.3, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round };
    readonly TextBlock _z = new() { Text = "z", FontSize = 9, FontWeight = FontWeights.SemiBold, IsHitTestVisible = false };
    readonly ScaleTransform _squash = new(1, 1, W / 2, H);
    readonly TranslateTransform _hop = new();
    readonly Stopwatch _clock = Stopwatch.StartNew();
    Mood _mood = (Mood)(-1);
    Mood _clicked;
    long _clickedUntil, _nextBlink = 3000, _frame;
    int _clicks;
    double _phase;
    string _kind = "";
    bool _blinking;
    Brush _face = Brushes.White;   // boca, sobrancelhas e olhos fechados: claro no gato escuro, escuro na bolinha colorida

    static PetLayer()
    {
        // Olho olhando para a direita: a pupila vai para a direita, sem sair do branco do olho.
        var p = PupilOffset(new Point(10, 15), new Point(200, 15));
        Debug.Assert(p.X > 1 && Math.Abs(p.Y) < 0.01 && p.Length <= 1.5);
        Debug.Assert(PupilOffset(new Point(10, 15), new Point(10, 15)).Length == 0);
        // Clique vale 2,5 s e acorda; depois, ocioso dorme e mexendo fica normal.
        Debug.Assert(Pick(100, 2600, Mood.Love, 90_000) == Mood.Love && Pick(3000, 2600, Mood.Love, 90_000) == Mood.Sleeping);
        Debug.Assert(Pick(3000, 2600, Mood.Love, 500) == Mood.Normal);
        // Sem som fica parado; no alto do pulo sobe 4 px sem achatar; no chão achata.
        Debug.Assert(Dance(1, 0) == (0, 1) && Dance(Math.PI / 2, 1) == (-4, 1) && Dance(0, 1).Squash < 1);
    }

    public PetLayer()
    {
        Width = W;
        Height = H;
        RenderTransform = new TransformGroup { Children = { _squash, _hop } };
        Children.Add(_body);
        for (int i = 0; i < 2; i++) { Children.Add(_whites[i]); Children.Add(_pupils[i]); Children.Add(_glyphs[i]); }
        Children.Add(_mouth);
        Children.Add(_brows);
        Children.Add(_z);
        _z.Foreground = Ui.Dim;
        Cursor = Cursors.Hand;
        System.Windows.Automation.AutomationProperties.SetName(this, L.T("Personagem"));
        ToolTip = L.T("Clique para mudar a emoção");
        MouseLeftButtonDown += (_, e) =>
        {
            e.Handled = true;
            _clicked = ClickMoods[_clicks++ % ClickMoods.Length];
            _clickedUntil = _clock.ElapsedMilliseconds + 2500;
            _phase = 0;
        };
    }

    // Canvas não aparece para leitores de tela; com isto o personagem aparece, com a emoção em ItemStatus.
    protected override System.Windows.Automation.Peers.AutomationPeer OnCreateAutomationPeer() =>
        new System.Windows.Automation.Peers.FrameworkElementAutomationPeer(this);

    /// <summary>"" (nenhum), "Bolinha" ou "Gato".</summary>
    public string Kind
    {
        get => _kind;
        set
        {
            _kind = value;
            Visibility = value == "" ? Visibility.Collapsed : Visibility.Visible;
            var round = new EllipseGeometry(new Point(14, 16), 12, 9.5);
            _body.Data = value == "Gato"
                ? new CombinedGeometry(GeometryCombineMode.Union, round,
                    Geometry.Parse("M 3,12 L 5,2 L 12,8 Z M 16,8 L 23,2 L 25,12 Z"))
                : round;
            _body.Fill = value == "Gato" ? CatFur : Ui.Accent;
            _body.Stroke = Ui.Track;
            _face = value == "Gato" ? Brushes.White : Brushes.Black;
            _mouth.Stroke = _brows.Stroke = _face;
            _mood = (Mood)(-1);   // redesenha o rosto com a cor nova
        }
    }

    /// <summary>A emoção agora: a do clique (2,5 s, acorda quem dorme), dormindo (PC ocioso há 1 min) ou normal.</summary>
    static Mood Pick(long now, long clickedUntil, Mood clicked, long idleMs) =>
        now < clickedUntil ? clicked : idleMs > SleepAfterMs ? Mood.Sleeping : Mood.Normal;

    /// <summary>Pulo da dança: altura (negativa = para cima) e achatado, pela fase do ritmo e a energia (0 a 1).</summary>
    static (double Bounce, double Squash) Dance(double phase, double energy)
    {
        double s = Math.Abs(Math.Sin(phase));
        return (-Math.Round(s * 4 * energy, 1), Math.Round(1 - (1 - s) * 0.12 * energy, 2));   // achata ao tocar o chão
    }

    /// <summary>Um quadro (~30 por segundo): som de 0 a 1, cursor em pixels da tela, tempo sem mexer no PC.</summary>
    public void Frame(double level, Point cursorScreen, long idleMs, bool motion)
    {
        if (Visibility != Visibility.Visible || Opacity < 0.01 || PresentationSource.FromVisual(this) == null) return;
        long now = _clock.ElapsedMilliseconds;
        _frame++;
        var mood = Pick(now, _clickedUntil, _clicked, idleMs);
        if (mood != _mood) { _mood = mood; Draw(mood); }

        // Olhos seguem o cursor (só abertos e normais/bravos).
        if (mood is Mood.Normal or Mood.Angry)
        {
            var cursor = PointFromScreen(cursorScreen);
            for (int i = 0; i < 2; i++)
            {
                var o = PupilOffset(EyeAt[i], cursor);
                Place(_pupils[i], EyeAt[i].X + Math.Round(o.X, 1), EyeAt[i].Y + Math.Round(o.Y, 1));
            }
            // Pisca de vez em quando: o olho achata por ~120 ms.
            bool blink = motion && now >= _nextBlink;
            if (now >= _nextBlink + 120) _nextBlink = now + Random.Shared.Next(2500, 6000);
            if (blink != _blinking)
            {
                _blinking = blink;
                foreach (var w in _whites) w.RenderTransform = blink ? new ScaleTransform(1, 0.15, w.Width / 2, w.Height / 2) : Transform.Identity;
                foreach (var p in _pupils) p.Visibility = blink ? Visibility.Hidden : Visibility.Visible;
            }
        }

        // Dança: pula no ritmo (~2 por segundo) com a altura do som; clique dá um pulinho.
        double bounce = 0, squash = 1;
        if (motion && mood != Mood.Sleeping)
        {
            double energy = now < _clickedUntil ? Math.Max(0.6, level) : level > 0.04 ? Math.Min(1, level * 1.6) : 0;
            if (energy > 0)
            {
                _phase += 0.033 * 2 * Math.PI * 2;
                (bounce, squash) = Dance(_phase, energy);
            }
        }
        if (_hop.Y != bounce) _hop.Y = bounce;
        if (_squash.ScaleY != squash) _squash.ScaleY = squash;

        // Dormindo: um "z" sobe e some, devagar (8 quadros por segundo bastam).
        if (mood == Mood.Sleeping && motion && _frame % 4 == 0)
        {
            double t = now % 2400 / 2400.0;
            SetLeft(_z, 21 + t * 4);
            SetTop(_z, 4 - t * 9);
            _z.Opacity = Math.Round(1 - t, 2);
        }
    }

    /// <summary>Quanto a pupila anda na direção do cursor: até 1,4 px, menos quando o cursor está perto.</summary>
    static Vector PupilOffset(Point eye, Point cursor)
    {
        var d = cursor - eye;
        if (d.Length < 0.001) return default;
        d.Normalize();
        return d * Math.Min(1.4, (cursor - eye).Length / 30);
    }

    void Draw(Mood mood)
    {
        bool open = mood is Mood.Normal or Mood.Angry or Mood.Surprised;
        for (int i = 0; i < 2; i++)
        {
            var at = EyeAt[i];
            double r = mood == Mood.Surprised ? 4 : 3.2;
            _whites[i].Width = r * 2;
            _whites[i].Height = mood == Mood.Surprised ? r * 2 : 7.2;
            _whites[i].RenderTransform = Transform.Identity;
            _blinking = false;
            Place(_whites[i], at.X, at.Y);
            Place(_pupils[i], at.X, at.Y);
            _whites[i].Visibility = _pupils[i].Visibility = open ? Visibility.Visible : Visibility.Hidden;
            _glyphs[i].Data = open ? null : Geometry.Parse(EyeGlyph(mood, at, mirrored: i == 1));
            _glyphs[i].Fill = mood == Mood.Love ? Heart : null;
            _glyphs[i].Stroke = mood == Mood.Love ? Heart : _face;
        }
        _mouth.Data = Geometry.Parse(mood switch
        {
            Mood.Surprised => "M 14,20.2 m -1.3,0 a 1.3,1.5 0 1 0 2.6,0 a 1.3,1.5 0 1 0 -2.6,0",
            Mood.Angry => "M 12,21 Q 14,19.6 16,21",
            Mood.Dizzy => "M 11.5,20.5 Q 12.75,19.5 14,20.5 Q 15.25,21.5 16.5,20.5",
            Mood.Sleeping => "M 13.2,20.3 L 14.8,20.3",
            _ => "M 12,19.6 Q 14,21.4 16,19.6",
        });
        _brows.Data = mood == Mood.Angry ? Geometry.Parse("M 7,10 L 12,11.6 M 21,10 L 16,11.6") : null;
        System.Windows.Automation.AutomationProperties.SetItemStatus(this, L.T(mood switch
        {
            Mood.Happy => "feliz", Mood.Surprised => "surpreso", Mood.Love => "apaixonado", Mood.Angry => "bravo",
            Mood.Dizzy => "tonto", Mood.Sleeping => "dormindo", _ => "normal",
        }));
        _z.Visibility = mood == Mood.Sleeping ? Visibility.Visible : Visibility.Hidden;
        SetLeft(_z, 21);
        SetTop(_z, 2);
        _z.Opacity = 1;
    }

    static string EyeGlyph(Mood mood, Point c, bool mirrored)
    {
        string P(double dx, double dy) => $"{(c.X + dx).ToString(System.Globalization.CultureInfo.InvariantCulture)},{(c.Y + dy).ToString(System.Globalization.CultureInfo.InvariantCulture)}";
        return mood switch
        {
            Mood.Happy => $"M {P(-2.8, 1)} Q {P(0, -2.6)} {P(2.8, 1)}",
            Mood.Love => $"M {P(0, 2.6)} C {P(-4.2, -0.4)} {P(-2, -3.6)} {P(0, -1.2)} C {P(2, -3.6)} {P(4.2, -0.4)} {P(0, 2.6)} Z",
            Mood.Dizzy => $"M {P(-2.2, -2.2)} L {P(2.2, 2.2)} M {P(2.2, -2.2)} L {P(-2.2, 2.2)}",
            Mood.Sleeping => $"M {P(-2.8, 0)} Q {P(0, 2)} {P(2.8, 0)}",
            _ => $"M {P(mirrored ? 2 : -2, 0)} L {P(mirrored ? -2 : 2, 0)}",
        };
    }

    static void Place(FrameworkElement e, double cx, double cy)
    {
        SetLeft(e, cx - e.Width / 2);
        SetTop(e, cy - e.Height / 2);
    }

    static Ellipse Eye(double rx, double ry, Brush fill) => new() { Width = rx * 2, Height = ry * 2, Fill = fill, IsHitTestVisible = false };

    static Path Glyph() => new() { StrokeThickness = 1.4, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, IsHitTestVisible = false };

#if DEBUG
    /// <summary>Teste visual: uma linha por personagem, uma coluna por emoção, 4× maior, fundo escuro como a ilha.</summary>
    public static void RenderSheet(string path)
    {
        var moods = Enum.GetValues<Mood>();
        var grid = new System.Windows.Controls.Primitives.UniformGrid { Columns = moods.Length, Background = new SolidColorBrush(Color.FromRgb(0x30, 0x30, 0x34)) };
        foreach (var kind in new[] { "Bolinha", "Gato" })
            foreach (var mood in moods)
            {
                var pet = new PetLayer { Kind = kind, Margin = new Thickness(6) };
                pet._mood = mood;
                pet.Draw(mood);
                if (mood == Mood.Normal) { Place(pet._pupils[0], EyeAt[0].X + 1.4, EyeAt[0].Y); Place(pet._pupils[1], EyeAt[1].X + 1.4, EyeAt[1].Y); }
                grid.Children.Add(pet);
            }
        var root = new Viewbox { Width = moods.Length * 40 * 4, Child = grid };
        root.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        root.Arrange(new Rect(root.DesiredSize));
        var bitmap = new System.Windows.Media.Imaging.RenderTargetBitmap((int)root.ActualWidth, (int)root.ActualHeight, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(root);
        var png = new System.Windows.Media.Imaging.PngBitmapEncoder { Frames = { System.Windows.Media.Imaging.BitmapFrame.Create(bitmap) } };
        using var file = System.IO.File.Create(path);
        png.Save(file);
    }
#endif

    static Brush Frozen(Color c)
    {
        var b = new SolidColorBrush(c);
        b.Freeze();
        return b;
    }
}
