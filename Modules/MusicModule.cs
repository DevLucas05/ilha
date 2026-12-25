using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using Windows.Media;
using Windows.Media.Control;
using Windows.Storage.Streams;
using Session = Windows.Media.Control.GlobalSystemMediaTransportControlsSession;

namespace Ilha;

/// <summary>Música pelo controle de mídia do Windows (SMTC): Spotify, navegador ou qualquer player, sem login.</summary>
sealed class MusicModule : IIslandModule
{
    const string PrevGlyph = "", NextGlyph = "";

    readonly Dispatcher _ui = Dispatcher.CurrentDispatcher;
    readonly DispatcherTimer _poll = new() { Interval = TimeSpan.FromSeconds(1) };
    readonly DispatcherTimer _tick = new() { Interval = TimeSpan.FromMilliseconds(250) };
    readonly SolidColorBrush _accent = new(Color.FromRgb(0xED, 0xED, 0xED));
    // Compacta: a capa vira um vinil (redondo, girando enquanto toca) com o anel de progresso em volta.
    readonly Border _smallCover = Cover(18, 9), _bigCover = Cover(56, 10);
    readonly RotateTransform _spin = new();
    readonly System.Windows.Shapes.Path _vinylRing = new() { StrokeThickness = 2, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round };
    readonly ScaleTransform[] _bars = new ScaleTransform[4];
    readonly TextBlock _title = Ui.Label(15, Ui.Text, FontWeights.SemiBold), _artist = Ui.Label(13, Ui.Dim);
    readonly TextBlock _elapsed = Ui.Label(11, Ui.Dim), _remaining = Ui.Label(11, Ui.Dim);
    readonly ScrubBar _progress;
    readonly Button _playPause, _shuffle, _repeat, _playerMute;
    readonly PlayPauseIcon _playIcon = new(42, Ui.Text);   // o triângulo vira as barras
    const string SpeakerGlyph = "", MuteGlyph = "";
    readonly ScrubBar _playerVolume = new(Ui.Text);
    readonly DockPanel _volumeRow;
    CoreAudio.AppAudio? _playerAudio;
    // Favoritas (♥) num arquivo, "Artista — Título" por linha; player escolhido em vez do automático.
    static readonly string FavoritesFile = System.IO.Path.Combine(App.DataFolder, "favoritas.txt");
    readonly HeartIcon _heartIcon = new(22, Ui.Text.Color);
    readonly Button _heart;
    readonly WrapPanel _players = new() { Margin = new Thickness(0, 8, 0, 0), Visibility = Visibility.Collapsed };
    string? _pinned;          // AUMID do player escolhido; null = automático (segue o que toca)
    string _playerKeys = "";  // refaz os botões de player só quando a lista muda
    readonly System.Text.StringBuilder _keyBuilder = new();
    long _lastSec = -1, _lastLenSec = -1;   // textos de tempo só mudam a cada segundo inteiro
    int _lastArc = -1;                      // anel do disco: 1/120 de volta, abaixo disso o olho não vê
    string _track = "";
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
        Debug.Assert(SameApp("SpotifyAB.SpotifyMusic_zpdnekdrzrea0!Spotify", "Spotify") && !SameApp("308046B0AF4A39CB", "Firefox"));
        Debug.Assert(ParseLrc("[00:12.50] oi\n[01:02.00] tchau").SequenceEqual([(TimeSpan.FromSeconds(12.5), "oi"), (TimeSpan.FromSeconds(62), "tchau")]));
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
        _smallCover.RenderTransform = _spin;
        _smallCover.RenderTransformOrigin = new Point(0.5, 0.5);
        _vinylRing.Stroke = _accent;
        var vinyl = new Grid
        {
            Width = 24, Height = 24, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center,
            Children = { new System.Windows.Shapes.Ellipse { Stroke = Ui.Track, StrokeThickness = 2 }, _vinylRing, _smallCover },
        };
        CompactView = new Grid { Children = { vinyl, wave } };

