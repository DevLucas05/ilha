using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using Microsoft.Win32;

namespace Ilha;

/// <summary>
/// Widgets de área de trabalho, como no Atoll: janelinhas que ficam atrás das outras janelas (nunca por cima),
/// com o fundo escuro translúcido da ilha. Arrastar move; botão direito troca o tamanho (P, M, G) ou fecha.
/// Quais existem e onde ficam: HKCU\Software\Ilha\Widgets. Param em tela cheia e com a tela bloqueada.
/// </summary>
static class Widgets
{
    public static readonly string[] Kinds = ["Relógio", "Sistema", "Notas", "Fotos", "Clima"];
    const string Key = Settings.Key + @"\Widgets";
    static readonly List<WidgetWindow> Open = [];
    static bool _locked, _fullscreen;

    /// <summary>A ilha já confere a tela cheia a cada 1 s e avisa aqui: uma checagem só para os dois.</summary>
    public static bool Fullscreen { set { _fullscreen = value; UpdatePause(); } }

    /// <summary>Tela cheia na frente ou sessão bloqueada: os widgets param de atualizar.</summary>
    public static bool Paused { get; private set; }

    public static event Action? PausedChanged;

    /// <summary>
    /// Liga o timer de um widget: para com os widgets pausados e de vez quando o widget fecha. Sem isso, o widget
    /// fechado continuava vivo pelo evento estático e o timer rodando para sempre. ready: só roda quando houver o quê.
    /// </summary>
    public static void Run(FrameworkElement widget, DispatcherTimer timer, Func<bool>? ready = null)
    {
        void Follow() => timer.IsEnabled = !Paused && (ready?.Invoke() ?? true);
        PausedChanged += Follow;
        widget.Unloaded += (_, _) => { PausedChanged -= Follow; timer.Stop(); };
        Follow();
    }

    /// <summary>Abre os widgets salvos (no início do app).</summary>
    public static void Start()
    {
        using (var key = Registry.CurrentUser.OpenSubKey(Key))
            foreach (var id in key?.GetSubKeyNames() ?? [])
                Show(id);
        SystemEvents.SessionSwitch += (_, e) => { _locked = e.Reason is SessionSwitchReason.SessionLock; UpdatePause(); };
    }

    static void UpdatePause()
    {
        bool paused = _locked || _fullscreen;
        if (paused == Paused) return;
        Paused = paused;
        PausedChanged?.Invoke();
    }

    /// <summary>Novo widget (tela de Configurações), no canto de cima à direita da tela.</summary>
    public static void Add(string kind)
    {
        string id = Guid.NewGuid().ToString("N");
        var area = SystemParameters.WorkArea;
        using (var key = Registry.CurrentUser.CreateSubKey($@"{Key}\{id}"))
        {
            key.SetValue("Kind", kind);
            key.SetValue("Size", "M");
            key.SetValue("Left", (int)(area.Right - 260 - Open.Count * 24));
            key.SetValue("Top", (int)(area.Top + 80 + Open.Count * 24));
        }
        Show(id);
    }

    public static void RemoveAll()
    {
        foreach (var w in Open.ToList()) w.Remove();
    }

    static void Show(string id)
    {
        using var key = Registry.CurrentUser.OpenSubKey($@"{Key}\{id}");
        if (key?.GetValue("Kind") is not string kind) return;
        FrameworkElement? content = kind switch
        {
            "Relógio" => new ClockWidget(),
            "Sistema" => new SystemWidget(),
            "Notas" => new NoteWidget(id),
            "Fotos" => new PhotoWidget(),
            "Clima" => new WeatherWidget(),
            _ => null,
        };
        if (content == null) return;
        var window = new WidgetWindow(id, kind, content,
            key.GetValue("Size") as string ?? "M", key.GetValue("Left") is int l ? l : 100, key.GetValue("Top") is int t ? t : 100);
        Open.Add(window);
        window.Closed += (_, _) => Open.Remove(window);
        window.Show();
    }

    internal static void Save(string id, string size, double left, double top)
    {
        using var key = Registry.CurrentUser.CreateSubKey($@"{Key}\{id}");
        key.SetValue("Size", size);
        key.SetValue("Left", (int)left);
        key.SetValue("Top", (int)top);
    }

    internal static void Delete(string id) => Registry.CurrentUser.DeleteSubKeyTree($@"{Key}\{id}", throwOnMissingSubKey: false);

    // ---- conjuntos salvos (Configurações): cópias de HKCU\Software\Ilha\Widgets com um nome, em WidgetSets\<nome>.

    const string SetsKey = Settings.Key + @"\WidgetSets";

    public static string[] Sets()
    {
        using var key = Registry.CurrentUser.OpenSubKey(SetsKey);
        return [.. (key?.GetSubKeyNames() ?? []).Order(StringComparer.CurrentCultureIgnoreCase)];
    }

