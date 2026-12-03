using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using Windows.Media.Control;
using Windows.Storage.Streams;
using Session = Windows.Media.Control.GlobalSystemMediaTransportControlsSession;

namespace Ilha;

/// <summary>Música pelo controle de mídia do Windows (SMTC): Spotify, navegador ou qualquer player, sem login.</summary>
sealed class MusicModule : IIslandModule
{
    const string PlayGlyph = "", PauseGlyph = "", PrevGlyph = "", NextGlyph = "";
    static readonly double[] BarSeconds = [0.45, 0.62, 0.38, 0.54];

    readonly Dispatcher _ui = Dispatcher.CurrentDispatcher;
    readonly DispatcherTimer _poll = new() { Interval = TimeSpan.FromSeconds(1) };
    readonly DispatcherTimer _tick = new() { Interval = TimeSpan.FromMilliseconds(250) };
    readonly SolidColorBrush _accent = new(Color.FromRgb(0xED, 0xED, 0xED));
    readonly Border _smallCover = Cover(20, 5), _bigCover = Cover(56, 10);
    readonly ScaleTransform[] _bars = new ScaleTransform[4];
    readonly TextBlock _title = Ui.Label(15, Ui.Text, FontWeights.SemiBold), _artist = Ui.Label(13, Ui.Dim);
    readonly TextBlock _elapsed = Ui.Label(11, Ui.Dim), _remaining = Ui.Label(11, Ui.Dim);
    readonly ScaleTransform _progress = new(0, 1);
    readonly Button _playPause;
    GlobalSystemMediaTransportControlsSessionManager? _manager;
    Session? _session;
    bool _playing;
    TimeSpan _pos, _start, _end;
    DateTimeOffset _posAt;

    public FrameworkElement CompactView { get; }
    public FrameworkElement ExpandedView { get; }
    public int Priority => _playing ? 50 : 0;
    public event Action? Changed;

    static MusicModule()
    {
        var t0 = DateTimeOffset.UnixEpoch;
        Debug.Assert(Interpolate(TimeSpan.FromSeconds(10), t0, t0.AddSeconds(5), true, TimeSpan.FromSeconds(60)) == TimeSpan.FromSeconds(15));
        Debug.Assert(Interpolate(TimeSpan.FromSeconds(58), t0, t0.AddSeconds(5), true, TimeSpan.FromSeconds(60)) == TimeSpan.FromSeconds(60));
        Debug.Assert(Accent([0, 0, 200, 255]) == Color.FromRgb(230, 0, 0));
    }

    public MusicModule()
    {
        // Compacta: capa pequena à esquerda, ondinha à direita.
        var wave = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
        for (int i = 0; i < _bars.Length; i++)
        {
            _bars[i] = new ScaleTransform(1, 0.3);
            wave.Children.Add(new Rectangle
            {
                Width = 3, Height = 14, RadiusX = 1.5, RadiusY = 1.5, Margin = new Thickness(1.5, 0, 1.5, 0),
                Fill = _accent, RenderTransform = _bars[i], RenderTransformOrigin = new Point(0.5, 0.5),
            });
        }
        _smallCover.HorizontalAlignment = HorizontalAlignment.Left;
        CompactView = new Grid { Children = { _smallCover, wave } };

        // Aberta: capa + título/artista, progresso com tempos, e os botões.
        var head = new DockPanel { Children = { _bigCover, new StackPanel { Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, Children = { _title, _artist } } } };
        var bar = new Grid
        {
            Height = 4, Margin = new Thickness(0, 14, 0, 4),
            Children =
            {
                new Border { Background = Ui.Track, CornerRadius = new CornerRadius(2) },
                new Border { Background = _accent, CornerRadius = new CornerRadius(2), RenderTransform = _progress },
            },
        };
        _remaining.HorizontalAlignment = HorizontalAlignment.Right;
        var times = new Grid { Children = { _elapsed, _remaining } };
        _playPause = Ui.Button(PlayGlyph, 22, () => Control(s => s.TryTogglePlayPauseAsync()));
        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center,
            Children =
            {
                Ui.Button(PrevGlyph, 16, () => Control(s => s.TrySkipPreviousAsync())),
                _playPause,
                Ui.Button(NextGlyph, 16, () => Control(s => s.TrySkipNextAsync())),
            },
        };
        ExpandedView = new StackPanel { Visibility = Visibility.Collapsed, Children = { head, bar, times, buttons } };

