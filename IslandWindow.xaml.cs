using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Microsoft.Win32;
using Windows.Media.Control;
using Forms = System.Windows.Forms;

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
        RestorePosition();
        _openDelay.Tick += (_, _) => { _openDelay.Stop(); SetOpen(true); };
        _closeDelay.Tick += (_, _) => { _closeDelay.Stop(); SetOpen(false); };
        _lockWatch.Tick += (_, _) =>
        {
            // _pressed: num arraste rápido o cursor pode sair da ilha por um quadro; isso não é "clique fora"
            if (Native.KeyDown(Native.VK_ESCAPE) || (Native.MouseDown() && !Island.IsMouseOver && !_pressed)) Unlock();
        };
        ApplyOpenness();
        Loaded += async (_, _) => await WatchMediaAsync();
    }

    // ---- posição: arrastar com o botão esquerdo; salva em HKCU\Software\Ilha

    const string SettingsKey = @"Software\Ilha";
    Point _pressCursor, _pressWindow;
    bool _pressed, _dragging;

    void RestorePosition()
    {
        using var key = Registry.CurrentUser.OpenSubKey(SettingsKey);
        if (key?.GetValue("Left") is int left && key.GetValue("Top") is int top && OnScreen(left + Width / 2, top))
            (Left, Top) = (left, top);
        else
            (Left, Top) = ((SystemParameters.PrimaryScreenWidth - Width) / 2, 0);
    }

    // ponytail: retângulo que envolve todos os monitores; um vão entre monitores desalinhados passa no teste
    static bool OnScreen(double x, double y) =>
        x >= SystemParameters.VirtualScreenLeft && x < SystemParameters.VirtualScreenLeft + SystemParameters.VirtualScreenWidth &&
        y >= SystemParameters.VirtualScreenTop && y < SystemParameters.VirtualScreenTop + SystemParameters.VirtualScreenHeight;

    void SavePosition()
    {
        using var key = Registry.CurrentUser.CreateSubKey(SettingsKey);
        key.SetValue("Left", (int)Math.Round(Left));
        key.SetValue("Top", (int)Math.Round(Top));
    }

    // Cursor da tela inteira (GetCursorPos) em DIPs: a posição do evento é relativa à janela, que se move junto.
    Point CursorDip()
    {
        var p = Forms.Cursor.Position;
        var dpi = VisualTreeHelper.GetDpi(this);
        return new Point(p.X / dpi.DpiScaleX, p.Y / dpi.DpiScaleY);
    }

    double ScreenTopDip() =>
        Forms.Screen.FromPoint(Forms.Cursor.Position).Bounds.Top / VisualTreeHelper.GetDpi(this).DpiScaleY;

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

    // Apertar captura o mouse; andar 6 px vira arraste, soltar antes disso é clique.
    void Island_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        _openDelay.Stop();
        _closeDelay.Stop();
        (_pressCursor, _pressWindow, _pressed, _dragging) = (CursorDip(), new Point(Left, Top), true, false);
        Island.CaptureMouse();
    }

    void Island_MouseMove(object sender, MouseEventArgs e)
    {
        if (!_pressed) return;
        var d = CursorDip() - _pressCursor;
        if (!_dragging && Math.Abs(d.X) < 6 && Math.Abs(d.Y) < 6) return;
        _dragging = true;
        Left = _pressWindow.X + d.X;
        Top = Math.Max(_pressWindow.Y + d.Y, ScreenTopDip());   // não sobe além da borda do monitor
    }

    void Island_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        bool click = _pressed && !_dragging;
        Island.ReleaseMouseCapture();
        if (!click) return;
        if (_locked) { Unlock(); return; }
        _locked = true;
        _lockWatch.Start();
        SetOpen(true);
    }

    // Soltou o botão ou perdeu a captura (Alt+Tab no meio do arraste): fim do arraste.
    void Island_LostMouseCapture(object sender, MouseEventArgs e)
    {
        if (_dragging)
        {
            double top = ScreenTopDip();
            if (Top < top + 12) Top = top;   // perto do topo: encaixa como entalhe
            SavePosition();
        }
        _pressed = _dragging = false;
    }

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
