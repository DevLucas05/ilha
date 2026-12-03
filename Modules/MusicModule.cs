using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Windows.Media.Control;

namespace Ilha;

/// <summary>Música pelo controle de mídia do Windows (SMTC): Spotify, navegador ou qualquer player, sem login.</summary>
sealed class MusicModule : IIslandModule
{
    readonly Dispatcher _ui = Dispatcher.CurrentDispatcher;
    readonly TextBlock _compactTitle = Label(12, 0xED);
    readonly TextBlock _title = Label(15, 0xF5, FontWeights.SemiBold);
    readonly TextBlock _artist = Label(13, 0x9A);
    GlobalSystemMediaTransportControlsSessionManager? _manager;
    GlobalSystemMediaTransportControlsSession? _session;

    public FrameworkElement CompactView => _compactTitle;
    public FrameworkElement ExpandedView { get; }
    public int Priority => _compactTitle.Text.Length > 0 ? 50 : 0;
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
        _manager.CurrentSessionChanged += (_, _) => _ui.InvokeAsync(FollowCurrentSession);
        FollowCurrentSession();
    }

    void FollowCurrentSession()
    {
        if (_session != null) _session.MediaPropertiesChanged -= OnMediaChanged;
        _session = _manager!.GetCurrentSession();
        if (_session != null) _session.MediaPropertiesChanged += OnMediaChanged;
        _ = ShowTitleAsync();
    }

    // Eventos do SMTC chegam fora da thread da UI.
    void OnMediaChanged(GlobalSystemMediaTransportControlsSession s, MediaPropertiesChangedEventArgs e) =>
        _ui.InvokeAsync(ShowTitleAsync);

    async Task ShowTitleAsync()
    {
        string title = "", artist = "";
        try
        {
            if (_session != null)
            {
                var props = await _session.TryGetMediaPropertiesAsync();
                (title, artist) = (props.Title, props.Artist);
            }
        }
        catch (Exception) { /* o player fechou no meio da leitura: fica como "nada tocando" */ }
        _compactTitle.Text = title;
        _title.Text = title.Length > 0 ? title : "Nada tocando";
        _artist.Text = artist;
        Changed?.Invoke();
    }
}
