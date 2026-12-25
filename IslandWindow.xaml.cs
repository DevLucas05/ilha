using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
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
    // Tamanho da janela sem a escala das Configurações: as contas internas são nesta medida.
    const double BaseWidth = 440, BaseHeight = 480;
    double _openH = 140;
    readonly IReadOnlyList<IIslandModule> _modules;

    // 0 = compacta, 1 = aberta. Largura, altura e cantos saem deste valor (o WPF não anima CornerRadius).
    static readonly DependencyProperty OpennessProperty = DependencyProperty.Register(
        nameof(Openness), typeof(double), typeof(IslandWindow),
        new PropertyMetadata(0.0, (d, _) => ((IslandWindow)d).ApplyOpenness()));

    double Openness => (double)GetValue(OpennessProperty);

    // Flick para cima perto do topo: a ilha vira uma alça fina (0 = normal, 1 = alça); clicar nela ou Ctrl+Alt+O traz de volta.
    static readonly DependencyProperty TuckProperty = DependencyProperty.Register(
        nameof(Tuck), typeof(double), typeof(IslandWindow),
        new PropertyMetadata(0.0, (d, _) => ((IslandWindow)d).ApplyOpenness()));

    double Tuck => (double)GetValue(TuckProperty);
    const double HandleW = 70, HandleH = 6, FloatGap = 8;
    bool _floating;
    readonly Border _handleBar = new() { Background = Ui.Dim, Opacity = 0, IsHitTestVisible = false };

    /// <summary>Virou alça: para quem pergunta se dá para mostrar algo (pedido de permissão do Claude), conta como escondida.</summary>
    public bool Tucked { get; private set; }

    void SetTucked(bool tucked)
    {
        if (Tucked == tucked) return;
        Tucked = tucked;
        if (tucked) { Unlock(restoreFocus: false); _openDelay.Stop(); }
        UpdateStatus();
        UpdateSeasons();
        KickGlass();
        BeginAnimation(TuckProperty, Ui.Motion
            ? new DoubleAnimation(tucked ? 1 : 0, TimeSpan.FromMilliseconds(320)) { EasingFunction = new BackEase { Amplitude = 0.25, EasingMode = EasingMode.EaseOut } }
            : null);
        if (!Ui.Motion) SetValue(TuckProperty, tucked ? 1.0 : 0.0);
    }

    readonly DispatcherTimer _openDelay = new() { Interval = TimeSpan.FromMilliseconds(200) };
    readonly DispatcherTimer _closeDelay = new() { Interval = TimeSpan.FromMilliseconds(400) };
    // ponytail: Esc e clique fora por polling enquanto travada; hook WH_*_LL se 16 ms perder cliques rápidos
    readonly DispatcherTimer _lockWatch = new() { Interval = TimeSpan.FromMilliseconds(16) };
    bool _open, _locked;
    readonly DispatcherTimer _fullscreenWatch = new() { Interval = TimeSpan.FromSeconds(1) };
    ScreenBackdrop? _backdrop;   // null sem vidro (transparência do Windows desligada)
    bool _glassRunning;   // publicando a cópia da tela e acertando a película no relógio dos quadros (KickGlass liga)

    public IslandWindow(IReadOnlyList<IIslandModule> modules)
    {
        InitializeComponent();
        // Cor do texto e dos botões (o estilo no XAML liga no Foreground da janela). Valor local, não recurso:
        // num ResourceDictionary o WPF congela o pincel e a cor não muda mais.
        Foreground = Ui.Text;
        _modules = modules;
        foreach (var m in modules)
        {
            m.ExpandedView.Margin = new Thickness(0, 0, 0, 14);
            m.Changed += OnModuleChanged;
        }
        _allPages = modules.Select(m => m.Page).Distinct().ToList();
        foreach (var page in _allPages)
        {
            // Ícone (o nome aparece ao passar o mouse): em texto, mais de cinco abas não cabem na ilha.
            var first = modules.First(m => m.Page == page);
            var tab = Ui.Button(first.PageGlyph, 14, () => ShowPage(page));
            if (first.PageIcon is { } icon) tab.Content = icon;   // ícone desenhado (ex.: a faísca do Claude)
            tab.Tag = page;
            tab.ToolTip = L.T(page);
            tab.Margin = new Thickness(1, 0, 1, 0);
            tab.Padding = new Thickness(7, 4, 7, 4);   // 10+ abas: precisam caber nos 356 px da ilha aberta
            _tabButtons[page] = tab;
        }
        ApplyTabs();
        ShowPage(_pages[0]);
        _deferred.Tick += (_, _) => { _deferred.Stop(); OnModuleChanged(); };
        ((Grid)Island.Child).Children.Insert(0, _handleBar);   // a alça, por baixo do conteúdo
        ((Grid)Island.Child).Children.Insert(0, _aura);
        ((Grid)Island.Child).Children.Insert(0, _seasons);
        ((Grid)Island.Child).Children.Insert(0, _glow);   // atrás de tudo
        _glow.Background = _glowLight;
        ((Grid)Content).Children.Add(_pet);   // fora do entalhe, à esquerda
        WireFileDrop();
        UpdateStatus();
        OnModuleChanged();
        RestorePosition();
        ApplySettings();
        Settings.Changed += ApplySettings;
        _openDelay.Tick += (_, _) => { _openDelay.Stop(); SetOpen(true); };
        _closeDelay.Tick += (_, _) => { _closeDelay.Stop(); if (!CursorOnIsland()) SetOpen(false); };
        _lockWatch.Tick += (_, _) =>
        {
            // _pressed: num arraste rápido o cursor pode sair da ilha por um quadro; isso não é "clique fora"
            if (Native.KeyDown(Native.VK_ESCAPE)) Unlock(restoreFocus: true);
            // Clique fora: quem recebeu o clique fica com o foco, então não devolve para a janela anterior.
            // Mouse.Captured: arrastando uma barra ou segurando um botão da ilha, sair dela com o cursor não é clique fora.
            else if (Native.MouseDown() && !CursorOnIsland() && !_pressed && Mouse.Captured == null) Unlock(restoreFocus: false);
        };
        Deactivated += (_, _) => { if (_hasKeyboard) Unlock(restoreFocus: false); };
        // Some com jogo, vídeo ou apresentação em tela cheia e volta quando eles saem.
        _fullscreenWatch.Tick += (_, _) =>
        {
            string front = Settings.ForegroundProcess();
            bool fullscreen = Native.FullscreenInFront();
            Widgets.Fullscreen = fullscreen;   // os widgets param junto (uma checagem só)
            bool hide = _userHidden || fullscreen || Settings.HideIn.Contains(front, StringComparer.OrdinalIgnoreCase);
            FollowFrontApp(front);
            FollowCursorScreen();
            WatchIdle();
            UpdateSeasons();
            if (hide == !IsVisible) return;
            if (hide) { Unlock(restoreFocus: false); Hide(); }
            else Show();
        };
        _fullscreenWatch.Start();
        _cursorWatch.Tick += (_, _) => WatchCursor();
        _cursorWatch.Start();
        ApplyOpenness();
    }

    // ---- módulos: a janela só conhece IIslandModule

    // Atividades = módulos com algo a mostrar além do relógio (prioridade > 1), da mais importante para a menos.
    List<IIslandModule> _active = [];
    IIslandModule? _chosen;   // escolhida pela roda do mouse; vale até algo mudar

    void OnModuleChanged()
    {
        _active = _modules.Where(m => m.Priority > 1).OrderByDescending(m => m.Priority).ToList();
        var top = _active.FirstOrDefault() ?? _modules.Where(m => m.Priority > 0).MaxBy(m => m.Priority);
        // Alerta (prioridade ≥ 90: volume, Caps Lock, fim do timer) passa por cima da escolha da roda.
        var shown = _chosen != null && _active.Contains(_chosen) && (top?.Priority ?? 0) < 90 ? _chosen : top;
        if (shown != _chosen) _chosen = null;
        // Alça: fica laranja quando há algo urgente (Claude esperando, fim do timer).
        _urgent = (_active.FirstOrDefault()?.Priority ?? 0) >= 85;
        _handleBar.Background = _urgent ? Ui.Orange : Ui.Dim;
        // Digitando: a compacta não troca de assunto (só alerta ≥ 90 passa, como o pedido de permissão do Claude);
        // a troca espera o teclado parar.
        if (shown != _shown && _shown is { Priority: > 0 } && (shown?.Priority ?? 0) < 90 && Typing())
        {
            _deferred.Start();
            if (_open) FitOpenHeight();
            return;
        }
        ShowCompact(shown);
        if (_active.Count > 0) Unfade();
        if (_open) FitOpenHeight();
    }

    IIslandModule? _shown;
    List<IIslandModule> _dotsFor = [];   // as atividades que os pontinhos da compacta mostram
    readonly DispatcherTimer _deferred = new() { Interval = TimeSpan.FromMilliseconds(600) };
    long _cursorMovedAt;   // WatchCursor anota a cada 33 ms

    // GetLastInputInfo não separa teclado de mouse: entrada recente que veio depois do último movimento do cursor
    // foi tecla, ou seja, digitação.
    bool Typing()
    {
        long idle = Native.IdleMilliseconds();
        return idle < 1500 && Environment.TickCount64 - _cursorMovedAt > idle + 100;
    }

    void ShowCompact(IIslandModule? shown)
    {
        // Os módulos avisam Changed a cada mudança de texto (o Claude a cada passo): mesma atividade e mesmos pontinhos
        // não refazem os pontinhos (cada troca refazia o layout e pedia um quadro).
        bool same = shown == _shown && _active.SequenceEqual(_dotsFor);
        _shown = shown;
        CompactContent.Content = shown?.CompactView;
        if (same) return;
        _dotsFor = _active;
        CompactDots.Children.Clear();
        if (_active.Count < 2) return;
        foreach (var m in _active)
            CompactDots.Children.Add(new System.Windows.Shapes.Ellipse
            {
                Width = 4, Height = 4, Margin = new Thickness(2, 0, 2, 0), Fill = m == shown ? Ui.Accent : Ui.Track,
            });
    }

    void Island_MouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (_open || _active.Count < 2 || Tucked) return;   // aberta, a roda rola o conteúdo
        int i = _active.FindIndex(m => m.CompactView == CompactContent.Content);
        i = (Math.Max(i, 0) + (e.Delta < 0 ? 1 : -1) + _active.Count) % _active.Count;
        _chosen = _active[i];
        ShowCompact(_chosen);
        e.Handled = true;
    }

    // ---- abas da ilha aberta: cada módulo diz a sua (IIslandModule.Page); a última escolhida fica

    readonly List<string> _allPages;
    readonly Dictionary<string, Button> _tabButtons = [];
    List<string> _pages = [];

    /// <summary>Todas as abas, na ordem e com a visibilidade das Configurações (a tela de Configurações lista).</summary>
    public IEnumerable<(string Page, bool Visible)> Pages =>
        Ordered().Select(p => (p, !Settings.HiddenPages.Contains(p)));

    IEnumerable<string> Ordered()
    {
        var order = Settings.PageOrder.Where(_allPages.Contains).ToList();
        return order.Concat(_allPages.Except(order));
    }

    // Abas na ordem escolhida, sem as escondidas (sempre sobra uma). A aba aberta escondida volta para a primeira.
    void ApplyTabs()
    {
        var hidden = Settings.HiddenPages;
        var pages = Ordered().Where(p => !hidden.Contains(p)).ToList();
        if (pages.Count == 0) pages = [_allPages[0]];
        // Roda a cada Settings.Changed (os sliders disparam a cada passo): a mesma fila não refaz o layout das abas.
        if (!pages.SequenceEqual(_pages) || _tabs.Children.Count != pages.Count)
        {
            _pages = pages;
            _tabs.Children.Clear();
            foreach (var page in _pages) _tabs.Children.Add(_tabButtons[page]);
        }
        if (_page.Length > 0 && !_pages.Contains(_page)) ShowPage(_pages[0]);
    }
    readonly StackPanel _tabs = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 12) };

    string _page = "";

    void ShowPage(string page)
    {
        _page = page;
        OpenContent.Children.Clear();
        if (_pages.Count > 1) OpenContent.Children.Add(_tabs);
        // O que está acontecendo (atividade) vem primeiro; o resto na ordem de sempre (OrderBy é estável).
        foreach (var m in _modules.Where(m => m.Page == page).OrderByDescending(m => m.Priority > 1)) OpenContent.Children.Add(m.ExpandedView);
        foreach (Button tab in _tabs.Children)
        {
            bool current = (string)tab.Tag == page;
            tab.Background = current ? Ui.Track : Brushes.Transparent;
            tab.Foreground = current ? Ui.Text : Ui.Dim;
        }
        if (_open) FitOpenHeight();
    }

    // A altura aberta acompanha o conteúdo: mede a pilha de views na largura aberta.
    void FitOpenHeight()
    {
        OpenContent.Measure(new Size(OpenW - OpenContent.Margin.Left - OpenContent.Margin.Right, double.PositiveInfinity));
        _openH = Math.Max(CompactH + 24, OpenContent.Margin.Top + OpenContent.DesiredSize.Height + 6);
        // Nunca maior que a janela (menos a folga da mola): o que passar disso é cortado dentro da ilha.
        _openH = Math.Min(_openH, BaseHeight - 24 - (_floating ? FloatGap : 0));
        ApplyOpenness();
    }

    // ---- posição: arrastar com o botão esquerdo; salva em HKCU\Software\Ilha

    Point _pressCursor, _pressWindow;
    bool _pressed, _dragging;

    void RestorePosition()
    {
        using var key = Registry.CurrentUser.OpenSubKey(Settings.Key);
        if (key?.GetValue("Left") is int left && key.GetValue("Top") is int top && OnScreen(left + Width / 2, top))
            (Left, Top) = (left, top);
        else
            (Left, Top) = ((SystemParameters.PrimaryScreenWidth - Width) / 2, 0);
    }

    // ponytail: retângulo que envolve todos os monitores; um vão entre monitores desalinhados passa no teste
    static bool OnScreen(double x, double y) =>
        x >= SystemParameters.VirtualScreenLeft && x < SystemParameters.VirtualScreenLeft + SystemParameters.VirtualScreenWidth &&
        y >= SystemParameters.VirtualScreenTop && y < SystemParameters.VirtualScreenTop + SystemParameters.VirtualScreenHeight;

    /// <summary>Volta ao centro do topo do monitor principal (menu da bandeja).</summary>
    public void CenterOnTop()
    {
        (Left, Top) = ((SystemParameters.PrimaryScreenWidth - Width) / 2, 0);
        SavePosition();
    }

    bool _positionLocked = ReadPositionLocked();

    /// <summary>Travada, a ilha não arrasta; o clique continua abrindo (menu da bandeja).</summary>
    public bool PositionLocked
    {
        get => _positionLocked;
        set
        {
            _positionLocked = value;
            using var key = Registry.CurrentUser.CreateSubKey(Settings.Key);
            key.SetValue("PositionLocked", value ? 1 : 0);
        }
    }

    static bool ReadPositionLocked()
    {
        using var key = Registry.CurrentUser.OpenSubKey(Settings.Key);
        return key?.GetValue("PositionLocked") is 1;
    }

    // Com "posição por programa" ligado e um programa na frente, o lugar fica só para ele (Positions\<processo>);
    // senão é o lugar padrão. Área de trabalho, barra de tarefas (explorer) e a própria ilha contam como nenhum.
    void SavePosition()
    {
        string app = PositionOwner(Settings.ForegroundProcess());
        using var key = Registry.CurrentUser.CreateSubKey(app.Length > 0 ? $@"{Settings.Key}\Positions\{app}" : Settings.Key);
        key.SetValue("Left", (int)Math.Round(Left));
        key.SetValue("Top", (int)Math.Round(Top));
    }

    static string PositionOwner(string front) =>
        Settings.PerAppPosition && front.Length > 0 && !front.Equals("explorer", StringComparison.OrdinalIgnoreCase)
            && !front.Equals("Ilha", StringComparison.OrdinalIgnoreCase) ? front : "";

    string _frontApp = "";

    // Trocou o programa da frente: vai para o lugar dele, ou volta ao padrão.
    void FollowFrontApp(string front)
    {
        string owner = PositionOwner(front);
        if (owner == _frontApp || _pressed || _inertia) return;
        _frontApp = owner;
        using var key = Registry.CurrentUser.OpenSubKey(owner.Length > 0 ? $@"{Settings.Key}\Positions\{owner}" : Settings.Key)
            ?? Registry.CurrentUser.OpenSubKey(Settings.Key);
        if (key?.GetValue("Left") is int left && key.GetValue("Top") is int top && OnScreen(left + Width / 2, top))
            (Left, Top) = (left, top);
    }


    static IslandWindow()
    {
        System.Diagnostics.Debug.Assert(MapToScreen(new(0, 0, 1920, 1080), new(1920, -200, 2560, 1440), 960, 0) == (3200, -200));
        // Mola da física líquida: puxada, estica; solta, passa do ponto (balança) e acaba parada no zero.
        var (x, v) = (new Vector(), new Vector());
        for (int i = 0; i < 6; i++) (x, v) = Spring(x, v, new Vector(0.2, 0), 16);
        System.Diagnostics.Debug.Assert(x.X > 0.05);
        double least = 0;
        for (int i = 0; i < 150; i++) { (x, v) = Spring(x, v, default, 16); least = Math.Min(least, x.X); }
        System.Diagnostics.Debug.Assert(least < -0.01 && x.Length < 0.002);
    }

    // Seguir o monitor do cursor (Configurações): o cursor foi para outro monitor, a ilha vai junto, no mesmo
    // ponto relativo (mesma fração da largura, mesma distância do topo).
    void FollowCursorScreen()
    {
        if (!Settings.FollowCursor || _pressed || _open || _inertia || _hwnd == IntPtr.Zero) return;
        var cursorScreen = Forms.Screen.FromPoint(Forms.Cursor.Position).Bounds;
        var r = Native.WindowRect(_hwnd);
        int w = r.Right - r.Left;
        var islandScreen = Forms.Screen.FromRectangle(new System.Drawing.Rectangle(r.Left, r.Top, w, r.Bottom - r.Top)).Bounds;
        if (cursorScreen == islandScreen) return;
        var (x, y) = MapToScreen(islandScreen, cursorScreen, r.Left + w / 2, r.Top);
        Native.Move(_hwnd, x - w / 2, y);
    }

    /// <summary>O mesmo ponto relativo noutra tela, em pixels físicos: o centro na mesma fração da largura, o topo à mesma distância.</summary>
    static (int X, int Y) MapToScreen(System.Drawing.Rectangle from, System.Drawing.Rectangle to, int centerX, int top) =>
        ((int)Math.Round(to.Left + (centerX - from.Left) / (double)from.Width * to.Width), to.Top + Math.Clamp(top - from.Top, 0, to.Height - 1));

    // Configurações: atrasos do hover, tamanho (escala o conteúdo e a janela juntos, mantendo o centro) e fundo.
    // Fonte e cores do texto vêm de Ui.ApplyTheme.
    void ApplySettings()
    {
        _solid.Color = Ui.Rgb(Settings.BackgroundColor);
        if (_solid.Color != _frostColor) { _frostColor = _solid.Color; _frost = FrostBrush(_frostColor); }
        _solidBackground = Settings.SolidBackground;
        if (_hwnd != IntPtr.Zero) ApplyCaptureMode();   // "Forçar desfoque" mudou; antes da janela existir, OnSourceInitialized decide
        ApplyPhoto();
        // Flutuante: solta do topo, borda de brilho em volta toda; entalhe: colado, sem borda em cima.
        _floating = Settings.Floating;
        _auraOn = Settings.Aura;
        _glowOn = Settings.Glow;
        _seasonsOn = Settings.Seasons;
        UpdateSeasons();
        _pet.Kind = Settings.Pet;
        _petOn = Settings.Pet != "";
        _liquidOn = Settings.Liquid;
        _pet.Margin = new Thickness(0, (_floating ? FloatGap : 0) + (CompactH - PetLayer.H) / 2, CompactW + 2 * 8 + PetLayer.W, 0);
        if (_auraOn || _petOn || _glowOn) Frames.Run(this, AuraFrame, _auraEvery); else Frames.Stop(this);
        if (!_auraOn) _aura.Opacity = 0;
        if (!_glowOn) _glow.Opacity = 0;
        ApplyTabs();
        Island.Margin = new Thickness(0, _floating ? FloatGap : 0, 0, 0);
        Island.BorderThickness = _floating ? new Thickness(1) : new Thickness(1, 0, 1, 1);
        ApplyOpenness();
        _openDelay.Interval = TimeSpan.FromMilliseconds(Math.Max(1, Settings.OpenDelayMs));
        _closeDelay.Interval = TimeSpan.FromMilliseconds(Settings.CloseDelayMs);
        double s = Settings.ScalePercent / 100.0, center = Left + Width / 2;
        // Transformação nova = layout da ilha inteira de novo: só quando o tamanho mudou, não a cada Settings.Changed.
        if (s != _scale) { _scale = s; ((FrameworkElement)Content).LayoutTransform = s == 1 ? Transform.Identity : new ScaleTransform(s, s); }
        (Width, Height) = (BaseWidth * s, BaseHeight * s);
        Left = center - Width / 2;
        UpdateGlassArea();   // com a escala nova
    }

    double _scale = 1;   // Settings.ScalePercent / 100, guardado aqui: o deslize lê a cada quadro e o Settings vai ao registro

    // Cursor da tela inteira (GetCursorPos) em DIPs: a posição do evento é relativa à janela, que se move junto.
    Point CursorDip()
    {
        var p = Forms.Cursor.Position;
        return new Point(p.X / _dpi.DpiScaleX, p.Y / _dpi.DpiScaleY);
    }

    DpiScale _dpi = new(1, 1);   // guardado: o cursor pede 30 vezes por segundo
    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi) { base.OnDpiChanged(oldDpi, newDpi); _dpi = newDpi; UpdateGlassArea(); }

    // O WPF manda MouseLeave falso quando a ilha muda de tamanho sob o cursor parado (e IsMouseOver
    // fica errado até o próximo movimento): a posição real do cursor decide.
    bool CursorOnIsland()
    {
        var c = Forms.Cursor.Position;
        var p = Island.PointFromScreen(new Point(c.X, c.Y));
        return p.X >= 0 && p.Y >= 0 && p.X < Island.ActualWidth && p.Y < Island.ActualHeight;
    }

    // Topo do monitor em que a janela está (no arraste ela acompanha o cursor; na inércia, não).
    double ScreenTopDip() =>
        Forms.Screen.FromHandle(_hwnd).Bounds.Top / VisualTreeHelper.GetDpi(this).DpiScaleY;

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        var hwnd = _hwnd = new WindowInteropHelper(this).Handle;
        _dpi = VisualTreeHelper.GetDpi(this);
        Native.NoActivate(hwnd);
        // Ctrl+Alt+O abre e trava a ilha (ou fecha, se já travada), como no Atoll; ocupado por outro app, fica sem.
        HwndSource.FromHwnd(hwnd).AddHook(WndProc);
        HotkeyRegistered = Native.RegisterCtrlAltHotKey(hwnd, HotKeyOpen, 'O');
        // Fora das capturas, menos com o Replay/Overlay da NVIDIA ligado; decide antes do primeiro quadro.
        ApplyCaptureMode();
        Nvidia.Watch(ApplyCaptureMode);
        // Vidro: só com "Efeitos de transparência" ligado no Windows; com a janela dentro das capturas ele fica parado.
        if (TransparencyEnabled())
        {
            Island.Background = _tint;
            _backdrop = new ScreenBackdrop(hwnd, () => Dispatcher.InvokeAsync(KickGlass));
            UpdateGlassArea();
            WatchLightGraphics();
            IsVisibleChanged += (_, _) => KickGlass();
            // Outra janela veio para a frente: a tela atrás da ilha provavelmente mudou, então copia na hora.
            _foregroundHook = (_, _, _, _, _, _, _) => _backdrop.Wake();
            Native.OnForegroundChange(_foregroundHook);
            KickGlass();
        }
        else Island.Background = _photo ?? _solid;
    }

    void Island_MouseEnter(object sender, MouseEventArgs e)
    {
        _closeDelay.Stop();
        Unfade();
        if (!_open && !Tucked) _openDelay.Start();   // alça: só o clique traz de volta (o topo da tela é passagem do mouse)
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
        CompositionTarget.Rendering -= InertiaFrame;   // agarrou de novo enquanto deslizava
        (_inertia, _velocity) = (false, default);
        (_pressCursor, _pressWindow, _pressed, _dragging) = (CursorDip(), new Point(Left, Top), true, false);
        Island.CaptureMouse();
    }

    void Island_MouseMove(object sender, MouseEventArgs e)
    {
        if (!_pressed || _positionLocked || Tucked) return;
        var d = CursorDip() - _pressCursor;
        if (!_dragging && Math.Abs(d.X) < 6 && Math.Abs(d.Y) < 6) return;
        _dragging = true;
        StartLiquid();
        _dragSamples.Enqueue((_clock.ElapsedMilliseconds, CursorDip()));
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
        if (click && Tucked) SetTucked(false);
        else if (click) ToggleLockedOpen();
    }

    void ToggleLockedOpen()
    {
        if (_locked) { Unlock(restoreFocus: true); return; }
        _openDelay.Stop();
        _closeDelay.Stop();
        _locked = true;
        _lockWatch.Start();
        SetOpen(true);
    }

    const int HotKeyOpen = 1;

    IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg != Native.WM_HOTKEY || wParam != HotKeyOpen) return IntPtr.Zero;
        handled = true;
        if (_userHidden) { UserHidden = false; HiddenChanged?.Invoke(); }   // escondida: o atalho traz de volta
        if (Tucked) SetTucked(false);
        else if (IsVisible) ToggleLockedOpen();
        return IntPtr.Zero;
    }

    // ---- menu de contexto e "Esconder a ilha" (o App mostra o mesmo menu da bandeja)

    bool _userHidden;

    /// <summary>
    /// Opções do botão direito (as mesmas do menu da bandeja, o App liga): texto, marcado (null = não é de marcar)
    /// e o que fazer; texto vazio é um separador.
    /// </summary>
    public Func<IEnumerable<(string Text, bool? Checked, Action? Run)>>? MenuItems { get; set; }
    bool _menuShown;

    /// <summary>A ilha mudou de escondida para visível (ou o contrário) por fora do menu (Ctrl+Alt+O).</summary>
    public event Action? HiddenChanged;

    /// <summary>Escondida pelo usuário: fica assim até desmarcar no menu ou Ctrl+Alt+O, mesmo saindo da tela cheia.</summary>
    public bool UserHidden
    {
        get => _userHidden;
        set
        {
            _userHidden = value;
            if (value) { Unlock(restoreFocus: false); Hide(); }
            else if (!Native.FullscreenInFront()) Show();
        }
    }

    void Island_MouseRightButtonUp(object sender, MouseButtonEventArgs e)
    {
        ShowMenu();
        e.Handled = true;
    }

    // Arquivos arrastados para a ilha: ela abre na aba de quem aceita arquivos (a prateleira) enquanto o arraste
    // passa por cima, e no soltar entrega e fica aberta (travada) para mostrar o resultado.
    void WireFileDrop()
    {
        var taker = _modules.FirstOrDefault(m => m.AcceptsFiles);
        if (taker == null) return;
        Island.AllowDrop = true;
        Island.DragEnter += (_, e) =>
        {
            if (!e.Data.GetDataPresent(DataFormats.FileDrop)) return;
            SetTucked(false);
            _closeDelay.Stop();
            SetOpen(true);
            ShowPage(taker.Page);
            FitOpenHeight();
        };
        Island.DragOver += (_, e) =>
        {
            e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
            e.Handled = true;
        };
        Island.DragLeave += (_, _) => { if (!_locked) _closeDelay.Start(); };   // o tick confere se o cursor saiu mesmo
        Island.Drop += (_, e) =>
        {
            if (e.Data.GetData(DataFormats.FileDrop) is not string[] files) return;
            // O Drop chega dentro de uma chamada síncrona do OLE vinda do outro programa: devolve na hora e trabalha
            // depois. Montar a lista aqui (ícones do Shell) travava a ilha e quem arrastava.
            Dispatcher.BeginInvoke(() => taker.TakeFiles(files));
            _locked = true;
            _lockWatch.Start();
        };
    }

    // Botão direito: a própria ilha cresce e vira o menu (como no Atoll); Esc ou clique fora fecha.
    void ShowMenu()
    {
        if (MenuItems == null) return;
        SetTucked(false);
        var list = new StackPanel { Margin = new Thickness(0, 0, 0, 10) };
        foreach (var (text, check, run) in MenuItems())
        {
            if (text.Length == 0) { list.Children.Add(new Border { Height = 1, Background = Ui.Track, Margin = new Thickness(4, 6, 4, 6) }); continue; }
            var mark = new TextBlock { FontFamily = Ui.IconFont, FontSize = 12, Width = 22, Text = check == true ? "" : "", VerticalAlignment = VerticalAlignment.Center };
            var label = Ui.Label(13, Ui.Text);
            label.Text = text;
            label.Width = OpenW - 90;
            var row = Ui.Button("", 13, () => { Unlock(restoreFocus: true); run?.Invoke(); });
            row.Content = new StackPanel { Orientation = Orientation.Horizontal, Children = { mark, label } };
            System.Windows.Automation.AutomationProperties.SetName(row, text);
            row.Padding = new Thickness(10, 6, 10, 6);
            list.Children.Add(row);
        }
        _menuShown = true;
        OpenContent.Children.Clear();
        OpenContent.Children.Add(list);
        _openDelay.Stop();
        _closeDelay.Stop();
        _locked = true;
        _lockWatch.Start();
        if (_open) FitOpenHeight(); else SetOpen(true);
    }

    // ---- teclado: a ilha só pega o foco quando você clica num campo de texto dela, e devolve ao fechar

    IntPtr _hwnd, _previousForeground;
    bool _hasKeyboard;

    void Island_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        for (var d = e.OriginalSource as DependencyObject; d != null && d != Island;
             d = d is Visual ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d))
            if (d is TextBox) { TakeKeyboard(); return; }
    }

    /// <summary>
    /// Põe a ilha em primeiro plano com o teclado (até perder o foco): campo de texto clicado, e o painel Compartilhar
    /// do Windows, que só aparece para a janela da frente e ignora em silêncio uma janela que nunca pega o foco.
    /// </summary>
    public void TakeKeyboard()
    {
        if (_hasKeyboard) return;
        _hasKeyboard = true;
        _previousForeground = Native.GetForegroundWindow();
        Native.SetNoActivate(_hwnd, false);
        Activate();   // permitido: este processo acabou de receber o clique
        _locked = true;   // digitando, a ilha não fecha quando o cursor sai
        _lockWatch.Start();
    }

    void ReleaseKeyboard(bool restoreFocus)
    {
        if (!_hasKeyboard) return;
        _hasKeyboard = false;
        Keyboard.ClearFocus();
        Native.SetNoActivate(_hwnd, true);
        if (restoreFocus && _previousForeground != IntPtr.Zero) Native.SetForegroundWindow(_previousForeground);
    }

    // Soltou o botão ou perdeu a captura (Alt+Tab no meio do arraste): fim do arraste.
    void Island_LostMouseCapture(object sender, MouseEventArgs e)
    {
        if (_dragging)
        {
            var v = DragVelocity();
            // Jogou para cima: vira alça em vez de deslizar. Encostada no topo, o cursor só sobe uns 15 px até a borda,
            // então soltar batendo na borda ainda subindo também vale.
            bool flungUp = v.Y < -1.0 && -v.Y > Math.Abs(v.X);
            bool hitTop = CursorDip().Y <= ScreenTopDip() + 2 && v.Y < -0.2;
            if (flungUp || hitTop) { EndDrag(); Top = ScreenTopDip(); SetTucked(true); }
            else if (v.Length > 0.4 && Ui.Motion) StartInertia(v);
            else EndDrag();
        }
        _pressed = _dragging = false;
        _dragSamples.Clear();
    }

    void EndDrag()
    {
        double top = ScreenTopDip();
        if (Top < top + 12) Top = top;   // perto do topo: encaixa como entalhe
        SavePosition();
    }

    // ---- ceder ao cursor (Atoll): cursor chegando rápido na ilha compacta está a caminho de outra coisa (abas,
    // barra de título); ela fica quase invisível e o clique atravessa. Parado 350 ms nela, ou no topo da tela, volta.

    readonly DispatcherTimer _cursorWatch = new() { Interval = CursorNear };
    static readonly TimeSpan CursorNear = TimeSpan.FromMilliseconds(33), CursorFar = TimeSpan.FromMilliseconds(100);
    readonly Queue<(long Ms, Point At)> _cursorTrail = new();
    bool _yielding;
    long _restSince;

    Point _cursorLast;

    // 30 vezes por segundo: o barato primeiro; "em cima da ilha" (transformação pela árvore visual) só quando importa.
    void WatchCursor()
    {
        if (_hwnd == IntPtr.Zero) return;   // a janela ainda não foi criada
        var p = CursorDip();
        long now = _clock.ElapsedMilliseconds;
        if (p != _cursorLast) { _cursorLast = p; _cursorMovedAt = Environment.TickCount64; }
        // Longe da ilha, 10 vezes por segundo bastam para o rastro; a 150 DIP dela, 30, para ceder a tempo.
        // Cada passo de timer custa ao WPF rearmar o timer do Windows (SetTimer/KillTimer).
        double w = Island.ActualWidth * _scale, h = (Island.Margin.Top + Island.ActualHeight) * _scale;
        var near = new Rect(Left + (Width - w) / 2 - 150, Top - 150, w + 300, h + 300);
        var next = near.Contains(p) ? CursorNear : CursorFar;
        if (_cursorWatch.Interval != next) _cursorWatch.Interval = next;
        _cursorTrail.Enqueue((now, p));
        while (_cursorTrail.Count > 1 && now - _cursorTrail.Peek().Ms > 120) _cursorTrail.Dequeue();
        if (_open || _locked || _pressed || !IsVisible || Tucked) { if (_yielding) StopYield(); return; }
        var (t0, p0) = _cursorTrail.Peek();
        double speed = now > t0 ? (p - p0).Length / (now - t0) : 0;   // DIP por ms
        if (!_yielding)
        {
            // Botão esquerdo apertado = arrastando algo (um arquivo para a prateleira): a ilha não cede.
            if (speed > 1.2 && CursorOnIsland() && !Native.KeyDown(0x01)) StartYield(now);
            return;
        }
        if (!CursorOnIsland()) { StopYield(); return; }
        if (speed > 0.05) _restSince = now;
        if (p.Y <= ScreenTopDip() + 1 || now - _restSince > 350) StopYield();
    }

    void StartYield(long now)
    {
        _yielding = true;
        _restSince = now;
        _openDelay.Stop();
        Native.SetClickThrough(_hwnd, true);
        FadeContent(0.12, 150);
    }

    void StopYield()
    {
        _yielding = false;
        _faded = false;
        Native.SetClickThrough(_hwnd, false);
        FadeContent(1, 180);
        if (CursorOnIsland() && !_open) _openDelay.Start();   // descansou nela: segue como um hover normal
    }

    // Aura (Aparência): a borda acende com o som que está tocando (pico da saída padrão, sem pacote), na cor de destaque.
    // Por dentro da borda: brilho por fora teria pixels semitransparentes em volta, e eles bloqueariam cliques.
    readonly Border _aura = new() { BorderThickness = new Thickness(1.5), BorderBrush = Ui.Accent, Opacity = 0, IsHitTestVisible = false };
    double _auraLevel;
    bool _auraOn;
    TimeSpan _auraEvery = Frames.Fast;   // o passo que a aura pede ao relógio dos quadros (Frames)

    void AuraFrame(double dt)
    {
        float peak = CoreAudio.Peak();
        _auraLevel = peak > _auraLevel ? peak : _auraLevel * Math.Pow(0.86, dt / 0.033);   // sobe na hora, desce devagar
        bool shown = IsVisible && !Tucked;
        double target = !_auraOn || !shown ? 0 : Math.Min(1, _auraLevel * 1.5);
        if (Math.Abs(_aura.Opacity - target) > 0.01) _aura.Opacity = target;
        GlowFrame(Math.Min(1, _auraLevel * 1.5));
        bool petBusy = false;
        if (_petOn && IsVisible) { var c = Forms.Cursor.Position; petBusy = _pet.Frame(_auraLevel, new Point(c.X, c.Y), Native.IdleMilliseconds(), Ui.Motion, _urgent); }
        // 10 quadros por segundo bastam sem som, com o brilho na compacta parada (aberta ele segue o mouse; abrindo ou
        // fechando, acompanha a forma) e o personagem quieto (dormindo, olhando o cursor parado): o brilho respira devagar
        // e a aura está apagada. Escondida ou em alça, nada disso aparece. O som, a abertura ou o personagem se mexendo
        // voltam a 30 no passo seguinte.
        bool quiet = !shown || _auraLevel < 0.02 && !(_glowOn && (_open || Openness > 0.001)) && !petBusy;
        var next = quiet ? AuraIdle : Frames.Fast;
        if (next != _auraEvery) { _auraEvery = next; Frames.Run(this, AuraFrame, next); }
    }

    static readonly TimeSpan AuraIdle = TimeSpan.FromMilliseconds(100);

    // Brilho (Aparência), à moda do "aura" (Core Glow) e do "Glow" do 21st.dev: um núcleo de luz em gradiente radial,
    // a cor de destaque clareada no meio e pura em volta, subindo do pé da ilha. Respira devagar, passeia de um lado
    // ao outro, cresce com o som e, com a ilha aberta, vai atrás do mouse. Dentro da forma da ilha (os mesmos cantos):
    // brilho por fora bloquearia cliques. Raio em pixels, baixo na aberta, para não lavar o texto.
    readonly Border _glow = new() { IsHitTestVisible = false, Opacity = 0 };
    readonly RadialGradientBrush _glowLight = new() { MappingMode = BrushMappingMode.Absolute };
    readonly System.Diagnostics.Stopwatch _glowClock = System.Diagnostics.Stopwatch.StartNew();
    Color _glowColor;
    double _glowX = 0.5;
    bool _glowOn;

    void GlowFrame(double level)
    {
        if (!_glowOn || Tucked || !IsVisible) { if (_glow.Opacity != 0) _glow.Opacity = 0; return; }
        var accent = Ui.Accent.Color;
        if (accent != _glowColor) { _glowColor = accent; _glowLight.GradientStops = Ui.Frozen(GlowStops(accent)); }
        double t = Ui.Motion ? _glowClock.Elapsed.TotalSeconds : 0, breathe = 0.5 + 0.5 * Math.Sin(t * 2 * Math.PI / 4.5);
        double x = 0.5 + 0.12 * Math.Sin(t * 2 * Math.PI / 9);
        if (_open && Island.IsMouseOver) x = Math.Clamp(Mouse.GetPosition(Island).X / Math.Max(1, Island.ActualWidth), 0.1, 0.9);
        _glowX = Ui.Motion ? _glowX + (x - _glowX) * 0.15 : 0.5;
        double w = Island.ActualWidth, h = Island.ActualHeight, reach = Math.Min(h, 110) * (0.9 + 0.15 * breathe + 0.3 * level);
        _glowLight.Center = _glowLight.GradientOrigin = new Point(Math.Round(_glowX * w, 1), Math.Round(h + 6, 1));
        _glowLight.RadiusX = Math.Round(w * (0.42 + 0.06 * breathe + 0.12 * level), 1);
        _glowLight.RadiusY = Math.Round(reach, 1);
        _glow.Opacity = Math.Round(Math.Min(1, (_open ? 0.5 : 0.7) + 0.25 * breathe + 0.3 * level), 2);
    }

    static GradientStopCollection GlowStops(Color c)
    {
        static byte Light(byte v) => (byte)(v + (255 - v) * 0.4);
        return
        [
            new GradientStop(Color.FromArgb(0xA0, Light(c.R), Light(c.G), Light(c.B)), 0),
            new GradientStop(Color.FromArgb(0x50, c.R, c.G, c.B), 0.45),
            new GradientStop(Color.FromArgb(0, c.R, c.G, c.B), 1),
        ];
    }

    // Personagem (Aparência): sentado à esquerda da compacta; aberta ou em alça, some junto com o conteúdo da compacta.
    readonly PetLayer _pet = new() { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top };
    bool _urgent;   // algo urgente (Claude esperando, fim do timer): alça laranja e personagem atento
    bool _petOn;

    // Estações (Aparência): só na compacta, visível e com movimento; aberta, em alça ou escondida, param.
    readonly SeasonLayer _seasons = new();
    bool _seasonsOn;

    void UpdateSeasons() => _seasons.Run(_seasonsOn && Ui.Motion && !_open && !Tucked && IsVisible, Settings.Southern);

    // Transparência quando ociosa (Configurações): nada acontecendo e o mouse longe por 5 s, a compacta vai a 35%;
    // hover ou atividade nova trazem de volta na hora.
    bool _faded;
    long _idleSince = Environment.TickCount64;

    void WatchIdle()
    {
        bool idle = Settings.IdleFade && !_open && !_yielding && !Tucked && IsVisible && _active.Count == 0 && !CursorOnIsland();
        long now = Environment.TickCount64;
        if (!idle) { _idleSince = now; Unfade(); return; }
        if (!_faded && now - _idleSince > 5000) { _faded = true; FadeContent(0.35, 600); }
    }

    void Unfade()
    {
        if (!_faded) return;
        _faded = false;
        FadeContent(1, 200);
    }

    void FadeContent(double to, int ms)
    {
        var root = (UIElement)Content;
        root.BeginAnimation(OpacityProperty, Ui.Motion
            ? new DoubleAnimation(to, TimeSpan.FromMilliseconds(ms)) : null);
        if (!Ui.Motion) root.Opacity = to;
    }

    // ---- inércia: solta com velocidade, a ilha desliza e para com atrito

    readonly System.Diagnostics.Stopwatch _clock = System.Diagnostics.Stopwatch.StartNew();
    readonly Queue<(long Ms, Point At)> _dragSamples = new();
    Vector _velocity;   // DIP por ms
    long _lastFrame;

    // Velocidade do cursor nos últimos 100 ms do arraste.
    Vector DragVelocity()
    {
        while (_dragSamples.Count > 1 && _clock.ElapsedMilliseconds - _dragSamples.Peek().Ms > 100) _dragSamples.Dequeue();
        if (_dragSamples.Count < 2) return default;
        var (t0, p0) = _dragSamples.Peek();
        var (t1, p1) = _dragSamples.Last();
        return t1 > t0 ? (p1 - p0) / (t1 - t0) : default;
    }

    void StartInertia(Vector v)
    {
        _velocity = v;
        _lastFrame = _clock.ElapsedMilliseconds;
        _inertia = true;
        CompositionTarget.Rendering += InertiaFrame;
        StartLiquid();
    }

    // ---- física líquida (Aparência): uma mola amortecida deforma a compacta na direção do movimento (arraste e
    // deslize); quando ela para, balança um pouco e volta. Estica num eixo e afina no outro (volume quase igual).

    readonly ScaleTransform _liquid = new();
    Vector _stretch, _stretchSpeed;
    long _liquidLast;
    bool _liquidOn, _liquidRunning, _inertia;

    /// <summary>Um passo da mola (dt em ms): puxa para o alvo, com atrito baixo para balançar umas vezes.</summary>
    static (Vector X, Vector V) Spring(Vector x, Vector v, Vector target, double dt)
    {
        const double Stiffness = 180, Damping = 9;   // por segundo; amortecimento ~0,34: passa do ponto e volta
        double s = dt / 1000;
        v += (-(x - target) * Stiffness - v * Damping) * s;
        return (x + v * s, v);
    }

    void StartLiquid()
    {
        if (!_liquidOn || !Ui.Motion || _liquidRunning) return;
        _liquidRunning = true;
        _liquidLast = _clock.ElapsedMilliseconds;
        ((FrameworkElement)Content).RenderTransform = _liquid;
        CompositionTarget.Rendering += LiquidFrame;
    }

    void LiquidFrame(object? sender, EventArgs e)
    {
        long now = _clock.ElapsedMilliseconds;
        double dt = Math.Clamp(now - _liquidLast, 1, 50);
        _liquidLast = now;
        // Alvo: velocidade do arraste ou do deslize (DIP por ms; 2 = jogada forte), só com a ilha compacta.
        var v = _dragging ? DragVelocity() : _inertia ? _velocity : default;
        var target = Openness > 0.01 ? default : new Vector(Math.Min(0.22, Math.Abs(v.X) * 0.1), Math.Min(0.22, Math.Abs(v.Y) * 0.1));
        (_stretch, _stretchSpeed) = Spring(_stretch, _stretchSpeed, target, dt);
        // Centro: o meio da ilha; no entalhe, o topo (ela continua colada na borda da tela).
        _liquid.CenterX = BaseWidth / 2;
        _liquid.CenterY = _floating ? FloatGap + CompactH / 2 : 0;
        _liquid.ScaleX = 1 + _stretch.X - _stretch.Y * 0.5;
        _liquid.ScaleY = 1 + _stretch.Y - _stretch.X * 0.5;
        if (_dragging || _inertia || _stretch.Length > 0.002 || _stretchSpeed.Length > 0.01) return;
        CompositionTarget.Rendering -= LiquidFrame;
        _liquidRunning = false;
        _stretch = _stretchSpeed = default;
        _liquid.ScaleX = _liquid.ScaleY = 1;
    }

    void InertiaFrame(object? sender, EventArgs e)
    {
        long now = _clock.ElapsedMilliseconds;
        double dt = Math.Min(50, now - _lastFrame);
        _lastFrame = now;
        _velocity *= Math.Exp(-dt / 110);   // perde ~63% da velocidade a cada 110 ms
        double islandW = Island.ActualWidth * _scale;
        double minLeft = SystemParameters.VirtualScreenLeft - (Width - islandW) / 2;
        double maxLeft = SystemParameters.VirtualScreenLeft + SystemParameters.VirtualScreenWidth - (Width + islandW) / 2;
        double minTop = ScreenTopDip(), maxTop = SystemParameters.VirtualScreenTop + SystemParameters.VirtualScreenHeight - Island.ActualHeight;
        double left = Left + _velocity.X * dt, top = Top + _velocity.Y * dt;
        // Bateu na borda da tela: para naquele eixo.
        if (left < minLeft || left > maxLeft) { left = Math.Clamp(left, minLeft, maxLeft); _velocity.X = 0; }
        if (top < minTop || top > maxTop) { top = Math.Clamp(top, minTop, maxTop); _velocity.Y = 0; }
        var dpi = VisualTreeHelper.GetDpi(this);
        Native.Move(_hwnd, (int)Math.Round(left * dpi.DpiScaleX), (int)Math.Round(top * dpi.DpiScaleY));
        if (_velocity.Length > 0.02) return;
        CompositionTarget.Rendering -= InertiaFrame;
        _inertia = false;
        EndDrag();
    }

    void Unlock(bool restoreFocus)
    {
        ReleaseKeyboard(restoreFocus);
        _locked = false;
        _lockWatch.Stop();
        SetOpen(false);
    }

    void SetOpen(bool open)
    {
        if (_open == open) return;
        KickGlass();   // a película segue o brilho da área nova (aberta pega mais tela)
        _open = open;
        UpdateStatus();
        UpdateSeasons();
        // Ilha inteligente: abre na aba do que a compacta mostra (timer rodando abre o Timer), com o ativo em cima.
        // O menu do botão direito já pôs o conteúdo dele; fechando, as abas voltam.
        if (open && !_menuShown) ShowPage(_shown is { Priority: > 1 } activity && _pages.Contains(activity.Page) ? activity.Page : _page);
        if (!open && _menuShown) { _menuShown = false; ShowPage(_page); }
        if (open) FitOpenHeight();
        // "Efeitos de animação" desligado no Windows: abre e fecha sem animar.
        BeginAnimation(OpennessProperty, Ui.Motion
            ? new DoubleAnimation(open ? 1 : 0, TimeSpan.FromMilliseconds(250))
            {
                EasingFunction = new BackEase { Amplitude = 0.3, EasingMode = EasingMode.EaseOut },
            }
            : null);
        if (!Ui.Motion) SetValue(OpennessProperty, open ? 1.0 : 0.0);
    }

    void ApplyOpenness()
    {
        double p = Openness, t = Tuck;
        Island.Width = Lerp(Lerp(CompactW, OpenW, p), HandleW, t);
        Island.Height = Lerp(Lerp(CompactH, _openH, p), HandleH, t);
        double r = Lerp(Lerp(_floating ? CompactH / 2 : CompactR, OpenR, p), HandleH / 2, t);
        double x = (BaseWidth - Island.Width) / 2;
        Island.CornerRadius = _aura.CornerRadius = _glow.CornerRadius = _floating ? new CornerRadius(r) : new CornerRadius(0, 0, r, r);
        // Recorte novo = vidro redesenhado: só quando a forma mudou (Settings.Changed e a altura aberta passam por aqui
        // com a ilha parada).
        var clip = (x, Island.Width, Island.Height, r, _floating);
        if (clip != _clipShape)
        {
            _clipShape = clip;
            Glass.Clip = _floating
                ? Ui.Frozen(new RectangleGeometry(new Rect(x, FloatGap, Island.Width, Island.Height), r, r))
                : NotchShape(x, Island.Width, Island.Height, r);
        }
        CompactContent.Opacity = CompactDots.Opacity = Math.Clamp(1 - p * 2, 0, 1) * Math.Clamp(1 - t * 2, 0, 1);
        _handleBar.Opacity = Math.Clamp(t, 0, 1);
        _pet.Opacity = CompactContent.Opacity;
        OpenContent.Opacity = Math.Clamp(p * 2 - 1, 0, 1);
        // Fechada, o conteúdo aberto (progresso, timer, CPU) não é desenhado: cada quadro redesenha a
        // janela transparente inteira. Hidden ainda é medido, então FitOpenHeight continua certo.
        OpenContent.Visibility = OpenContent.Opacity > 0 ? Visibility.Visible : Visibility.Hidden;
        // O mesmo com a compacta (aberta ou em alça): o disco da música e o arco do Claude param de girar escondidos.
        CompactContent.Visibility = CompactContent.Opacity > 0 ? Visibility.Visible : Visibility.Hidden;
        UpdateGlassArea();
    }

    // O vidro copia só a tela atrás da ilha, com folga para o desfoque e a mola da abertura: a área aberta assim que
    // ela começa a abrir, a compacta (que cobre a alça) só quando termina de fechar, senão a parte que ainda está
    // encolhendo ficaria sem vidro.
    (int X, int Y, int W, int H) _glassArea;

    void UpdateGlassArea()
    {
        if (_backdrop == null) return;
        const double Margin = 24;
        bool open = _open || Openness > 0.001;
        double w = (open ? OpenW : CompactW) + 2 * Margin;
        double h = (_floating ? FloatGap : 0) + (open ? _openH : CompactH) + Margin;
        double x = Math.Max(0, (BaseWidth - w) / 2);
        w = Math.Min(w, BaseWidth);
        h = Math.Min(h, BaseHeight);
        double kx = _scale * _dpi.DpiScaleX, ky = _scale * _dpi.DpiScaleY;   // DIP do conteúdo -> pixels da tela
        var area = ((int)(x * kx), 0, (int)Math.Ceiling(w * kx), (int)Math.Ceiling(h * ky));
        if (area == _glassArea) return;
        _glassArea = area;
        _backdrop.SetArea(area.Item1, area.Item2, area.Item3, area.Item4);
    }

    (double X, double W, double H, double R, bool Floating) _clipShape = (double.NaN, 0, 0, 0, false);

    static double Lerp(double a, double b, double t) => a + (b - a) * t;

    // Estado para leitor de tela (e para os testes de UI Automation): compacta, aberta ou alça.
    void UpdateStatus() => System.Windows.Automation.AutomationProperties.SetItemStatus(this, L.T(Tucked ? "alça" : _open ? "aberta" : "compacta"));

