using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;

namespace Ilha;

/// <summary>
/// Personagem ao lado da ilha compacta, desenhado em código (sem imagem). O jeito lembra o Mochi do coucou, com
/// desenhos próprios: os olhos seguem o cursor; o mouse em cima arregala os olhos (e, demorando, ele se apaixona);
/// clicar amassa e ele fica bravo, três cliques rápidos deixam tonto; Claude esperando você (ou o timer acabando)
/// deixa ele atento, pulando com um "!" (acorda se estiver dormindo). Dança com o som, pisca, dorme com o PC ocioso e,
/// quando você volta, acorda feliz com um pulinho. Quem chama é o quadro da aura (IslandWindow).
/// </summary>
sealed class PetLayer : Canvas
{
    public enum Mood { Normal, Happy, Surprised, Love, Angry, Dizzy, Sleeping, Alert }

    internal enum Move { Hop, Float, Shuffle }   // dança: pula, flutua, anda de lado

    /// <summary>
    /// Um personagem: partes do corpo (unidas), cor, enfeite opcional de outra cor e o jeito de dançar. O rosto é o
    /// mesmo de todos (olhos em 10,15 e 18,15; boca perto de 14,20); DarkFace = boca e sobrancelhas pretas.
    /// </summary>
    internal sealed record Character(string Id, string Name, string[] Body, Color Fill, bool DarkFace,
        string? Extra = null, Color? ExtraFill = null, Move Dance = Move.Hop, bool Accent = false, bool Shine = false, bool Antenna = false,
        bool Image = false);   // Image: a animação importada (PetImage) no lugar do desenho

    /// <summary>Na ordem da escolha. Id é o que fica salvo (Settings.Pet): Bolinha e Gato mantêm os de antes.</summary>
    internal static readonly Character[] Characters =
    [
        new("Bolinha", "Bolinha", ["M 2,16 A 12,9.5 0 1 0 26,16 A 12,9.5 0 1 0 2,16 Z"], Colors.White, DarkFace: true, Accent: true),
        new("Gato", "Gato", ["M 2,16 A 12,9.5 0 1 0 26,16 A 12,9.5 0 1 0 2,16 Z", "M 3,12 L 5,2 L 12,8 Z", "M 16,8 L 23,2 L 25,12 Z"],
            Color.FromRgb(0x2B, 0x2B, 0x30), DarkFace: false),
        new("Gota", "Gota", ["M 14,1.5 C 17.5,7 23.5,10.5 23.5,16 A 9.5,9.5 0 0 1 4.5,16 C 4.5,10.5 10.5,7 14,1.5 Z"],
            Color.FromRgb(0x64, 0xD2, 0xFF), DarkFace: true, Shine: true),
        new("Fantasma", "Fantasminha", ["M 4,25 L 4,13 A 10,10 0 0 1 24,13 L 24,25 Q 20.67,21.5 17.33,25 Q 14,21.5 10.67,25 Q 7.33,21.5 4,25 Z"],
            Color.FromRgb(0xF2, 0xF2, 0xF7), DarkFace: true, Dance: Move.Float),
        new("Robo", "Robô", ["M 9,8 L 19,8 A 5,5 0 0 1 24,13 L 24,20 A 5,5 0 0 1 19,25 L 9,25 A 5,5 0 0 1 4,20 L 4,13 A 5,5 0 0 1 9,8 Z", "M 13.2,8.5 L 13.2,4 L 14.8,4 L 14.8,8.5 Z"],
            Color.FromRgb(0xA1, 0xA1, 0xA6), DarkFace: true, Extra: "M 12,2.8 A 2,2 0 1 0 16,2.8 A 2,2 0 1 0 12,2.8 Z", Antenna: true),
        new("Caranguejo", "Caranguejo",
            ["M 4,18 A 10,7 0 1 0 24,18 A 10,7 0 1 0 4,18 Z", "M 1,7.5 A 3,3 0 1 0 7,7.5 A 3,3 0 1 0 1,7.5 Z", "M 21,7.5 A 3,3 0 1 0 27,7.5 A 3,3 0 1 0 21,7.5 Z",
             "M 4.5,9.5 L 8,13.5 L 9.6,12.4 L 6.2,8.6 Z", "M 23.5,9.5 L 20,13.5 L 18.4,12.4 L 21.8,8.6 Z",
             "M 6,22 L 2.6,25 L 3.6,25.8 L 7.2,22.8 Z", "M 22,22 L 25.4,25 L 24.4,25.8 L 20.8,22.8 Z"],
            Color.FromRgb(0xFF, 0x6B, 0x4A), DarkFace: true, Dance: Move.Shuffle),
        new("Polvo", "Polvo",
            ["M 4,15 A 10,10 0 0 1 24,15 L 24,19 L 4,19 Z",
             "M 4,18 L 24,18 L 24.5,20 Q 26,24 22.5,24.5 Q 21.5,21 19.5,22.5 Q 18.5,26 15.5,25 Q 14.5,21.5 12.5,22.5 Q 11.5,26 8.5,25 Q 7.5,21.5 5.5,23.5 Q 2,24 3.5,20 Z"],
            Color.FromRgb(0xBF, 0x5A, 0xF2), DarkFace: false),
        new("Broto", "Broto", ["M 6,14 L 22,14 L 20,25 L 8,25 Z", "M 5,12 L 23,12 L 23,15 L 5,15 Z"],
            Color.FromRgb(0xD9, 0x82, 0x4A), DarkFace: true,
            Extra: "M 13.4,12 L 13.4,7 L 14.6,7 L 14.6,12 Z M 14,8.5 Q 8,2 4.5,5.5 Q 8.5,10.5 14,8.5 Z M 14,7.5 Q 19,0.5 23.5,3.5 Q 19.5,9 14,7.5 Z",
            ExtraFill: Color.FromRgb(0x30, 0xD1, 0x58)),
        new(PetImage.Id, "Próprio", [], Colors.Transparent, DarkFace: true, Image: true),
    ];

