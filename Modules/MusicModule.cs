using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Windows.Media.Control;
using Session = Windows.Media.Control.GlobalSystemMediaTransportControlsSession;

namespace Ilha;

/// <summary>Música pelo controle de mídia do Windows (SMTC): Spotify, navegador ou qualquer player, sem login.</summary>
sealed class MusicModule : IIslandModule
{
    readonly Dispatcher _ui = Dispatcher.CurrentDispatcher;
    readonly DispatcherTimer _poll = new() { Interval = TimeSpan.FromSeconds(1) };
    readonly TextBlock _compactTitle = Label(12, 0xED);
    readonly TextBlock _title = Label(15, 0xF5, FontWeights.SemiBold);
    readonly TextBlock _artist = Label(13, 0x9A);
    GlobalSystemMediaTransportControlsSessionManager? _manager;
    Session? _session;
    bool _playing;

    public FrameworkElement CompactView => _compactTitle;
    public FrameworkElement ExpandedView { get; }
    public int Priority => _playing ? 50 : 0;
    public event Action? Changed;

    public MusicModule()
    {
        _compactTitle.HorizontalAlignment = HorizontalAlignment.Center;
        ExpandedView = new StackPanel { Children = { _title, _artist } };
        _ = StartAsync();
    }

    static TextBlock Label(double size, byte gray, FontWeight? weight = null) => new()
    {
        FontSize = size,
        Foreground = new SolidColorBrush(Color.FromRgb(gray, gray, gray)),
        FontWeight = weight ?? FontWeights.Normal,
        TextTrimming = TextTrimming.CharacterEllipsis,
        VerticalAlignment = VerticalAlignment.Center,
    };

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
            _session.MediaPropertiesChanged -= OnSessionEvent;
            _session.PlaybackInfoChanged -= OnSessionEvent;
        }
        _session = s;
        if (s != null)
        {
            s.MediaPropertiesChanged += OnSessionEvent;
            s.PlaybackInfoChanged += OnSessionEvent;
        }
        ReadPlayback();
        _ = ReadPropertiesAsync();
    }

    // Eventos do SMTC chegam fora da thread da UI; relê tudo da sessão seguida.
    void OnSessionEvent(Session s, object e) => _ui.InvokeAsync(() => { ReadPlayback(); _ = ReadPropertiesAsync(); });

    void ReadPlayback()
    {
        bool playing;
        try { playing = _session != null && IsPlaying(_session); }
        catch (Exception) { playing = false; }
        if (playing == _playing) return;
        _playing = playing;
        Changed?.Invoke();
    }

    async Task ReadPropertiesAsync()
    {
        var s = _session;
        string title = "", artist = "";
        try
        {
            if (s != null)
            {
                var props = await s.TryGetMediaPropertiesAsync();
                (title, artist) = (props.Title, props.Artist);
            }
        }
        catch (Exception) { /* o player fechou no meio da leitura: fica como "nada tocando" */ }
        if (!ReferenceEquals(s, _session)) return;   // trocou de sessão durante a leitura
        _compactTitle.Text = title;
        _title.Text = title.Length > 0 ? title : "Nada tocando";
        _artist.Text = artist;
        Changed?.Invoke();
    }
}
