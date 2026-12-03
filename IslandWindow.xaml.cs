using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Windows.Media.Control;

namespace Ilha;

public partial class IslandWindow : Window
{
    // Tamanhos do entalhe em DIPs. A janela tem o tamanho aberto + folga para a mola passar do ponto.
    const double CompactW = 200, CompactH = 32, CompactR = 14;
    const double OpenW = 400, OpenH = 140, OpenR = 32;

    // 0 = compacta, 1 = aberta. Largura, altura e cantos saem deste valor (o WPF não anima CornerRadius).
    static readonly DependencyProperty OpennessProperty = DependencyProperty.Register(
        nameof(Openness), typeof(double), typeof(IslandWindow),
        new PropertyMetadata(0.0, (d, _) => ((IslandWindow)d).ApplyOpenness()));

    double Openness => (double)GetValue(OpennessProperty);

    readonly DispatcherTimer _openDelay = new() { Interval = TimeSpan.FromMilliseconds(200) };
    readonly DispatcherTimer _closeDelay = new() { Interval = TimeSpan.FromMilliseconds(400) };
    // ponytail: Esc e clique fora por polling enquanto travada; hook WH_*_LL se 16 ms perder cliques rápidos
    readonly DispatcherTimer _lockWatch = new() { Interval = TimeSpan.FromMilliseconds(16) };
    bool _open, _locked;

    public IslandWindow()
    {
        InitializeComponent();
        Left = (SystemParameters.PrimaryScreenWidth - Width) / 2;
        _openDelay.Tick += (_, _) => { _openDelay.Stop(); SetOpen(true); };
        _closeDelay.Tick += (_, _) => { _closeDelay.Stop(); SetOpen(false); };
        _lockWatch.Tick += (_, _) =>
        {
            if (Native.KeyDown(Native.VK_ESCAPE) || (Native.MouseDown() && !Island.IsMouseOver)) Unlock();
        };
        ApplyOpenness();
        Loaded += async (_, _) => await WatchMediaAsync();
    }

    // ---- spike: título da música pelo controle de mídia do Windows (vira o MusicModule depois)

    GlobalSystemMediaTransportControlsSessionManager? _media;
    GlobalSystemMediaTransportControlsSession? _session;

    async Task WatchMediaAsync()
    {
        _media = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
        _media.CurrentSessionChanged += (_, _) => Dispatcher.InvokeAsync(FollowCurrentSession);
        FollowCurrentSession();
    }

    void FollowCurrentSession()
    {
        if (_session != null) _session.MediaPropertiesChanged -= OnMediaChanged;
        _session = _media!.GetCurrentSession();
        if (_session != null) _session.MediaPropertiesChanged += OnMediaChanged;
        _ = ShowTitleAsync();
    }

    // Eventos do SMTC chegam fora da thread da UI.
    void OnMediaChanged(GlobalSystemMediaTransportControlsSession s, MediaPropertiesChangedEventArgs e) =>
        Dispatcher.InvokeAsync(ShowTitleAsync);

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
        CompactContent.Text = title;
        OpenTitle.Text = title.Length > 0 ? title : "Nada tocando";
        OpenArtist.Text = artist;
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        Native.NoActivate(new WindowInteropHelper(this).Handle);
    }

    void Island_MouseEnter(object sender, MouseEventArgs e)
    {
        _closeDelay.Stop();
        if (!_open) _openDelay.Start();
    }

    void Island_MouseLeave(object sender, MouseEventArgs e)
    {
        _openDelay.Stop();
        if (_open && !_locked) _closeDelay.Start();
    }

    void Island_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (_locked) { Unlock(); return; }
        _openDelay.Stop();
        _closeDelay.Stop();
        _locked = true;
        _lockWatch.Start();
        SetOpen(true);
    }

    // ponytail: botão direito fecha o app só até existir o ícone da bandeja
    void Island_MouseRightButtonUp(object sender, MouseButtonEventArgs e) => Close();

    void Unlock()
    {
        _locked = false;
        _lockWatch.Stop();
        SetOpen(false);
    }

    void SetOpen(bool open)
    {
        if (_open == open) return;
        _open = open;
        BeginAnimation(OpennessProperty, new DoubleAnimation(open ? 1 : 0, TimeSpan.FromMilliseconds(250))
        {
            EasingFunction = new BackEase { Amplitude = 0.3, EasingMode = EasingMode.EaseOut },
        });
    }

    void ApplyOpenness()
    {
        double p = Openness;
        Island.Width = Lerp(CompactW, OpenW, p);
        Island.Height = Lerp(CompactH, OpenH, p);
        double r = Lerp(CompactR, OpenR, p);
        Island.CornerRadius = new CornerRadius(0, 0, r, r);
        CompactContent.Opacity = Math.Clamp(1 - p * 2, 0, 1);
        OpenContent.Opacity = Math.Clamp(p * 2 - 1, 0, 1);
    }

    static double Lerp(double a, double b, double t) => a + (b - a) * t;
}