#if DEBUG
    /// <summary>Teste visual (--render): espera os módulos carregarem, desenha a janela num PNG e fecha o app.</summary>
    public void RenderToFile(string path, string? page)
    {
        var wait = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
        wait.Tick += (_, _) =>
        {
            wait.Stop();
            if (page != null) { SetOpen(true); ShowPage(page); FitOpenHeight(); }   // depois de abrir: a ilha inteligente escolheria a aba da atividade
            var settle = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(600) };
            settle.Tick += (_, _) =>
            {
                settle.Stop();
                var root = (FrameworkElement)Content;
                var bitmap = new System.Windows.Media.Imaging.RenderTargetBitmap((int)Width, (int)Height, 96, 96, PixelFormats.Pbgra32);   // com a escala das Configurações
                bitmap.Render(root);
                var png = new System.Windows.Media.Imaging.PngBitmapEncoder();
                png.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bitmap));
                using (var file = System.IO.File.Create(path)) png.Save(file);
                Application.Current.Shutdown();
            };
            settle.Start();
        };
        wait.Start();
    }
#endif

    // ---- vidro

    Native.WinEventProc? _foregroundHook;   // campo: o delegate precisa viver enquanto o gancho existir

    /// <summary>
    /// Algo mudou para o vidro (imagem nova, aberta/fechada, modo, visibilidade): volta a publicar. No relógio dos
    /// quadros (Frames), no mesmo passo do brilho: num timer próprio, cada imagem nova virava um quadro a mais.
    /// </summary>
    void KickGlass()
    {
        if (_backdrop == null || _glassRunning) return;
        _glassRunning = true;
        Frames.Run(_backdrop, _glassFrame ??= _ => RefreshGlass(), GlassEvery);
    }

    // 10 por segundo mesmo com outro efeito a 30 (Frames roda cada um no passo dele): cada imagem publicada é uma cópia
    // na thread da interface (WritePixels) e uma textura nova enviada pela thread de desenho, e o vidro é desfocado.
    static readonly TimeSpan GlassEvery = TimeSpan.FromMilliseconds(100);
    Action<double>? _glassFrame;

    void StopGlass()
    {
        _glassRunning = false;
        Frames.Stop(_backdrop!);
    }

    void RefreshGlass()
    {
        var backdrop = _backdrop!;
        // Escondida em tela cheia, dentro das capturas, foto, gráficos leves ou fundo sólido: a thread da cópia dorme e a publicação para.
        // Dentro das capturas (Replay/Overlay da NVIDIA ligado) a cópia pegaria a própria ilha, então o vidro fica sem
        // desfoque: a película fosca translúcida deixa a tela de trás aparecer sem tirar a ilha das gravações.
        if (!IsVisible || !_excluded || _photo != null || _lightGraphics || _solidBackground)
        {
            backdrop.Active = false;
            StopGlass();
            Brush plain = _photo ?? (!_excluded && !_lightGraphics && !_solidBackground ? _frost : _solid);
            if (IsVisible && Island.Background != plain) { Island.Background = plain; Backdrop.Source = null; }
            return;
        }
        backdrop.Active = true;
        if (Island.Background != _tint) Island.Background = _tint;
        bool fresh = backdrop.Present();
        // Voltando do fundo sólido a imagem pode estar desligada, então confere sempre.
        if (Backdrop.Source != backdrop.Bitmap) Backdrop.Source = backdrop.Bitmap;
        if (backdrop.Bitmap == null) return;   // a primeira cópia ainda não chegou
        var (ox, oy) = backdrop.Origin;   // onde a imagem foi copiada, em pixels a partir do canto da janela
        double kx = _scale * _dpi.DpiScaleX, ky = _scale * _dpi.DpiScaleY;
        if (fresh)
        {
            // No lugar e no tamanho da área copiada: abrindo ou fechando, a imagem velha não estica até chegar a nova.
            Backdrop.Margin = new Thickness(ox / kx, oy / ky, 0, 0);
            Backdrop.Width = backdrop.Bitmap.PixelWidth * ScreenBackdrop.Scale / kx;
            Backdrop.Height = backdrop.Bitmap.PixelHeight * ScreenBackdrop.Scale / ky;
        }
        // Película adaptativa, como o vidro do iPhone: fundo claro atrás da ilha pede película mais escura
        // para o texto claro continuar legível (28% sobre preto, 62% sobre branco: o desfoque já tira o detalhe que
        // atrapalharia a leitura, então dá para deixar a tela de trás aparecer bem mais), com transição suave.
        // Tema claro (película clara, texto escuro): o contrário, fundo escuro atrás pede película mais forte.
        // O brilho só muda com imagem nova ou com a ilha de outro tamanho (abrindo, a área medida cresce sobre a mesma
        // imagem); nos passos em que a película só anda até o alvo, usa o da última medida.
        var size = (Island.ActualWidth, Island.ActualHeight);
        if (fresh || size != _lightSize || double.IsNaN(_backdropLight))
        {
            _lightSize = size;
            var r = Native.WindowRect(_hwnd);
            var tl = Island.PointToScreen(new Point(0, 0));
            var br = Island.PointToScreen(new Point(Island.ActualWidth, Island.ActualHeight));
            const int k = ScreenBackdrop.Scale;
            _backdropLight = backdrop.Luminance((int)(tl.X - r.Left - ox) / k, (int)(tl.Y - r.Top - oy) / k, (int)(br.X - tl.X) / k, (int)(br.Y - tl.Y) / k);
        }
        double light = Ui.IsLight(_solid.Color) ? 1 - _backdropLight : _backdropLight;
        double target = Math.Clamp(0.28 + 0.34 * light, 0.28, 0.62);
        _tintAlpha += (target - _tintAlpha) * 0.35;
        // A película tem a cor de fundo escolhida nas Configurações (preto por padrão).
        var c = _solid.Color;
        _tint.Color = Color.FromArgb((byte)(255 * _tintAlpha), c.R, c.G, c.B);
        // Imagem publicada e película no lugar: para até a próxima imagem ou mudança (KickGlass).
        if (!fresh && Math.Abs(target - _tintAlpha) < 0.004) StopGlass();
    }

    readonly SolidColorBrush _tint = new(Color.FromArgb(0x66, 0, 0, 0)), _solid = new(Colors.Black);
    double _tintAlpha = 0.3, _backdropLight = double.NaN;   // brilho da última imagem publicada atrás da ilha
    (double W, double H) _lightSize;                         // tamanho da ilha quando ele foi medido
    bool _solidBackground;

    // Vidro sem desfoque (a ilha dentro das capturas): película fosca translúcida na cor de fundo (~61–69%), um pouco
    // mais clara e densa em cima, como o reflexo do liquid glass; a borda iluminada já vem do BorderBrush do XAML.
    // Pincel novo só quando a cor de fundo muda (ApplySettings), congelado.
    Brush _frost = FrostBrush(Colors.Black);
    Color _frostColor = Colors.Black;

    static Brush FrostBrush(Color c)
    {
        static Color Mix(Color c, double white, byte alpha) => Color.FromArgb(alpha,
            (byte)(c.R + (255 - c.R) * white), (byte)(c.G + (255 - c.G) * white), (byte)(c.B + (255 - c.B) * white));
        return Ui.Frozen(new LinearGradientBrush(new GradientStopCollection
        {
            new GradientStop(Mix(c, 0.14, 0xB0), 0),
            new GradientStop(Mix(c, 0.05, 0xA8), 0.22),
            new GradientStop(Mix(c, 0, 0xA0), 0.6),
            new GradientStop(Mix(c, 0, 0x9C), 1),
        }, 90));   // 90°: de cima para baixo
    }

    // Foto de fundo (Aparência): no lugar do vidro, cortada para cobrir a ilha, com película da cor de fundo a 50%
    // para o texto continuar legível. Lida uma vez por arquivo (miniatura de 800 px); a película refaz a cada mudança.
    Brush? _photo;
    BitmapSource? _photoBitmap;
    string _photoPath = "";

    void ApplyPhoto()
    {
        string path = Settings.BackgroundImage;
        if (path != _photoPath) { _photoPath = path; _photoBitmap = LoadPhoto(path); }
        _photo = _photoBitmap == null ? null : PhotoBrush(_photoBitmap, _solid.Color);
        if (_backdrop == null) Island.Background = _photo ?? _solid;   // sem vidro (transparência do Windows desligada)
        KickGlass();   // foto, sólido ou vidro: o timer do vidro decide
    }

    static BitmapSource? LoadPhoto(string path)
    {
        if (path.Length == 0 || !File.Exists(path)) return null;
        try
        {
            var image = new BitmapImage();
            image.BeginInit();
            image.UriSource = new Uri(path);
            image.DecodePixelWidth = 800;
            image.CacheOption = BitmapCacheOption.OnLoad;   // solta o arquivo
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch (Exception ex) when (ex is IOException or NotSupportedException or UriFormatException or FileFormatException or ArgumentException)
        {
            return null;   // arquivo apagado ou formato que o Windows não abre: volta ao vidro
        }
    }

    static Brush PhotoBrush(BitmapSource photo, Color tint)
    {
        var rect = new Rect(0, 0, photo.Width, photo.Height);
        var film = new SolidColorBrush(Color.FromArgb(0x80, tint.R, tint.G, tint.B));
        var brush = new DrawingBrush(new DrawingGroup { Children = { new ImageDrawing(photo, rect), new GeometryDrawing(film, null, new RectangleGeometry(rect)) } })
        {
            Stretch = Stretch.UniformToFill,
        };
        brush.Freeze();
        return brush;
    }

    // Gráficos leves, como no Atoll: sem aceleração de vídeo ou com a economia de energia do Windows ligada,
    // a ilha para de copiar a tela e fica na cor sólida do fundo; volta ao vidro quando a condição sai.
    bool _lightGraphics;

    void WatchLightGraphics()
    {
        void Update()
        {
            _lightGraphics = (RenderCapability.Tier >> 16) < 2 || Diagnostics.SafeMode ||
                Windows.System.Power.PowerManager.EnergySaverStatus == Windows.System.Power.EnergySaverStatus.On;
            KickGlass();
        }
        Update();
        RenderCapability.TierChanged += (_, _) => Update();
        Windows.System.Power.PowerManager.EnergySaverStatusChanged += (_, _) => Dispatcher.BeginInvoke(Update);
    }

    // Fora das capturas, os prints das ações rápidas não pegam a ilha e o vidro não copia a si mesmo. Mas a NVIDIA
    // recusa a tela inteira se houver uma janela fora delas (Nvidia.ShadowPlayActive): com o Replay/Overlay dela ligado
    // (mesmo com a captura da área de trabalho desligada), a ilha entra nas capturas e o vidro fica translúcido, sem
    // desfoque (_frost). Segue a opção da NVIDIA ao vivo; "Forçar desfoque" (Settings.ForceGlass) mantém a ilha fora das
    // capturas mesmo assim.
    bool _excluded;

    /// <summary>A ilha sai em prints e gravações (o Replay/Overlay da NVIDIA está ligado).</summary>
    public bool InCaptures => !_excluded;

    void ApplyCaptureMode()
    {
        bool exclude = !Nvidia.ShadowPlayActive || Settings.ForceGlass;
        if (exclude == _excluded) return;
        if (!exclude && _backdrop != null) _backdrop.Active = false;   // para de copiar antes de a ilha entrar na tela copiada
        if (Native.ExcludeFromCapture(_hwnd, exclude)) _excluded = exclude;
        System.Diagnostics.Debug.Assert(Native.ExcludedFromCapture(_hwnd) == _excluded);
        KickGlass();
    }

    /// <summary>O Ctrl+Alt+O ficou com a ilha (outro programa pode ter pego antes).</summary>
    public bool HotkeyRegistered { get; private set; }

    /// <summary>Para o diagnóstico: "vidro" ou por que a ilha está sem ele (na ordem em que RefreshGlass decide).</summary>
    public string BackgroundState =>
        _backdrop == null || !TransparencyEnabled() ? "sólido (Efeitos de transparência desligados no Windows)" :
        _solidBackground ? "sólido (escolhido na Aparência)" :
        Diagnostics.SafeMode ? "sólido (modo leve: a última abertura caiu com erro)" :
        _lightGraphics ? "sólido (gráficos leves: sem aceleração de vídeo ou economia de energia)" :
        !_excluded ? "vidro translúcido sem desfoque (o Replay/Overlay da NVIDIA está ligado: a ilha aparece nas gravações)" : "vidro";

    /// <summary>
    /// Aviso curto para a aba Aparência, com o Vidro escolhido: por que ele está sem desfoque ou sólido; "" quando o
    /// vidro está completo (e a NVIDIA não está sendo impedida de gravar).
    /// </summary>
    public string GlassNote =>
        _photo != null || _solidBackground ? "" :
        _backdrop == null || !TransparencyEnabled() ? L.T("Sem vidro: os Efeitos de transparência do Windows estão desligados (ligados de novo, reabra a ilha).") :
        _lightGraphics ? L.T("Sem vidro: modo leve (sem aceleração de vídeo, economia de energia ligada ou erro na última abertura).") :
        !_excluded ? L.T("Translúcido sem desfoque: o Replay/Overlay da NVIDIA está ligado e a ilha precisa aparecer nas gravações.") :
        Settings.ForceGlass && Nvidia.ShadowPlayActive ? L.T("Desfoque forçado: enquanto isso, o Replay/gravação da NVIDIA pode parar de funcionar.") : "";

    static bool TransparencyEnabled()
    {
        using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
        return key?.GetValue("EnableTransparency") is not int value || value != 0;
    }

    // Retângulo com os cantos de baixo arredondados, como o Border da ilha, em coordenadas da janela.
    static Geometry NotchShape(double x, double w, double h, double r)
    {
        r = Math.Max(0, Math.Min(r, Math.Min(w / 2, h)));
        var shape = new StreamGeometry();
        using (var c = shape.Open())
        {
            c.BeginFigure(new Point(x, 0), true, true);
            c.LineTo(new Point(x + w, 0), false, false);
            c.LineTo(new Point(x + w, h - r), false, false);
            c.ArcTo(new Point(x + w - r, h), new Size(r, r), 0, false, SweepDirection.Clockwise, false, false);
            c.LineTo(new Point(x + r, h), false, false);
            c.ArcTo(new Point(x, h - r), new Size(r, r), 0, false, SweepDirection.Clockwise, false, false);
        }
        shape.Freeze();
        return shape;
    }
}
