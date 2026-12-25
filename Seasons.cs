using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace Ilha;

/// <summary>
/// Estações animadas, como no Atoll: partículas pequenas dentro da ilha compacta, atrás do conteúdo e meio
/// transparentes. Verão: brilhos dourados piscando; outono: folhas caindo e girando; inverno: flocos de neve;
/// primavera: pétalas. Hemisfério pela latitude da cidade do clima (sem cidade: sul, como o português do Brasil).
/// 15 quadros por segundo e só com a ilha compacta: leve mesmo ligada o dia todo.
/// </summary>
sealed class SeasonLayer : Canvas
{
    public enum Season { Summer, Autumn, Winter, Spring }

    sealed class Particle
    {
        public required Shape Shape;
        public required MatrixTransform Move;
        public double X, Y, Vx, Vy, Spin, Angle, Phase;
    }

    static readonly Random Dice = new();
    static readonly TimeSpan Every = TimeSpan.FromMilliseconds(66);
    bool _running;
    readonly List<Particle> _particles = [];
    Season _season;
    Action<double>? _step;
    double _t;

    static SeasonLayer()
    {
        Debug.Assert(Of(new DateTime(2026, 12, 3), southern: true) == Season.Summer && Of(new DateTime(2026, 12, 3), southern: false) == Season.Winter);
        Debug.Assert(Of(new DateTime(2026, 4, 10), southern: true) == Season.Autumn && Of(new DateTime(2026, 9, 25), southern: true) == Season.Spring);
    }

    public SeasonLayer()
    {
        IsHitTestVisible = false;
        ClipToBounds = true;
        Opacity = 0.55;
    }

    /// <summary>Estação pelos meses inteiros (estações meteorológicas: "dezembro é verão" no Brasil).</summary>
    public static Season Of(DateTime day, bool southern)
    {
        int quarter = day.Month % 12 / 3;   // 0 = dez–fev (inverno no norte), 1 = mar–mai, 2 = jun–ago, 3 = set–nov
        var north = quarter switch { 0 => Season.Winter, 1 => Season.Spring, 2 => Season.Summer, _ => Season.Autumn };
        return !southern ? north : north switch { Season.Winter => Season.Summer, Season.Summer => Season.Winter, Season.Spring => Season.Autumn, _ => Season.Spring };
    }

    /// <summary>Liga ou desliga (compacta e com a opção ligada); ligando, refaz as partículas da estação de hoje.</summary>
    public void Run(bool on, bool southern)
    {
        if (!on) { _running = false; Frames.Stop(this); Children.Clear(); _particles.Clear(); return; }
        if (_running) return;
        _running = true;
        _season = Of(DateTime.Today, southern);
        Children.Clear();
        _particles.Clear();
        for (int i = 0; i < 9; i++) Add(spread: true);
        Frames.Run(this, _step ??= Step, Every);   // 15 por segundo, numa batida do relógio dos quadros (Frames)
    }

    void Add(bool spread)
    {
        double w = Math.Max(ActualWidth, 200), h = Math.Max(ActualHeight, 32);
        Shape shape = _season switch
        {
            Season.Winter => new Ellipse { Width = 3, Height = 3, Fill = Brushes.White },
            Season.Autumn => new Path { Data = LeafShape, Fill = Leaves[Dice.Next(Leaves.Length)] },
            Season.Spring => new Ellipse { Width = 5, Height = 3, Fill = Petal },
            _ => new Path { Data = Sparkle, Fill = Gold },
        };
        shape.RenderTransformOrigin = new Point(0.5, 0.5);
        var p = new Particle
        {
            Shape = shape, Move = new MatrixTransform(), X = Dice.NextDouble() * w, Y = spread ? Dice.NextDouble() * h : -6,
            Vx = (Dice.NextDouble() - 0.5) * 4, Vy = _season == Season.Summer ? 0 : 5 + Dice.NextDouble() * 6,
            Spin = (Dice.NextDouble() - 0.5) * 120, Phase = Dice.NextDouble() * Math.PI * 2,
        };
        shape.RenderTransform = p.Move;
        _particles.Add(p);
        Children.Add(shape);
        Place(p);
    }

    // Formas e cores congeladas e compartilhadas: o WPF não acompanha mudança nelas, e ligar as estações não relê o texto da forma.
    static readonly Geometry LeafShape = Ui.Frozen(Geometry.Parse("M0 3 C2 0 6 0 8 3 C6 6 2 6 0 3 Z")),
        Sparkle = Ui.Frozen(Geometry.Parse("M3 0 L3.7 2.3 L6 3 L3.7 3.7 L3 6 L2.3 3.7 L0 3 L2.3 2.3 Z"));
    static readonly Brush Petal = Ui.Frozen(new SolidColorBrush(Color.FromRgb(0xFF, 0xB7, 0xD5))), Gold = Ui.Frozen(new SolidColorBrush(Color.FromRgb(0xFF, 0xD6, 0x6A)));
    static readonly Brush[] Leaves = [.. new[] { Color.FromRgb(0xE8, 0x7A, 0x2E), Color.FromRgb(0xC0, 0x45, 0x2A), Color.FromRgb(0xD9, 0xA4, 0x41) }.Select(c => Ui.Frozen(new SolidColorBrush(c)))];

    void Step(double dt)
    {
        _t += dt;
        double h = ActualHeight, w = ActualWidth;
        foreach (var p in _particles)
        {
            p.X += (p.Vx + Math.Sin(_t * 1.5 + p.Phase) * 3) * dt;   // balanço de lado
            p.Y += p.Vy * dt;
            p.Angle += p.Spin * dt;
            if (_season == Season.Summer) p.Shape.Opacity = Math.Round(0.35 + 0.65 * Math.Abs(Math.Sin(_t * 1.2 + p.Phase)), 2);   // brilho piscando
            if (p.Y > h + 6) { p.Y = -6; p.X = Dice.NextDouble() * w; }
            if (p.X < -8) p.X = w + 4; else if (p.X > w + 8) p.X = -4;
            Place(p);
        }
    }

    // Posição e giro numa transformação só: Canvas.Left/Top a cada passo refaziam o layout do Canvas (9 partículas,
    // 15 vezes por segundo); a transformação só muda o desenho. Gira em volta do centro (RenderTransformOrigin) e anda.
    static void Place(Particle p)
    {
        var m = Matrix.Identity;
        m.Rotate(p.Angle);
        m.Translate(p.X, p.Y);
        p.Move.Matrix = m;
    }
}