    /// <summary>Guarda os widgets de agora (tipo, tamanho, posição, pasta das fotos); o mesmo nome substitui.</summary>
    public static void SaveSet(string name)
    {
        Registry.CurrentUser.DeleteSubKeyTree($@"{SetsKey}\{name}", throwOnMissingSubKey: false);
        using var from = Registry.CurrentUser.OpenSubKey(Key);
        using var to = Registry.CurrentUser.CreateSubKey($@"{SetsKey}\{name}");
        if (from != null) CopyTree(from, to);
    }

    /// <summary>Troca os widgets abertos pelos do conjunto, com os mesmos ids: cada nota volta com o seu texto.</summary>
    public static void OpenSet(string name)
    {
        using var set = Registry.CurrentUser.OpenSubKey($@"{SetsKey}\{name}");
        if (set == null) return;
        foreach (var w in Open.ToList()) w.Close();   // fecha sem apagar o bilhete das notas
        Registry.CurrentUser.DeleteSubKeyTree(Key, throwOnMissingSubKey: false);
        using (var to = Registry.CurrentUser.CreateSubKey(Key)) CopyTree(set, to);
        foreach (var id in set.GetSubKeyNames()) Show(id);
    }

    public static void DeleteSet(string name) => Registry.CurrentUser.DeleteSubKeyTree($@"{SetsKey}\{name}", throwOnMissingSubKey: false);

    static void CopyTree(RegistryKey from, RegistryKey to)
    {
        foreach (var value in from.GetValueNames()) to.SetValue(value, from.GetValue(value)!, from.GetValueKind(value));
        foreach (var child in from.GetSubKeyNames())
        {
            using var source = from.OpenSubKey(child)!;
            using var target = to.CreateSubKey(child);
            CopyTree(source, target);
        }
    }
}

/// <summary>Moldura de um widget: fundo escuro translúcido, cantos redondos, sempre atrás das outras janelas.</summary>
sealed class WidgetWindow : Window
{
    static readonly Dictionary<string, double> Scales = new() { ["P"] = 0.75, ["M"] = 1, ["G"] = 1.4 };
    const double BaseW = 220, BaseH = 130;
    readonly string _id;
    string _size;

    public WidgetWindow(string id, string kind, FrameworkElement content, string size, double left, double top)
    {
        _id = id;
        _size = Scales.ContainsKey(size) ? size : "M";
        Title = "Ilha — widget " + kind;
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowInTaskbar = false;
        ShowActivated = false;
        ResizeMode = ResizeMode.NoResize;
        (Left, Top) = (left, top);
        Ui.WithFont(this);
        Foreground = Ui.Text;
        Content = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(0xD9, 0x12, 0x12, 0x14)), CornerRadius = new CornerRadius(18),
            BorderBrush = Ui.Track, BorderThickness = new Thickness(1), Padding = new Thickness(14, 10, 14, 10),
            Child = new Viewbox { Stretch = Stretch.Uniform, Child = new Grid { Width = BaseW - 28, Height = BaseH - 20, Children = { content } } },
        };
        ApplySize();
        MouseLeftButtonDown += (_, e) => { if (e.ButtonState == MouseButtonState.Pressed) DragMove(); Save(); };
        ContextMenu = Menu();
        SourceInitialized += (_, _) =>
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            Native.SetToolWindow(hwnd);               // fora do Alt+Tab
            HwndSource.FromHwnd(hwnd).AddHook(StayBehind);
        };
        Loaded += (_, _) => Native.SendToBack(new WindowInteropHelper(this).Handle);
    }

    void ApplySize() => (Width, Height) = (BaseW * Scales[_size], BaseH * Scales[_size]);

    void Save() => Widgets.Save(_id, _size, Left, Top);

    public void Remove()
    {
        Widgets.Delete(_id);
        Close();
    }

    ContextMenu Menu()
    {
        var menu = new ContextMenu();
        foreach (var (size, label) in new[] { ("P", L.T("Pequeno")), ("M", L.T("Médio")), ("G", L.T("Grande")) })
        {
            var item = new MenuItem { Header = label, IsCheckable = true };
            item.Click += (_, _) => { _size = size; ApplySize(); Save(); };
            menu.Items.Add(item);
        }
        menu.Opened += (_, _) => { foreach (MenuItem item in menu.Items.OfType<MenuItem>().Take(3)) item.IsChecked = (string)item.Header == SizeLabel(); };
        menu.Items.Add(new Separator());
        var remove = new MenuItem { Header = L.T("Fechar este widget") };
        remove.Click += (_, _) => Remove();
        menu.Items.Add(remove);
        return menu;
    }

    string SizeLabel() => L.T(_size switch { "P" => "Pequeno", "G" => "Grande", _ => "Médio" });

    // Clicar traria o widget para a frente: o Windows pergunta antes de mudar a ordem, e a resposta é "atrás de tudo".
    IntPtr StayBehind(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        const int WM_WINDOWPOSCHANGING = 0x0046, SWP_NOZORDER = 0x0004;
        if (msg != WM_WINDOWPOSCHANGING) return IntPtr.Zero;
        var pos = Marshal.PtrToStructure<WindowPos>(lParam);
        if ((pos.Flags & SWP_NOZORDER) != 0) return IntPtr.Zero;
        pos.InsertAfter = new IntPtr(1);   // HWND_BOTTOM
        Marshal.StructureToPtr(pos, lParam, false);
        return IntPtr.Zero;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct WindowPos { public IntPtr Hwnd, InsertAfter; public int X, Y, Cx, Cy; public uint Flags; }
}