    public const double W = 28, H = 26;
    const long SleepAfterMs = 60_000, ClickMs = 1500, DizzyMs = 3000, TripleClickMs = 1200, LoveAfterMs = 2000;
    static readonly Point[] EyeAt = [new(10, 15), new(18, 15)];
    static readonly Brush Heart = Ui.Frozen(new SolidColorBrush(Color.FromRgb(0xFF, 0x5A, 0x7A)));
    static readonly Brush AlertColor = Ui.Orange;

    readonly Path _body = new() { StrokeThickness = 1 }, _extra = new() { IsHitTestVisible = false };
    readonly Ellipse _shine = new() { Width = 2.6, Height = 4.2, Fill = Brushes.White, Opacity = 0.55, IsHitTestVisible = false };
    readonly Ellipse[] _whites = [Eye(3.2, 3.6, Brushes.White), Eye(3.2, 3.6, Brushes.White)];
    readonly Ellipse[] _pupils = [Eye(1.8, 1.8, Brushes.Black), Eye(1.8, 1.8, Brushes.Black)];
    readonly Path[] _glyphs = [Glyph(), Glyph()];
    readonly Path _mouth = new() { StrokeThickness = 1.2, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round };
    readonly Path _brows = new() { StrokeThickness = 1.3, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round };
    readonly TextBlock _z = new() { Text = "z", FontSize = 9, FontWeight = FontWeights.SemiBold, IsHitTestVisible = false };
    readonly TextBlock _bang = new() { Text = "!", FontSize = 11, FontWeight = FontWeights.Bold, IsHitTestVisible = false };
    readonly ScaleTransform _squash = new(1, 1, W / 2, H);
    readonly TranslateTransform _hop = new();
    readonly Stopwatch _clock = Stopwatch.StartNew();
    // Personagem próprio: o quadro da animação e, por cima, a camada dos olhos, que anda na direção do mouse.
    readonly Image _sprite = new() { Width = W, Height = H }, _eyes = new() { Width = W, Height = H, IsHitTestVisible = false };
    readonly TranslateTransform _gaze = new();
    PetImage.Frame[]? _still, _click;
    PetImage.Frame? _shown;
    int _rest;                // quadro parado (o primeiro com olhos): emoções de olho desenhado e sem animações
    long _clickStart = -1, _stillMs, _clickMs;
    Character? _character;
    string? _kind;
    Point _cursorSeen;
    long _zAt, _busyUntil;
    Mood _mood = (Mood)(-1), _override;
    long _overrideUntil, _nextBlink = 3000, _hoverSince = -1;
    readonly List<long> _clicks = [];
    double _phase, _squeeze;
    bool _blinking, _alert;
    Brush _face = Brushes.White;

