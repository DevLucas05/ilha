using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;

namespace Ilha;

/// <summary>
/// Ícones que se transformam entre dois estados, refeitos em WPF a partir do componente "animated state icons"
/// (React/framer-motion) que o usuário trouxe. Desenho numa caixa 40x40 esticada para o tamanho pedido.
/// Sem movimento (Ui.Motion: animações do Windows desligadas e "Animações: Sempre" desligado na aba Aparência), trocam direto.
/// </summary>
abstract class MorphIcon : Viewbox
{
    protected readonly Canvas Canvas = new() { Width = 40, Height = 40 };
    protected static readonly IEasingFunction Ease = Ui.Frozen(new CubicEase { EasingMode = EasingMode.EaseOut });

    protected MorphIcon(double size)
    {
        Width = Height = size;
        Child = Canvas;
        VerticalAlignment = VerticalAlignment.Center;
    }

    protected static Duration Time(int ms) => Ui.Motion ? TimeSpan.FromMilliseconds(ms) : TimeSpan.Zero;

    protected static void To(IAnimatable target, DependencyProperty property, double to, int ms, int delayMs = 0) =>
        target.BeginAnimation(property, new DoubleAnimation(to, Time(ms))
        {
            EasingFunction = Ease, BeginTime = TimeSpan.FromMilliseconds(Ui.Motion ? delayMs : 0),
        });

    protected static Path Stroke(string data, Brush brush, double thickness = 2.5) => new()
    {
        Data = Geometry.Parse(data), Stroke = brush, StrokeThickness = thickness,
        StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round,
    };

    /// <summary>
    /// Traço que "se desenha": um tracejado do tamanho do traço desliza de escondido para inteiro, sempre do começo.
    /// Esconder é na hora.
    /// </summary>
    protected static void Draw(Path path, double length, int ms, bool show)
    {
        double units = length / path.StrokeThickness + 1;   // o tracejado do WPF conta em espessuras; +1 cobre a ponta redonda
        // Escondido, o traço anterior termina 1 espessura antes do começo: a ponta redonda dele não encosta no desenho.
        double hidden = units + 1;
        path.StrokeDashArray = [units, units + 2];
        // Pontas redondas no tracejado, não no traço: a do traço o WPF desenha mesmo escondido (sobrava um ponto).
        path.StrokeStartLineCap = path.StrokeEndLineCap = PenLineCap.Flat;
        path.StrokeDashCap = PenLineCap.Round;
        if (show)
            path.BeginAnimation(Shape.StrokeDashOffsetProperty, new DoubleAnimation(hidden, 0, Time(ms)) { EasingFunction = Ease });
        else
        {
            path.BeginAnimation(Shape.StrokeDashOffsetProperty, null);
            path.StrokeDashOffset = hidden;
        }
    }
}

/// <summary>Play ↔ pause: o triângulo cortado ao meio vira as duas barras.</summary>
sealed class PlayPauseIcon : MorphIcon
{
    static readonly Point[][] Play = [[new(14, 10), new(22, 15), new(22, 25), new(14, 30)], [new(22, 15), new(30, 20), new(30, 20), new(22, 25)]];
    static readonly Point[][] Pause = [[new(12, 10), new(17, 10), new(17, 30), new(12, 30)], [new(23, 10), new(28, 10), new(28, 30), new(23, 30)]];
    readonly PathFigure[] _halves = new PathFigure[2];
    bool _playing;

    static PlayPauseIcon() => Debug.Assert(Play.Length == Pause.Length && Play.Concat(Pause).All(half => half.Length == 4));

    public PlayPauseIcon(double size, Brush fill) : base(size)
    {
        var geometry = new PathGeometry();
        for (int i = 0; i < 2; i++)
        {
            var figure = new PathFigure { IsClosed = true, IsFilled = true, StartPoint = Play[i][0] };
            for (int j = 1; j < 4; j++) figure.Segments.Add(new LineSegment(Play[i][j], false));
            geometry.Figures.Add(figure);
            _halves[i] = figure;
        }
        Canvas.Children.Add(new Path { Data = geometry, Fill = fill });
    }

    public bool Playing
    {
        get => _playing;
        set
        {
            if (_playing == value) return;
            _playing = value;
            var to = value ? Pause : Play;
            for (int i = 0; i < 2; i++)
            {
                Move(_halves[i], PathFigure.StartPointProperty, to[i][0]);
                for (int j = 1; j < 4; j++) Move((LineSegment)_halves[i].Segments[j - 1], LineSegment.PointProperty, to[i][j]);
            }
        }
    }

    static void Move(IAnimatable target, DependencyProperty property, Point to) =>
        target.BeginAnimation(property, new PointAnimation(to, Time(280)) { EasingFunction = Ease });
}