        _tick.Tick += (_, _) => UpdateProgress();
        _ = StartAsync();
    }

    static Border Cover(double size, double radius) =>
        new() { Width = size, Height = size, CornerRadius = new CornerRadius(radius), Background = Ui.Track, VerticalAlignment = VerticalAlignment.Center };

    async Task StartAsync()
    {
        _manager = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
        _manager.SessionsChanged += (_, _) => _ui.InvokeAsync(Pick);
        _manager.CurrentSessionChanged += (_, _) => _ui.InvokeAsync(Pick);
        // ponytail: escolha de sessão por polling de 1 s; eventos por sessão se 1 s de atraso incomodar
        _poll.Tick += (_, _) => Pick();
        _poll.Start();
        Pick();
    }

    static bool IsPlaying(Session s) =>
        s.GetPlaybackInfo()?.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;

    // A sessão "atual" do Windows pode ser uma aba pausada enquanto outro app toca: segue a que toca.
    // Sempre pelos objetos de GetSessions(): ela devolve o mesmo objeto por sessão; GetCurrentSession() não.
    void Pick()
    {
        Session? pick;
        try
        {
            var sessions = _manager!.GetSessions();
            bool attachedAlive = _session != null && sessions.Contains(_session);
            if (attachedAlive && IsPlaying(_session!)) { ReadPlayback(); return; }
            var current = _manager.GetCurrentSession()?.SourceAppUserModelId;
            pick = sessions.FirstOrDefault(IsPlaying)
                ?? (attachedAlive ? _session : null)
                ?? sessions.FirstOrDefault(s => s.SourceAppUserModelId == current);
        }
        catch (Exception) { pick = null; }   // uma sessão sumiu no meio da consulta
        if (!ReferenceEquals(pick, _session)) Attach(pick);
        else ReadPlayback();
    }

    void Attach(Session? s)
    {
        if (_session != null)
        {
            _session.MediaPropertiesChanged -= OnProperties;
            _session.PlaybackInfoChanged -= OnPlayback;
            _session.TimelinePropertiesChanged -= OnTimeline;
        }
        _session = s;
        if (s != null)
        {
            s.MediaPropertiesChanged += OnProperties;
            s.PlaybackInfoChanged += OnPlayback;
            s.TimelinePropertiesChanged += OnTimeline;
        }
        ReadPlayback();
        ReadTimeline();
        _ = ReadPropertiesAsync();
    }

    // Eventos do SMTC chegam fora da thread da UI.
    void OnProperties(Session s, MediaPropertiesChangedEventArgs e) => _ui.InvokeAsync(ReadPropertiesAsync);
    void OnPlayback(Session s, PlaybackInfoChangedEventArgs e) => _ui.InvokeAsync(ReadPlayback);
    void OnTimeline(Session s, TimelinePropertiesChangedEventArgs e) => _ui.InvokeAsync(ReadTimeline);

    void ReadPlayback()
    {
        bool playing;
        try { playing = _session != null && IsPlaying(_session); }
        catch (Exception) { playing = false; }
        if (playing == _playing) return;
        // Congela (ou retoma) a posição no ponto em que o estado virou: nem todo player manda a linha do tempo nessa hora.
        _pos = Interpolate(_pos, _posAt, DateTimeOffset.Now, _playing, _end);
        _posAt = DateTimeOffset.Now;
        _playing = playing;
        _playPause.Content = playing ? PauseGlyph : PlayGlyph;
        _tick.IsEnabled = playing;
        AnimateWave(playing);
        UpdateProgress();
        Changed?.Invoke();
    }

    void ReadTimeline()
    {
        try
        {
            var t = _session?.GetTimelineProperties();
            (_pos, _posAt, _start, _end) = t == null ? default : (t.Position, t.LastUpdatedTime, t.StartTime, t.EndTime);
        }
        catch (Exception) { /* sessão sumiu: o próximo Pick troca */ }
        UpdateProgress();
    }

    // Posição interpolada localmente: o SMTC só avisa de tempos em tempos (o Spotify, só ao trocar ou pular).
    static TimeSpan Interpolate(TimeSpan pos, DateTimeOffset at, DateTimeOffset now, bool playing, TimeSpan end)
    {
        if (!playing || at == default) return pos;
        var p = pos + (now - at);
        return end > TimeSpan.Zero && p > end ? end : p;
    }

    void UpdateProgress()
    {
        var length = _end - _start;
        if (length <= TimeSpan.Zero) { _progress.ScaleX = 0; _elapsed.Text = _remaining.Text = ""; return; }
        var at = Interpolate(_pos, _posAt, DateTimeOffset.Now, _playing, _end) - _start;
        at = TimeSpan.FromTicks(Math.Clamp(at.Ticks, 0, length.Ticks));
        _progress.ScaleX = at / length;
        _elapsed.Text = Clock(at);
        _remaining.Text = "-" + Clock(length - at);
    }

    static string Clock(TimeSpan t) => t.ToString(t.TotalHours >= 1 ? @"h\:mm\:ss" : @"m\:ss");

    void AnimateWave(bool on)
    {
        for (int i = 0; i < _bars.Length; i++)
        {
            var anim = on && SystemParameters.ClientAreaAnimation
                ? new DoubleAnimation(0.25, 1, TimeSpan.FromSeconds(BarSeconds[i]))
                {
                    AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever, EasingFunction = new SineEase(),
                }
                : null;
            // 30 fps bastam: cada quadro redesenha a janela transparente inteira.
            if (anim != null) Timeline.SetDesiredFrameRate(anim, 30);
            _bars[i].BeginAnimation(ScaleTransform.ScaleYProperty, anim);
            _bars[i].ScaleY = on ? 0.6 : 0.3;
        }
    }

    async void Control(Func<Session, Windows.Foundation.IAsyncOperation<bool>> action)
    {
        try { if (_session != null) await action(_session); }
        catch (Exception) { /* o player fechou */ }
    }

    async Task ReadPropertiesAsync()
    {
        var s = _session;
        string title = "", artist = "";
        IRandomAccessStreamReference? thumbnail = null;
        try
        {
            if (s != null)
            {
                var props = await s.TryGetMediaPropertiesAsync();
                (title, artist, thumbnail) = (props.Title, props.Artist, props.Thumbnail);
            }
        }
        catch (Exception) { /* o player fechou no meio da leitura */ }
        var cover = await LoadCoverAsync(thumbnail);
        if (!ReferenceEquals(s, _session)) return;   // trocou de sessão durante a leitura
        _title.Text = title.Length > 0 ? title : "Nada tocando";
        _artist.Text = artist;
        Brush coverBrush = cover == null ? Ui.Track : new ImageBrush(cover) { Stretch = Stretch.UniformToFill };
        _smallCover.Background = _bigCover.Background = coverBrush;
        var accent = cover == null ? NoAccent : Accent(cover);
        _accent.BeginAnimation(SolidColorBrush.ColorProperty, SystemParameters.ClientAreaAnimation
            ? new ColorAnimation(accent, TimeSpan.FromMilliseconds(400))
            : null);
        _accent.Color = accent;
        ExpandedView.Visibility = s == null ? Visibility.Collapsed : Visibility.Visible;
        Changed?.Invoke();
    }

    static readonly Color NoAccent = Color.FromRgb(0xED, 0xED, 0xED);

    // Reduz a capa a 24×24 e tira dela a cor de destaque.
    static Color Accent(BitmapSource cover)
    {
        var small = new FormatConvertedBitmap(
            new TransformedBitmap(cover, new ScaleTransform(24.0 / cover.PixelWidth, 24.0 / cover.PixelHeight)),
            PixelFormats.Bgra32, null, 0);
        var pixels = new byte[small.PixelWidth * small.PixelHeight * 4];
        small.CopyPixels(pixels, small.PixelWidth * 4, 0);
        return Accent(pixels);
    }

    // Média ponderada pela vivacidade (cinzas quase não pesam), depois clareada mantendo o tom para ler no preto.
    static Color Accent(byte[] bgra)
    {
        double r = 0, g = 0, b = 0, total = 0;
        for (int i = 0; i + 2 < bgra.Length; i += 4)
        {
            byte B = bgra[i], G = bgra[i + 1], R = bgra[i + 2];
            int max = Math.Max(R, Math.Max(G, B)), min = Math.Min(R, Math.Min(G, B));
            double w = (max - min) / 255.0 * (max / 255.0) + 0.01;
            (r, g, b, total) = (r + R * w, g + G * w, b + B * w, total + w);
        }
        (r, g, b) = (r / total, g / total, b / total);
        double scale = 230 / Math.Max(1, Math.Max(r, Math.Max(g, b)));
        static byte Channel(double v) => (byte)Math.Min(255, Math.Round(v));
        return Color.FromRgb(Channel(r * scale), Channel(g * scale), Channel(b * scale));
    }

    static async Task<BitmapSource?> LoadCoverAsync(IRandomAccessStreamReference? thumbnail)
    {
        if (thumbnail == null) return null;
        try
        {
            using var stream = (await thumbnail.OpenReadAsync()).AsStream();
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.DecodePixelWidth = 112;   // 56 DIP em tela 200 %
            bmp.StreamSource = stream;
            bmp.EndInit();
            bmp.Freeze();
            return bmp;
        }
        catch (Exception) { return null; }   // capa ilegível: fica o quadrado cinza
    }
}