    static PetLayer()
    {
        // Olho olhando para a direita: a pupila vai para a direita, sem sair do branco do olho.
        var p = PupilOffset(new Point(10, 15), new Point(200, 15));
        Debug.Assert(p.X > 1 && Math.Abs(p.Y) < 0.01 && p.Length <= 1.5);
        Debug.Assert(PupilOffset(new Point(10, 15), new Point(10, 15)).Length == 0);
        // Prioridade: o que o clique ou a ilha pediram > atento > mouse em cima (curioso, depois apaixonado) > dormindo > normal.
        Debug.Assert(Pick(100, 2000, Mood.Dizzy, alert: true, hoverMs: -1, idleMs: 90_000) == Mood.Dizzy);
        Debug.Assert(Pick(3000, 2000, Mood.Dizzy, alert: true, hoverMs: -1, idleMs: 90_000) == Mood.Alert);   // acorda para avisar
        Debug.Assert(Pick(3000, 0, Mood.Normal, alert: false, hoverMs: 500, idleMs: 0) == Mood.Surprised);
        Debug.Assert(Pick(3000, 0, Mood.Normal, alert: false, hoverMs: 2500, idleMs: 0) == Mood.Love);
        Debug.Assert(Pick(3000, 0, Mood.Normal, alert: false, hoverMs: -1, idleMs: 90_000) == Mood.Sleeping);
        // Três cliques em 1,2 s: tonto; dois: bravo.
        Debug.Assert(ClickMood([0, 400]) == Mood.Angry && ClickMood([0, 400, 900]) == Mood.Dizzy && ClickMood([0, 400, 1500]) == Mood.Angry);
        // Sem som fica parado; no alto do pulo sobe 4 px sem achatar; no chão achata.
        Debug.Assert(Dance(1, 0) == (0, 1) && Dance(Math.PI / 2, 1) == (-4, 1) && Dance(0, 1).Squash < 1);
        Debug.Assert(Characters.Select(c => c.Id).Distinct().Count() == Characters.Length);
    }