/// <summary>Volume ↔ mudo: as ondas somem (a segunda só aparece com volume alto) e o X entra.</summary>
sealed class VolumeIcon : MorphIcon
{
    readonly Path _wave1, _wave2, _cross;

    public VolumeIcon(double size, Brush brush) : base(size)
    {
        var body = new Path { Data = Geometry.Parse("M8 16h5l7-6v20l-7-6H8a1 1 0 01-1-1V17a1 1 0 011-1z"), Fill = brush };
        _wave1 = Stroke("M25 14.5a8 8 0 010 11", brush);
        _wave2 = Stroke("M29.5 10.5a14 14 0 010 19", brush);
        _cross = Stroke("M26 16l8 8M34 16l-8 8", brush);
        _cross.Opacity = 0;
        Canvas.Children.Add(body);
        Canvas.Children.Add(_wave1);
        Canvas.Children.Add(_wave2);
        Canvas.Children.Add(_cross);
    }

    public void Show(double level, bool muted)
    {
        To(_wave1, OpacityProperty, muted || level < 0.01 ? 0 : 1, 250);
        To(_wave2, OpacityProperty, muted || level < 0.5 ? 0 : 1, 250, 40);
        To(_cross, OpacityProperty, muted ? 1 : 0, 220);
    }
}

/// <summary>Carregando → visto: um arco girando; ao terminar, o círculo fecha e o visto se desenha.</summary>
sealed class SpinnerCheckIcon : MorphIcon
{
    readonly Path _arc, _ring, _check;
    readonly RotateTransform _spin = new(0, 20, 20);
    bool? _done;

    public SpinnerCheckIcon(double size, Brush brush) : base(size)
    {
        _ring = Stroke("M20 4a16 16 0 1 1 0 32a16 16 0 1 1 0-32", brush, 3.5);
        _ring.Opacity = 0;
        _arc = Stroke("M20 4a16 16 0 0 1 16 16", brush, 3.5);
        _arc.RenderTransform = _spin;
        _check = Stroke("M12 20l6 6 10-12", brush, 4);
        Canvas.Children.Add(_ring);
        Canvas.Children.Add(_arc);
        Canvas.Children.Add(_check);
        IsVisibleChanged += (_, _) => Spin();
    }

    public bool Done
    {
        set
        {
            if (_done == value) return;
            _done = value;
            if (value)
            {
                To(_arc, OpacityProperty, 0, 200);
                To(_ring, OpacityProperty, 1, 250);
                Draw(_check, 24.2, 380, show: true);
            }
            else
            {
                To(_arc, OpacityProperty, 1, 150);
                To(_ring, OpacityProperty, 0, 150);
                Draw(_check, 24.2, 150, show: false);
            }
            Spin();
        }
    }

    // Gira só trabalhando e na tela: escondido (a compacta mostrando a música, ilha aberta noutra aba) o relógio da
    // animação seguia pedindo quadros ao WPF. 24 por segundo bastam para um arco girando.
    void Spin()
    {
        bool on = _done == false && IsVisible && Ui.Motion;
        if (on == _spin.HasAnimatedProperties) return;
        if (!on) { _spin.BeginAnimation(RotateTransform.AngleProperty, null); return; }
        var spin = new DoubleAnimation(0, 360, TimeSpan.FromSeconds(1)) { RepeatBehavior = RepeatBehavior.Forever };
        Timeline.SetDesiredFrameRate(spin, 24);
        _spin.BeginAnimation(RotateTransform.AngleProperty, spin);
    }
}

/// <summary>Download → concluído: a seta desce para a bandeja e some; o visto se desenha no lugar.</summary>
sealed class DownloadIcon : MorphIcon
{
    readonly Path _arrow, _check;
    readonly TranslateTransform _drop = new();
    bool _done;

    public DownloadIcon(double size, Brush brush) : base(size)
    {
        Canvas.Children.Add(Stroke("M8 28v4a2 2 0 002 2h20a2 2 0 002-2v-4", brush));
        _arrow = Stroke("M20 6v18M14 18l6 6 6-6", brush);
        _arrow.RenderTransform = _drop;
        _check = Stroke("M14 22l6 6 8-10", brush);
        Draw(_check, 21.3, 0, show: false);
        Canvas.Children.Add(_arrow);
        Canvas.Children.Add(_check);
    }

    public bool Done
    {
        set
        {
            if (_done == value) return;   // o download é conferido a cada segundo: só anima na virada
            _done = value;
            To(_drop, TranslateTransform.YProperty, value ? 8 : 0, 300);
            To(_arrow, OpacityProperty, value ? 0 : 1, 250);
            Draw(_check, 21.3, value ? 350 : 150, show: value);
        }
    }
}

