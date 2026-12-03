using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Microsoft.Win32;
using Forms = System.Windows.Forms;

namespace Ilha;

public partial class IslandWindow : Window
{
    // Tamanhos do entalhe em DIPs. A altura aberta sai do conteúdo dos módulos (FitOpenHeight), limitada
    // pela janela (480, com todos os módulos mostrando algo), que tem folga para a mola passar do ponto.
    const double CompactW = 200, CompactH = 32, CompactR = 14;
    const double OpenW = 400, OpenR = 32;
    double _openH = 140;
    readonly IReadOnlyList<IIslandModule> _modules;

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
    readonly DispatcherTimer _fullscreenWatch = new() { Interval = TimeSpan.FromSeconds(1) };

    public IslandWindow(IReadOnlyList<IIslandModule> modules)
    {
        InitializeComponent();
        _modules = modules;
        foreach (var m in modules)
        {
            m.ExpandedView.Margin = new Thickness(0, 0, 0, 14);
            OpenContent.Children.Add(m.ExpandedView);
            m.Changed += OnModuleChanged;
        }
        OnModuleChanged();
        RestorePosition();
        _openDelay.Tick += (_, _) => { _openDelay.Stop(); SetOpen(true); };
        _closeDelay.Tick += (_, _) => { _closeDelay.Stop(); if (!CursorOnIsland()) SetOpen(false); };
        _lockWatch.Tick += (_, _) =>
        {
            // _pressed: num arraste rápido o cursor pode sair da ilha por um quadro; isso não é "clique fora"
            if (Native.KeyDown(Native.VK_ESCAPE) || (Native.MouseDown() && !CursorOnIsland() && !_pressed)) Unlock();
        };
        // Some com jogo, vídeo ou apresentação em tela cheia e volta quando eles saem.
        _fullscreenWatch.Tick += (_, _) =>
        {
            bool hide = Native.FullscreenInFront();
            if (hide == !IsVisible) return;
            if (hide) { Unlock(); Hide(); }
            else Show();
        };
        _fullscreenWatch.Start();
        ApplyOpenness();
    }

    // ---- módulos: a janela só conhece IIslandModule

    void OnModuleChanged()
    {
        var top = _modules.Where(m => m.Priority > 0).MaxBy(m => m.Priority);
        CompactContent.Content = top?.CompactView;
        if (_open) FitOpenHeight();
    }

    // A altura aberta acompanha o conteúdo: mede a pilha de views na largura aberta.
    void FitOpenHeight()
    {
        OpenContent.Measure(new Size(OpenW - OpenContent.Margin.Left - OpenContent.Margin.Right, double.PositiveInfinity));
        _openH = Math.Max(CompactH + 24, OpenContent.Margin.Top + OpenContent.DesiredSize.Height + 6);
        // Nunca maior que a janela (menos a folga da mola): o que passar disso é cortado dentro da ilha.
        _openH = Math.Min(_openH, Height - 24);
        ApplyOpenness();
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

    // O WPF manda MouseLeave falso quando a ilha muda de tamanho sob o cursor parado (e IsMouseOver
    // fica errado até o próximo movimento): a posição real do cursor decide.
    bool CursorOnIsland()
    {
        var c = Forms.Cursor.Position;
        var p = Island.PointFromScreen(new Point(c.X, c.Y));
        return p.X >= 0 && p.Y >= 0 && p.X < Island.ActualWidth && p.Y < Island.ActualHeight;
    }

    double ScreenTopDip() =>
        Forms.Screen.FromPoint(Forms.Cursor.Position).Bounds.Top / VisualTreeHelper.GetDpi(this).DpiScaleY;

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
        double left = _pressWindow.X + d.X, top = Math.Max(_pressWindow.Y + d.Y, ScreenTopDip());   // não sobe além da borda
        // Um SetWindowPos só: Left e Top separados movem a janela duas vezes por quadro e ela treme.
        // O WPF atualiza Left/Top sozinho pelo WM_MOVE.
        var dpi = VisualTreeHelper.GetDpi(this);
        Native.Move(new WindowInteropHelper(this).Handle, (int)Math.Round(left * dpi.DpiScaleX), (int)Math.Round(top * dpi.DpiScaleY));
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
        if (open) FitOpenHeight();
        // "Efeitos de animação" desligado no Windows: abre e fecha sem animar.
        BeginAnimation(OpennessProperty, SystemParameters.ClientAreaAnimation
            ? new DoubleAnimation(open ? 1 : 0, TimeSpan.FromMilliseconds(250))
            {
                EasingFunction = new BackEase { Amplitude = 0.3, EasingMode = EasingMode.EaseOut },
            }
            : null);
        if (!SystemParameters.ClientAreaAnimation) SetValue(OpennessProperty, open ? 1.0 : 0.0);
    }

    void ApplyOpenness()
    {
        double p = Openness;
        Island.Width = Lerp(CompactW, OpenW, p);
        Island.Height = Lerp(CompactH, _openH, p);
        double r = Lerp(CompactR, OpenR, p);
        Island.CornerRadius = new CornerRadius(0, 0, r, r);
        CompactContent.Opacity = Math.Clamp(1 - p * 2, 0, 1);
        OpenContent.Opacity = Math.Clamp(p * 2 - 1, 0, 1);
        // Fechada, o conteúdo aberto (progresso, timer, CPU) não é desenhado: cada quadro redesenha a
        // janela transparente inteira. Hidden ainda é medido, então FitOpenHeight continua certo.
        OpenContent.Visibility = OpenContent.Opacity > 0 ? Visibility.Visible : Visibility.Hidden;
    }

    static double Lerp(double a, double b, double t) => a + (b - a) * t;
}