    public PetLayer()
    {
        Width = W;
        Height = H;
        RenderTransform = new TransformGroup { Children = { _squash, _hop } };
        RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.HighQuality);
        _eyes.RenderTransform = _gaze;
        Children.Add(_sprite);
        Children.Add(_eyes);
        Children.Add(_body);
        Children.Add(_extra);
        Children.Add(_shine);
        SetLeft(_shine, 8);
        SetTop(_shine, 9);
        for (int i = 0; i < 2; i++) { Children.Add(_whites[i]); Children.Add(_pupils[i]); Children.Add(_glyphs[i]); }
        Children.Add(_mouth);
        Children.Add(_brows);
        Children.Add(_z);
        Children.Add(_bang);
        _z.Foreground = Ui.Dim;
        _bang.Foreground = AlertColor;
        _bang.Visibility = Visibility.Hidden;
        Cursor = Cursors.Hand;
        System.Windows.Automation.AutomationProperties.SetName(this, L.T("Personagem"));
        ToolTip = L.T("Clique e ele reage; três cliques rápidos deixam tonto");
        MouseEnter += (_, _) => _hoverSince = _clock.ElapsedMilliseconds;
        MouseLeave += (_, _) => _hoverSince = -1;
        MouseLeftButtonDown += (_, e) =>
        {
            e.Handled = true;
            long now = _clock.ElapsedMilliseconds;
            // Próprio: o clique toca a animação dele (de novo a cada clique); sem ela, só amassa.
            if (_character is { Image: true }) { if (_click != null) _clickStart = now; else _squeeze = 1; return; }
            _clicks.Add(now);
            _clicks.RemoveAll(t => now - t > TripleClickMs);
            var mood = ClickMood(_clicks);
            Set(mood, mood == Mood.Dizzy ? DizzyMs : ClickMs);
            if (mood == Mood.Dizzy) _clicks.Clear();
            _squeeze = 1;   // amassa e volta
        };
    }

    // Canvas não aparece para leitores de tela; com isto o personagem aparece, com a emoção em ItemStatus.
    protected override System.Windows.Automation.Peers.AutomationPeer OnCreateAutomationPeer() =>
        new System.Windows.Automation.Peers.FrameworkElementAutomationPeer(this);

    /// <summary>Id de um dos <see cref="Characters"/>, ou "" (nenhum).</summary>
    public string Kind
    {
        set
        {
            // A ilha reaplica a cada Settings.Changed (os sliders da Aparência disparam a cada passo): o mesmo desenho não
            // refaz o corpo (a união das partes é cara de desenhar). O próprio sempre confere: pode ter sido importado de novo.
            if (value == _kind && value != PetImage.Id) return;
            _kind = value;
            _character = Characters.FirstOrDefault(c => c.Id == value);
            (_still, _click) = _character is { Image: true } ? (PetImage.Load("parado"), PetImage.Load("clique")) : (null, null);
            if (_still is { Length: 0 }) _still = null;
            if (_character is { Image: true } && _still == null) _character = null;   // próprio ainda não importado: como nenhum
            Visibility = _character == null ? Visibility.Collapsed : Visibility.Visible;
            if (_character is not { } c) return;
            _sprite.Visibility = _eyes.Visibility = c.Image ? Visibility.Visible : Visibility.Collapsed;
            _body.Visibility = _extra.Visibility = _mouth.Visibility = _brows.Visibility = c.Image ? Visibility.Collapsed : Visibility.Visible;
            _mood = (Mood)(-1);
            if (_still != null)
            {
                _rest = Math.Max(0, Array.FindIndex(_still, f => f.EyeAt != null));
                (_stillMs, _clickMs, _clickStart) = (_still.Sum(f => f.Ms), _click?.Sum(f => f.Ms) ?? 0, -1);
                _shine.Visibility = Visibility.Collapsed;
                _face = Brushes.Black;   // olho de coração, fechado, tonto: por cima do rosto
                Show(_still[_rest]);
                return;
            }
            _body.Data = Ui.Frozen(c.Body.Select(Geometry.Parse).Aggregate((a, b) => new CombinedGeometry(GeometryCombineMode.Union, a, b)));
            _body.Fill = c.Accent ? Ui.Accent : Ui.Frozen(new SolidColorBrush(c.Fill));
            _body.Stroke = Ui.Track;
            _extra.Data = c.Extra == null ? null : Geometry.Parse(c.Extra);
            _extra.Fill = c.ExtraFill is { } extra ? Ui.Frozen(new SolidColorBrush(extra)) : Ui.Accent;
            _shine.Visibility = c.Shine ? Visibility.Visible : Visibility.Collapsed;
            _face = c.DarkFace ? Brushes.Black : Brushes.White;
            _mouth.Stroke = _brows.Stroke = _face;
            _mood = (Mood)(-1);   // redesenha o rosto com a cor nova
        }
    }

    void Set(Mood mood, long ms)
    {
        _override = mood;
        _overrideUntil = _clock.ElapsedMilliseconds + ms;
    }

    /// <summary>Dois cliques rápidos: bravo; o terceiro em 1,2 s: tonto.</summary>
    static Mood ClickMood(List<long> recent) => recent.Count >= 3 && recent[^1] - recent[^3] <= TripleClickMs ? Mood.Dizzy : Mood.Angry;

    /// <summary>A emoção agora, da mais forte para a mais fraca.</summary>
    static Mood Pick(long now, long overrideUntil, Mood overrideMood, bool alert, long hoverMs, long idleMs) =>
        now < overrideUntil ? overrideMood
        : alert ? Mood.Alert
        : hoverMs >= LoveAfterMs ? Mood.Love
        : hoverMs >= 0 ? Mood.Surprised
        : idleMs > SleepAfterMs ? Mood.Sleeping
        : Mood.Normal;

    /// <summary>Pulo da dança: altura (negativa = para cima) e achatado, pela fase do ritmo e a energia (0 a 1).</summary>
    static (double Bounce, double Squash) Dance(double phase, double energy)
    {
        double s = Math.Abs(Math.Sin(phase));
        return (-Math.Round(s * 4 * energy, 1), Math.Round(1 - (1 - s) * 0.12 * energy, 2));   // achata ao tocar o chão
    }

    /// <summary>
    /// Um quadro: som de 0 a 1, cursor em pixels da tela, tempo sem mexer no PC, se há movimento e se algo urgente pede
    /// atenção (Claude esperando, fim do timer). Devolve se o próximo quadro precisa vir logo (~30 por segundo: dançando,
    /// pulando, amassado, o cursor andando, piscando, animação importada tocando); parado (dormindo, olhando o cursor
    /// quieto) 10 por segundo bastam, e a ilha desenha um terço dos quadros.
    /// </summary>
    public bool Frame(double level, Point cursorScreen, long idleMs, bool motion, bool alert)
    {
        // IsVisible já diz se está numa janela na tela (antes, PresentationSource.FromVisual subia a árvore a cada quadro).
        if (_character is not { } c || Opacity < 0.01 || !IsVisible) return false;
        long now = _clock.ElapsedMilliseconds;
        // O cursor andou: os olhos acompanham suave por mais um tempo (o primeiro passo chega com até 100 ms).
        if (cursorScreen != _cursorSeen) { _cursorSeen = cursorScreen; _busyUntil = now + 400; }
        if (alert != _alert) { _alert = alert; if (c.Antenna) _extra.Fill = alert ? AlertColor : Ui.Accent; }
        var mood = Pick(now, _overrideUntil, _override, alert, _hoverSince < 0 ? -1 : now - _hoverSince, idleMs);
        // Você voltou: quem dormia acorda feliz, com um pulinho.
        if (_mood == Mood.Sleeping && mood == Mood.Normal) { Set(Mood.Happy, 1200); mood = Mood.Happy; _phase = 0; }
        if (mood != _mood) { _mood = mood; Draw(mood); }

        // Olhos seguem o cursor (abertos: normal, bravo, curioso, atento).
        if (c.Image) Animate(mood, now, motion, cursorScreen);
        else if (mood is Mood.Normal or Mood.Angry or Mood.Surprised or Mood.Alert)
        {
            var cursor = PointFromScreen(cursorScreen);
            for (int i = 0; i < 2; i++)
            {
                var o = PupilOffset(EyeAt[i], cursor);
                Place(_pupils[i], EyeAt[i].X + Math.Round(o.X, 1), EyeAt[i].Y + Math.Round(o.Y, 1));
            }
            // Pisca de vez em quando (só no normal): o olho achata por ~120 ms.
            bool blink = motion && mood == Mood.Normal && now >= _nextBlink;
            if (now >= _nextBlink + 120) _nextBlink = now + Random.Shared.Next(2500, 6000);
            if (blink != _blinking)
            {
                _blinking = blink;
                foreach (var w in _whites) w.RenderTransform = blink ? new ScaleTransform(1, 0.15, w.Width / 2, w.Height / 2) : Transform.Identity;
                foreach (var p in _pupils) p.Visibility = blink ? Visibility.Hidden : Visibility.Visible;
            }
        }

        // Movimento: dança com o som; clique, oi e alerta dão pulinhos; o fantasma sempre flutua.
        double x = 0, y = 0, squash = 1;
        if (motion && mood != Mood.Sleeping)
        {
            double energy = now < _overrideUntil && _override is Mood.Happy or Mood.Angry ? Math.Max(0.6, level)
                : mood == Mood.Alert ? 0.7 : level > 0.04 ? Math.Min(1, level * 1.6) : 0;
            if (energy > 0 || c.Dance == Move.Float) _phase += 0.033 * 2 * Math.PI * (mood == Mood.Alert ? 1.5 : 2);
            switch (c.Dance)
            {
                case Move.Float: y = -Math.Round(1.5 + Math.Sin(_phase * 0.5) * (1.5 + 2 * energy), 1); break;
                case Move.Shuffle when energy > 0: x = Math.Round(Math.Sin(_phase) * 2.5 * energy, 1); (y, _) = Dance(_phase * 2, energy * 0.3); break;
                default: if (energy > 0) (y, squash) = Dance(_phase, energy); break;
            }
        }
        // Amassado do clique: achata e alarga, e volta em ~300 ms.
        if (_squeeze > 0.01) { squash = Math.Min(squash, 1 - 0.25 * _squeeze); _squeeze *= 0.8; }
        if (_hop.X != x) _hop.X = x;
        if (_hop.Y != y) _hop.Y = y;
        if (_squash.ScaleY != squash) { _squash.ScaleY = squash; _squash.ScaleX = Math.Round(1 + (1 - squash) * 0.6, 2); }

        // Atento: um "!" pula em cima da cabeça.
        if (mood == Mood.Alert) SetTop(_bang, -9 + Math.Round(Math.Abs(Math.Sin(_phase)) * -2, 1));

        // Dormindo: um "z" sobe e some, devagar (8 quadros por segundo bastam; pelo relógio, rode a 30 ou a 10).
        if (mood == Mood.Sleeping && motion && now - _zAt >= 120)
        {
            _zAt = now;
            double t = now % 2400 / 2400.0;
            SetLeft(_z, 21 + t * 4);
            SetTop(_z, 4 - t * 9);
            _z.Opacity = Math.Round(1 - t, 2);
        }
        return now < _busyUntil || _squeeze > 0.01 || now < _overrideUntil || _blinking
            || motion && Busy(c, mood, level, now);
    }

    /// <summary>Com movimento: algo se mexe sozinho agora, ou uma piscada vem aí (começa e termina na hora).</summary>
    bool Busy(Character c, Mood mood, double level, long now) => mood switch
    {
        Mood.Sleeping => false,
        Mood.Alert => true,
        _ when c.Image => _clickStart >= 0 || _still!.Length > 1 && mood is Mood.Normal or Mood.Angry or Mood.Surprised,
        _ => c.Dance == Move.Float || level > 0.04 || mood == Mood.Normal && now >= _nextBlink - 150,
    };

    /// <summary>Quanto a pupila anda na direção do cursor: até <paramref name="max"/> px, menos quando o cursor está perto.</summary>
    static Vector PupilOffset(Point eye, Point cursor, double max = 1.4)
    {
        var d = cursor - eye;
        if (d.Length < 0.001) return default;
        d.Normalize();
        return d * Math.Min(max, (cursor - eye).Length / 30);
    }

    /// <summary>
    /// Próprio: o quadro da vez (o do clique, enquanto toca, senão o da animação parada, em volta) e a camada dos olhos
    /// deslocada para o cursor. Olho desenhado por cima (coração, fechado, tonto) ou sem animações: o quadro parado.
    /// </summary>
    void Animate(Mood mood, long now, bool motion, Point cursorScreen)
    {
        bool open = mood is Mood.Normal or Mood.Angry or Mood.Surprised or Mood.Alert;
        if (_clickStart >= 0 && now - _clickStart >= _clickMs) _clickStart = -1;
        var f = !open || !motion ? _still![_rest]
            : _clickStart >= 0 ? At(_click!, now - _clickStart)
            : At(_still!, now % Math.Max(1, _stillMs));
        Show(f);
        var o = open && f.EyeAt is [var a, var b] ? PupilOffset(new Point((a.X + b.X) / 2, (a.Y + b.Y) / 2), PointFromScreen(cursorScreen), max: 1) : default;
        double x = Math.Round(o.X, 1), y = Math.Round(o.Y, 1);
        if (_gaze.X != x) _gaze.X = x;
        if (_gaze.Y != y) _gaze.Y = y;
    }

    static PetImage.Frame At(PetImage.Frame[] frames, long ms)
    {
        foreach (var f in frames)
        {
            if (ms < f.Ms) return f;
            ms -= f.Ms;
        }
        return frames[^1];
    }

    void Show(PetImage.Frame f)
    {
        if (ReferenceEquals(f, _shown)) return;
        _shown = f;
        _sprite.Source = f.Face;
        _eyes.Source = f.Eyes;
    }

    void Draw(Mood mood)
    {
        bool open = mood is Mood.Normal or Mood.Angry or Mood.Surprised or Mood.Alert;
        bool wide = mood is Mood.Surprised or Mood.Alert;
        // Próprio: os olhos são os da animação (a camada some quando o olho é desenhado por cima, no lugar deles).
        bool image = _character is { Image: true };
        var imageEyes = image ? _still![_rest].EyeAt : null;
        if (image) _eyes.Visibility = open ? Visibility.Visible : Visibility.Hidden;
        for (int i = 0; i < 2; i++)
        {
            var at = imageEyes?[i] ?? EyeAt[i];
            double r = wide ? 4 : 3.2;
            _whites[i].Width = r * 2;
            _whites[i].Height = wide ? r * 2 : 7.2;
            _whites[i].RenderTransform = Transform.Identity;
            _blinking = false;
            Place(_whites[i], at.X, at.Y);
            Place(_pupils[i], at.X, at.Y);
            _whites[i].Visibility = _pupils[i].Visibility = open && !image ? Visibility.Visible : Visibility.Hidden;
            _glyphs[i].Data = open ? null : Geometry.Parse(EyeGlyph(mood, at, mirrored: i == 1));
            _glyphs[i].Fill = mood == Mood.Love ? Heart : null;
            _glyphs[i].Stroke = mood == Mood.Love ? Heart : _face;
        }
        _mouth.Data = Geometry.Parse(mood switch
        {
            Mood.Surprised or Mood.Alert => "M 14,20.2 m -1.3,0 a 1.3,1.5 0 1 0 2.6,0 a 1.3,1.5 0 1 0 -2.6,0",
            Mood.Angry => "M 12,21 Q 14,19.6 16,21",
            Mood.Dizzy => "M 11.5,20.5 Q 12.75,19.5 14,20.5 Q 15.25,21.5 16.5,20.5",
            Mood.Sleeping => "M 13.2,20.3 L 14.8,20.3",
            _ => "M 12,19.6 Q 14,21.4 16,19.6",
        });
        _brows.Data = mood == Mood.Angry ? Geometry.Parse("M 7,10 L 12,11.6 M 21,10 L 16,11.6") : null;
        System.Windows.Automation.AutomationProperties.SetItemStatus(this, L.T(mood switch
        {
            Mood.Happy => "feliz", Mood.Surprised => "surpreso", Mood.Love => "apaixonado", Mood.Angry => "bravo",
            Mood.Dizzy => "tonto", Mood.Sleeping => "dormindo", Mood.Alert => "atento", _ => "normal",
        }));
        _z.Visibility = mood == Mood.Sleeping ? Visibility.Visible : Visibility.Hidden;
        SetLeft(_z, 21);
        SetTop(_z, 2);
        _z.Opacity = 1;
        _bang.Visibility = mood == Mood.Alert ? Visibility.Visible : Visibility.Hidden;
        SetLeft(_bang, 12.5);
        SetTop(_bang, -9);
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

    /// <summary>O personagem parado, de olhos abertos, menor: para escolher na aba Aparência.</summary>
    public static FrameworkElement Preview(string id)
    {
        var pet = new PetLayer { Kind = id, IsHitTestVisible = false, LayoutTransform = new ScaleTransform(0.7, 0.7), Margin = new Thickness(0, 2, 4, 0) };
        pet._mood = Mood.Normal;
        pet.Draw(Mood.Normal);
        return pet;
    }

    static Ellipse Eye(double rx, double ry, Brush fill) => new() { Width = rx * 2, Height = ry * 2, Fill = fill, IsHitTestVisible = false };

    static Path Glyph() => new() { StrokeThickness = 1.4, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, IsHitTestVisible = false };

#if DEBUG
    /// <summary>Teste visual: uma linha por personagem (com o nome), uma coluna por emoção, 4× maior, fundo escuro como a ilha.</summary>
    public static void RenderSheet(string path)
    {
        var moods = Enum.GetValues<Mood>();
        var grid = new Grid { Background = new SolidColorBrush(Color.FromRgb(0x30, 0x30, 0x34)) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(26) });
        foreach (var _ in moods) grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(40) });
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(12) });
        for (int col = 0; col < moods.Length; col++)
        {
            var head = new TextBlock { Text = moods[col].ToString(), FontSize = 4.5, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(head, col + 1);
            grid.Children.Add(head);
        }
        for (int row = 0; row < Characters.Length; row++)
        {
            grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(40) });
            var name = new TextBlock { Text = Characters[row].Name, FontSize = 4.5, Foreground = Brushes.White, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(2, 0, 0, 0) };
            Grid.SetRow(name, row + 1);
            grid.Children.Add(name);
            for (int col = 0; col < moods.Length; col++)
            {
                var pet = new PetLayer { Kind = Characters[row].Id, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 4) };
                pet._mood = moods[col];
                pet.Draw(moods[col]);
                if (moods[col] == Mood.Normal) { Place(pet._pupils[0], EyeAt[0].X + 1.4, EyeAt[0].Y); Place(pet._pupils[1], EyeAt[1].X + 1.4, EyeAt[1].Y); pet._gaze.X = 1; }
                Grid.SetRow(pet, row + 1);
                Grid.SetColumn(pet, col + 1);
                grid.Children.Add(pet);
            }
        }
        var root = new Viewbox { Width = (26 + moods.Length * 40) * 4, Child = grid };
        root.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        root.Arrange(new Rect(root.DesiredSize));
        var bitmap = new System.Windows.Media.Imaging.RenderTargetBitmap((int)root.ActualWidth, (int)root.ActualHeight, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(root);
        var png = new System.Windows.Media.Imaging.PngBitmapEncoder { Frames = { System.Windows.Media.Imaging.BitmapFrame.Create(bitmap) } };
        using var file = System.IO.File.Create(path);
        png.Save(file);
    }
#endif
}