/// <summary>Visto que se desenha: confirmação de "copiado".</summary>
sealed class CheckIcon : MorphIcon
{
    readonly Path _check;

    public CheckIcon(double size, Brush brush) : base(size)
    {
        _check = Stroke("M10 21l7 7 13-15", brush, 3.5);
        Canvas.Children.Add(_check);
        Draw(_check, 29.7, 0, show: false);
    }

    /// <summary>Desenha de novo, do começo (cada cópia nova).</summary>
    public void Play() => Draw(_check, 29.7, 420, show: true);
}

/// <summary>Coração que enche de vermelho e dá um pulo ao favoritar.</summary>
sealed class HeartIcon : MorphIcon
{
    static readonly Color Red = Ui.Red.Color;
    readonly Path _heart;
    readonly SolidColorBrush _fill = new(Colors.Transparent), _stroke;
    readonly ScaleTransform _pop = new(1, 1, 20, 22);
    bool _on;

    public HeartIcon(double size, Color color) : base(size)
    {
        _stroke = new SolidColorBrush(color);
        _heart = new Path
        {
            Data = Geometry.Parse("M20 34s-12-7.5-12-16a7.5 7.5 0 0112-6 7.5 7.5 0 0112 6c0 8.5-12 16-12 16z"),
            Stroke = _stroke, StrokeThickness = 2.5, StrokeLineJoin = PenLineJoin.Round, Fill = _fill, RenderTransform = _pop,
        };
        Canvas.Children.Add(_heart);
    }

    public bool On
    {
        get => _on;
        set
        {
            if (_on == value) return;
            _on = value;
            var stroke = value ? Red : Ui.Text.Color;
            _fill.BeginAnimation(SolidColorBrush.ColorProperty, new ColorAnimation(value ? Red : Colors.Transparent, Time(200)));
            _stroke.BeginAnimation(SolidColorBrush.ColorProperty, new ColorAnimation(stroke, Time(200)));
            if (!value || !Ui.Motion) return;
            var pop = new DoubleAnimationUsingKeyFrames { Duration = TimeSpan.FromMilliseconds(380) };
            pop.KeyFrames.Add(new EasingDoubleKeyFrame(1.25, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(150)), Ease));
            pop.KeyFrames.Add(new EasingDoubleKeyFrame(1, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(380)), Ease));
            _pop.BeginAnimation(ScaleTransform.ScaleXProperty, pop);
            _pop.BeginAnimation(ScaleTransform.ScaleYProperty, pop);
        }
    }
}

/// <summary>Sino que balança e ganha um pontinho vermelho: notificação nova.</summary>
sealed class BellIcon : MorphIcon
{
    readonly RotateTransform _swing = new(0, 20, 6);
    readonly ScaleTransform _dot = new(0, 0, 29, 10);

    public BellIcon(double size, Brush brush) : base(size)
    {
        var bell = new Canvas { RenderTransform = _swing };
        bell.Children.Add(Stroke("M28 16a8 8 0 00-16 0c0 8-4 10-4 10h24s-4-2-4-10", brush, 2.5));
        bell.Children.Add(Stroke("M17.5 30a3 3 0 005 0", brush, 2.5));
        Canvas.Children.Add(bell);
        Canvas.Children.Add(new Ellipse { Width = 9, Height = 9, Fill = Ui.Red, RenderTransform = _dot, Margin = new Thickness(24.5, 5.5, 0, 0) });
    }

    /// <summary>Toca: balança e mostra o pontinho.</summary>
    public void Ring()
    {
        var dot = new DoubleAnimationUsingKeyFrames { Duration = Time(400) };
        dot.KeyFrames.Add(new EasingDoubleKeyFrame(1.3, KeyTime.FromPercent(0.6), Ease));
        dot.KeyFrames.Add(new EasingDoubleKeyFrame(1, KeyTime.FromPercent(1), Ease));
        _dot.BeginAnimation(ScaleTransform.ScaleXProperty, dot);
        _dot.BeginAnimation(ScaleTransform.ScaleYProperty, dot);
        if (!Ui.Motion) return;
        var swing = new DoubleAnimationUsingKeyFrames { Duration = TimeSpan.FromMilliseconds(600) };
        double[] angles = [8, -8, 6, -6, 3, 0];
        for (int i = 0; i < angles.Length; i++) swing.KeyFrames.Add(new LinearDoubleKeyFrame(angles[i], KeyTime.FromPercent((i + 1) / (double)angles.Length)));
        _swing.BeginAnimation(RotateTransform.AngleProperty, swing);
    }

    /// <summary>Sem pendências: some o pontinho.</summary>
    public void Clear() => To(_dot, ScaleTransform.ScaleXProperty, 0, 150);
}