/// <summary>Relógio grande com a data por extenso.</summary>
sealed class ClockWidget : StackPanel
{
    readonly TextBlock _time = new() { FontSize = 46, FontWeight = FontWeights.Light, HorizontalAlignment = HorizontalAlignment.Center };
    readonly TextBlock _date = new() { FontSize = 13, HorizontalAlignment = HorizontalAlignment.Center };
    readonly DispatcherTimer _tick = new() { Interval = TimeSpan.FromSeconds(1) };

    public ClockWidget()
    {
        VerticalAlignment = VerticalAlignment.Center;
        _date.Foreground = Ui.Dim;
        Children.Add(_time);
        // A data por extenso não cabe com fontes largas (Cascadia): encolhe em vez de cortar.
        Children.Add(new Viewbox { Child = _date, StretchDirection = StretchDirection.DownOnly });
        _tick.Tick += (_, _) => Update();
        Widgets.Run(this, _tick);
        Update();
    }

    void Update()
    {
        var now = DateTime.Now;
        _time.Text = now.ToString("HH:mm", L.Culture);
        _date.Text = now.ToString(L.T("dddd, d 'de' MMMM"), L.Culture);
    }
}

/// <summary>CPU e RAM dos últimos 2 minutos (uma leitura a cada 2 s), em linhas, com o valor de agora.</summary>
sealed class SystemWidget : Grid
{
    const int Samples = 60;
    readonly Queue<int> _cpu = new(), _ram = new();
    readonly Polyline _cpuLine = new() { StrokeThickness = 2, Stroke = Ui.Accent, StrokeLineJoin = PenLineJoin.Round };
    readonly Polyline _ramLine = new() { StrokeThickness = 2, Stroke = Ui.Dim, StrokeLineJoin = PenLineJoin.Round };
    readonly TextBlock _label = new() { FontSize = 12, VerticalAlignment = VerticalAlignment.Top };
    readonly DispatcherTimer _tick = new() { Interval = TimeSpan.FromSeconds(2) };
    (ulong Idle, ulong Total) _last = Native.CpuTimes();

    static SystemWidget() => Debug.Assert(Points([0, 100], 100, 50)[1] == new Point(100, 0) && Points([0, 100], 100, 50)[0].Y == 50);

    public SystemWidget()
    {
        var chart = new Canvas { Margin = new Thickness(0, 22, 0, 0), ClipToBounds = true };
        chart.Children.Add(_ramLine);
        chart.Children.Add(_cpuLine);
        Children.Add(chart);
        Children.Add(_label);
        chart.SizeChanged += (_, _) => Draw(chart);
        _tick.Tick += (_, _) => { Sample(); Draw(chart); };
        Widgets.Run(this, _tick);
    }

    void Sample()
    {
        var now = Native.CpuTimes();
        Push(_cpu, SystemModule.CpuPercent(_last, now));
        _last = now;
        Push(_ram, Native.MemoryLoad());
        _label.Text = $"CPU {_cpu.Last()}%   RAM {_ram.Last()}%   · 2 min";
    }

    static void Push(Queue<int> q, int value)
    {
        q.Enqueue(value);
        while (q.Count > Samples) q.Dequeue();
    }

    void Draw(Canvas chart)
    {
        _cpuLine.Points = new PointCollection(Points(_cpu.ToList(), chart.ActualWidth, chart.ActualHeight));
        _ramLine.Points = new PointCollection(Points(_ram.ToList(), chart.ActualWidth, chart.ActualHeight));
    }

    // Os valores (0–100) da esquerda para a direita: o mais novo encosta na borda direita.
    static List<Point> Points(List<int> values, double w, double h)
    {
        double step = w / (Samples - 1);
        double offset = w - (values.Count - 1) * step;
        return values.Select((v, i) => new Point(offset + i * step, h - v / 100.0 * h)).ToList();
    }
}