        // Aberta: capa + título/artista, progresso com tempos, e os botões.
        _heart = Ui.Button("", 12, ToggleFavorite);
        _heart.Content = _heartIcon;
        _heart.Visibility = Visibility.Hidden;
        _heart.ToolTip = L.T("Favoritar");
        System.Windows.Automation.AutomationProperties.SetName(_heart, L.T("Favoritar"));
        DockPanel.SetDock(_heart, Dock.Right);
        var head = new DockPanel { Children = { _bigCover, _heart, new StackPanel { Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, Children = { _title, _artist } } } };
        // Arrastar a barra muda a posição da música (se o player deixar).
        var bar = _progress = new ScrubBar(_accent) { Margin = new Thickness(0, 8, 0, -2) };
        _progress.Committed += Seek;
        _remaining.HorizontalAlignment = HorizontalAlignment.Right;
        var times = new Grid { Children = { _elapsed, _remaining } };
        _playPause = Ui.Button("", 22, () => Control(s => s.TryTogglePlayPauseAsync()));
        _playPause.Content = _playIcon;
        _shuffle = Ui.Button("", 13, () => Control(s => s.TryChangeShuffleActiveAsync(!(s.GetPlaybackInfo().IsShuffleActive ?? false))));
        _repeat = Ui.Button("", 13, () => Control(s => s.TryChangeAutoRepeatModeAsync(NextRepeat(s.GetPlaybackInfo().AutoRepeatMode))));
        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center,
            Children =
            {
                _shuffle,
                Ui.Button(PrevGlyph, 16, () => Control(s => s.TrySkipPreviousAsync())),
                _playPause,
                Ui.Button(NextGlyph, 16, () => Control(s => s.TrySkipNextAsync())),
                _repeat,
            },
        };
        // Volume do próprio player (sessão de áudio do mesmo programa), sem mexer no volume do Windows.
        _playerVolume.Changed += v => { try { _playerAudio?.SetVolume((float)v); } catch (Exception) { } };
        _playerMute = Ui.Button(SpeakerGlyph, 12, () => { try { _playerAudio?.SetMute(!_playerAudio.Muted); RefreshPlayerVolume(); } catch (Exception) { } });
        _playerVolume.Margin = new Thickness(4, 0, 0, 0);
        DockPanel.SetDock(_playerMute, Dock.Left);
        _volumeRow = new DockPanel { Margin = new Thickness(0, 4, 0, 0), Visibility = Visibility.Collapsed, Children = { _playerMute, _playerVolume } };
        _lyricNow.TextWrapping = _lyricNext.TextWrapping = TextWrapping.Wrap;
        _lyricNow.TextTrimming = _lyricNext.TextTrimming = TextTrimming.None;
        _lyricsView = new StackPanel { Margin = new Thickness(0, 10, 0, 0), Visibility = Visibility.Collapsed, Children = { _lyricNow, _lyricNext } };
        ExpandedView = new StackPanel { Visibility = Visibility.Collapsed, Children = { head, bar, times, buttons, _volumeRow, _lyricsView, _players } };

        _tick.Tick += (_, _) => UpdateProgress();
        ExpandedView.IsVisibleChanged += (_, _) => { if (ExpandedView.IsVisible) RefreshPlayerVolume(); RunProgress(); };
        CompactView.IsVisibleChanged += (_, _) => { AnimateWave(_playing); RunProgress(); };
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
        // A cada 1 s com a música aberta na tela: o volume do player pode mudar por fora (mixer, o próprio app).
        // Fechada, não: cada leitura pergunta ao serviço de áudio por todas as sessões.
        if (ExpandedView.IsVisible) RefreshPlayerVolume();
        Session? pick;
        try
        {
            var sessions = _manager!.GetSessions();
            ShowPlayers(sessions);
            bool attachedAlive = _session != null && sessions.Contains(_session);
            if (_pinned != null && sessions.FirstOrDefault(s => s.SourceAppUserModelId == _pinned) is { } chosen) pick = chosen;
            else
            {
                if (attachedAlive && IsPlaying(_session!)) { ReadPlayback(); return; }
                var current = _manager.GetCurrentSession()?.SourceAppUserModelId;
                pick = sessions.FirstOrDefault(IsPlaying)
                    ?? (attachedAlive ? _session : null)
                    ?? sessions.FirstOrDefault(s => s.SourceAppUserModelId == current);
            }
        }
        catch (Exception) { pick = null; }   // uma sessão sumiu no meio da consulta
        if (!ReferenceEquals(pick, _session)) Attach(pick);
        else ReadPlayback();
    }

    // Mais de um player aberto: botões para escolher qual a ilha segue ("Automático" = o que estiver tocando).
    void ShowPlayers(IReadOnlyList<Session> sessions)
    {
        // Chamado a cada 1 s: a chave é montada num StringBuilder reaproveitado e a lista de ids só nasce se mudou.
        _keyBuilder.Clear();
        bool pinnedAlive = _pinned == null;
        foreach (var s in sessions)
        {
            string id = s.SourceAppUserModelId;
            if (id == _pinned) pinnedAlive = true;
            _keyBuilder.Append(id).Append('|');
        }
        if (!pinnedAlive) _pinned = null;   // o escolhido fechou: volta ao automático
        _keyBuilder.Append('#').Append(_pinned);
        if (_keyBuilder.Length == _playerKeys.Length && _keyBuilder.Equals(_playerKeys.AsSpan())) return;
        _playerKeys = _keyBuilder.ToString();
        var ids = sessions.Select(s => s.SourceAppUserModelId).Distinct().ToList();
        _players.Children.Clear();
        _players.Visibility = ids.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
        if (ids.Count < 2) return;
        _players.Children.Add(PlayerChip(L.T("Automático"), null));
        foreach (var id in ids) _players.Children.Add(PlayerChip(AppName(id), id));
    }

    Button PlayerChip(string text, string? id)
    {
        var b = Ui.Chip(text, () => { _pinned = id; Pick(); }, 11);
        if (id == _pinned) Ui.Light(b, true);
        return b;
    }

    // Nome do app pelo AUMID: o do Windows (Spotify, Firefox…) ou, sem cadastro, o pedaço legível do próprio id.
    static string AppName(string aumid)
    {
        try
        {
            if (Windows.ApplicationModel.AppInfo.GetFromAppUserModelId(aumid).DisplayInfo.DisplayName is { Length: > 0 } name) return name;
        }
        catch (Exception) { /* AUMID sem app cadastrado */ }
        // Firefox (e o resto da Mozilla) usa um hash da pasta de instalação, anotado em TaskBarIDs.
        foreach (var root in new[] { Microsoft.Win32.Registry.LocalMachine, Microsoft.Win32.Registry.CurrentUser })
        {
            using var mozilla = root.OpenSubKey(@"SOFTWARE\Mozilla");
            foreach (var product in mozilla?.GetSubKeyNames() ?? [])
            {
                using var ids = mozilla!.OpenSubKey(product + @"\TaskBarIDs");
                if (ids != null && ids.GetValueNames().Any(n => ids.GetValue(n) as string == aumid)) return product;
            }
        }
        var tail = aumid.Contains('!') ? aumid[(aumid.LastIndexOf('!') + 1)..] : aumid;
        return System.IO.Path.GetFileNameWithoutExtension(tail);
    }

    void ToggleFavorite()
    {
        if (_track.Length == 0) return;
        try
        {
            var all = Favorites();
            if (!all.Remove(_track)) all.Insert(0, _track);
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(FavoritesFile)!);
            File.WriteAllLines(FavoritesFile, all);
            _heartIcon.On = all.Contains(_track);
        }
        catch (IOException) { /* arquivo aberto em outro programa: o coração não muda */ }
    }

    static List<string> Favorites() => File.Exists(FavoritesFile) ? File.ReadAllLines(FavoritesFile).ToList() : [];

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

    // A sessão de mídia (AUMID) e a de áudio (processo) são do mesmo app? Spotify: "SpotifyAB.SpotifyMusic_…!Spotify"
    // contém "Spotify". O Firefox manda um código no lugar do nome: sem par, a linha de volume não aparece.
    static bool SameApp(string aumid, string process) =>
        aumid.Length > 0 && process.Length > 0 && aumid.Contains(process, StringComparison.OrdinalIgnoreCase);

    void RefreshPlayerVolume()
    {
        string aumid;
        try { aumid = _session?.SourceAppUserModelId ?? ""; }
        catch (Exception) { aumid = ""; }
        try { _playerAudio = CoreAudio.Apps().FirstOrDefault(a => SameApp(aumid, a.Process)); }
        catch (Exception) { _playerAudio = null; }
        _volumeRow.Visibility = _playerAudio == null ? Visibility.Collapsed : Visibility.Visible;
        if (_playerAudio == null) return;
        try
        {
            _playerVolume.Value = _playerAudio.Volume;
            _playerMute.Content = _playerAudio.Muted ? MuteGlyph : SpeakerGlyph;
        }
        catch (Exception) { /* o player fechou no meio */ }
    }

    // Desligado → repetir a lista → repetir a faixa → desligado.
    static MediaPlaybackAutoRepeatMode NextRepeat(MediaPlaybackAutoRepeatMode? mode) => mode switch
    {
        MediaPlaybackAutoRepeatMode.List => MediaPlaybackAutoRepeatMode.Track,
        MediaPlaybackAutoRepeatMode.Track => MediaPlaybackAutoRepeatMode.None,
        _ => MediaPlaybackAutoRepeatMode.List,
    };

    // O que o player deixa controlar: arrastar a posição, aleatório e repetir. O que ele não oferece some.
    void ReadControls()
    {
        GlobalSystemMediaTransportControlsSessionPlaybackInfo? info = null;
        try { info = _session?.GetPlaybackInfo(); }
        catch (Exception) { /* sessão sumiu */ }
        var can = info?.Controls;
        _progress.IsHitTestVisible = can?.IsPlaybackPositionEnabled == true;
        _shuffle.Visibility = can?.IsShuffleEnabled == true ? Visibility.Visible : Visibility.Collapsed;
        _repeat.Visibility = can?.IsRepeatEnabled == true ? Visibility.Visible : Visibility.Collapsed;
        _shuffle.Foreground = info?.IsShuffleActive == true ? _accent : Ui.Dim;
        var mode = info?.AutoRepeatMode;
        _repeat.Content = mode == MediaPlaybackAutoRepeatMode.Track ? "" : "";
        _repeat.Foreground = mode is MediaPlaybackAutoRepeatMode.List or MediaPlaybackAutoRepeatMode.Track ? _accent : Ui.Dim;
    }

    void ReadPlayback()
    {
        ReadControls();
        bool playing;
        try { playing = _session != null && IsPlaying(_session); }
        catch (Exception) { playing = false; }
        if (playing == _playing) return;
        // Congela (ou retoma) a posição no ponto em que o estado virou: nem todo player manda a linha do tempo nessa hora.
        _pos = Interpolate(_pos, _posAt, DateTimeOffset.Now, _playing, _end);
        _posAt = DateTimeOffset.Now;
        _playing = playing;
        _playIcon.Playing = playing;
        RunProgress();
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

    // ---- letras sincronizadas pelo LRCLIB (sem chave): a linha de agora e a próxima. Só título e artista saem.

    static readonly HttpClient Http = CreateHttp();
    readonly TextBlock _lyricNow = Ui.Label(13, Ui.Text, FontWeights.SemiBold), _lyricNext = Ui.Label(12, Ui.Dim);
    readonly StackPanel _lyricsView;
    List<(TimeSpan At, string Line)> _lyrics = [];
    string _lyricsKey = "";

    static HttpClient CreateHttp()
    {
        var http = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("Ilha/1.0");   // o LRCLIB pede para os apps se identificarem
        return http;
    }

    async Task LoadLyricsAsync(string title, string artist, TimeSpan length)
    {
        string key = artist + "|" + title;
        if (key == _lyricsKey) return;
        _lyricsKey = key;
        _lyrics = [];
        _lyricsView.Visibility = Visibility.Collapsed;
        if (title.Length == 0) return;
        try
        {
            var url = $"https://lrclib.net/api/get?track_name={Uri.EscapeDataString(title)}&artist_name={Uri.EscapeDataString(artist)}"
                + (length > TimeSpan.Zero ? $"&duration={(int)length.TotalSeconds}" : "");
            using var response = await Http.GetAsync(url);
            if (!response.IsSuccessStatusCode) return;   // 404: sem letra para esta faixa
            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            if (key != _lyricsKey) return;   // trocou de faixa enquanto buscava
            if (json.RootElement.TryGetProperty("syncedLyrics", out var synced) && synced.ValueKind == JsonValueKind.String)
                _lyrics = ParseLrc(synced.GetString()!);
            UpdateProgress();
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException) { /* sem rede: sem letra */ }
    }

    // "[01:02.50] texto" → (1:02,5, "texto"); linhas sem horário ficam de fora.
    static List<(TimeSpan At, string Line)> ParseLrc(string lrc) =>
        lrc.Split('\n')
            .Select(line => Regex.Match(line.Trim(), @"^\[(\d+):(\d+(?:\.\d+)?)\]\s*(.*)$"))
            .Where(m => m.Success)
            .Select(m => (TimeSpan.FromMinutes(int.Parse(m.Groups[1].Value)) + TimeSpan.FromSeconds(double.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture)), m.Groups[3].Value))
            .ToList();

    void ShowLyrics(TimeSpan at)
    {
        int i = _lyrics.Count - 1;
        while (i >= 0 && _lyrics[i].At > at) i--;   // sem closure: roda 4 vezes por segundo
        _lyricsView.Visibility = _lyrics.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        string now = i >= 0 ? _lyrics[i].Line : "", next = i + 1 < _lyrics.Count ? _lyrics[i + 1].Line : "";
        if (_lyricNow.Text != now) _lyricNow.Text = now.Length > 0 ? now : "♪";
        if (_lyricNext.Text != next) _lyricNext.Text = next;
    }

    // Barra, tempos, letra (aberta) e anel do disco (compacta) andam 4 vezes por segundo, só tocando e com uma das
    // duas vistas na tela; ao aparecer, já mostram o ponto certo.
    void RunProgress()
    {
        bool on = _playing && (ExpandedView.IsVisible || CompactView.IsVisible);
        if (on && !_tick.IsEnabled) UpdateProgress();
        _tick.IsEnabled = on;
    }

    void UpdateProgress()
    {
        var length = _end - _start;
        if (length <= TimeSpan.Zero) { _progress.Value = 0; _elapsed.Text = _remaining.Text = ""; _lastSec = _lastLenSec = -1; return; }
        var at = Interpolate(_pos, _posAt, DateTimeOffset.Now, _playing, _end) - _start;
        at = TimeSpan.FromTicks(Math.Clamp(at.Ticks, 0, length.Ticks));
        _progress.Value = at / length;
        int arc = (int)(at / length * 120);
        if (arc != _lastArc) { _lastArc = arc; _vinylRing.Data = Ui.Arc(at / length, 24, 2); }
        ShowLyrics(at + _start);
        long sec = (long)at.TotalSeconds, lenSec = (long)length.TotalSeconds;
        if (sec == _lastSec && lenSec == _lastLenSec) return;
        (_lastSec, _lastLenSec) = (sec, lenSec);
        _elapsed.Text = Ui.Clock(at);
        _remaining.Text = "-" + Ui.Clock(length - at);
    }

    // Ondinha ao som (Atoll): enquanto toca, as barras seguem o pico real da saída de áudio a 30 fps
    // (cada quadro redesenha a janela transparente inteira, então não mais que isso).
    readonly double[] _barLevels = new double[4];
    static readonly double[] BarWeights = [0.75, 1.0, 0.85, 0.6];

    // Gira e ondula só tocando e com a compacta da música na tela: escondida (outra atividade na compacta, ilha
    // aberta, tela cheia) o disco e a onda seguiam pedindo quadros. No relógio dos quadros (Frames), junto com o
    // brilho: o disco era uma animação do WPF a 30 fps e a onda um timer à parte, e os dois viravam quadros separados.
    void AnimateWave(bool on)
    {
        if (on && Ui.Motion && CompactView.IsVisible) { Frames.Run(this, WaveFrame, Frames.Fast); return; }
        Frames.Stop(this);   // pausou: o disco para onde estava
        foreach (var bar in _bars) bar.ScaleY = on ? 0.6 : 0.3;
    }

    void WaveFrame(double dt)
    {
        _spin.Angle = (_spin.Angle + 45 * dt) % 360;   // uma volta em 8 s
        float peak = CoreAudio.Peak();
        for (int i = 0; i < _bars.Length; i++)
        {
            // Cada barra com um peso e um tremor próprios; sobe rápido e desce devagar, como um medidor.
            double target = 0.25 + 0.75 * Math.Min(1, peak * BarWeights[i] * (0.8 + 0.4 * Random.Shared.NextDouble()) * 1.6);
            _barLevels[i] = target > _barLevels[i] ? target : _barLevels[i] * 0.85 + target * 0.15;
            _bars[i].ScaleY = _barLevels[i];
        }
    }

    // Otimista: a barra e o tempo já pulam; o player confirma depois pela linha do tempo.
    async void Seek(double fraction)
    {
        var s = _session;
        var length = _end - _start;
        if (s == null || length <= TimeSpan.Zero) return;
        var target = _start + length * fraction;
        (_pos, _posAt) = (target, DateTimeOffset.Now);
        UpdateProgress();
        try { await s.TryChangePlaybackPositionAsync(target.Ticks); }
        catch (Exception) { /* o player fechou */ }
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
        _title.Text = title.Length > 0 ? title : L.T("Nada tocando");
        _ = LoadLyricsAsync(title, artist, _end - _start);
        _artist.Text = artist;
        _track = title.Length == 0 ? "" : artist.Length > 0 ? $"{artist} — {title}" : title;
        _heart.Visibility = _track.Length > 0 ? Visibility.Visible : Visibility.Hidden;
        try { _heartIcon.On = _track.Length > 0 && Favorites().Contains(_track); } catch (IOException) { }
        Brush coverBrush = cover == null ? Ui.Track : new ImageBrush(cover) { Stretch = Stretch.UniformToFill };
        _smallCover.Background = _bigCover.Background = coverBrush;
        var accent = cover == null ? NoAccent : Accent(cover);
        _accent.BeginAnimation(SolidColorBrush.ColorProperty, Ui.Motion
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
