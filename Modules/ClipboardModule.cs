using System.Collections.Specialized;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Threading;

namespace Ilha;

/// <summary>
/// Aba "Ferramentas": histórico da área de transferência (30 itens, só na memória) e ferramentas de texto.
/// Pula o que o programa marca como fora do histórico (gerenciadores de senha), como o histórico do Windows.
/// Clicar num item cola no app em uso: a ilha não pega o foco, então o Ctrl+V vai para ele.
/// </summary>
sealed class ClipboardModule : IIslandModule
{
    const int WM_CLIPBOARDUPDATE = 0x031D, MaxItems = 30;
    static readonly CultureInfo PtBr = CultureInfo.GetCultureInfo("pt-BR");

    readonly Dispatcher _ui = Dispatcher.CurrentDispatcher;
    readonly HwndSource _listener;
    readonly List<Item> _items = [];
    readonly StackPanel _list = new();
    bool _writingOurs;   // a própria ilha está copiando: não volta como item novo

    record Item(string? Text, StringCollection? Files)
    {
        public string Preview => Text != null
            ? Regex.Replace(Text.Trim(), @"\s+", " ")
            : Files!.Count == 1 ? Path.GetFileName(Files[0]!) : L.F("{0} arquivos", Files.Count);
        public bool SameAs(Item other) => Text == other.Text && (Files == null) == (other.Files == null) &&
            (Files == null || Files.Cast<string>().SequenceEqual(other.Files!.Cast<string>()));
    }

    public FrameworkElement CompactView { get; } = new Grid();
    public FrameworkElement ExpandedView { get; }
    public int Priority => 0;
    public string Page => "Ferramentas";
    public string PageGlyph => "";
    public event Action? Changed;

    static ClipboardModule() =>
        System.Diagnostics.Debug.Assert(Transform("olá  mundo\n bom", "clean") == "olá mundo bom" && Transform("olá mundo", "title") == "Olá Mundo");

    public ClipboardModule()
    {
        var title = Ui.Label(12, Ui.Dim);
        title.Text = L.T("Área de transferência");
        var clear = Ui.Button(L.T("Limpar"), 11, () => { _items.Clear(); Rebuild(); }, text: true);
        clear.HorizontalAlignment = HorizontalAlignment.Right;
        var scroll = new ScrollViewer { MaxHeight = 170, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, Content = _list, Margin = new Thickness(0, 4, 0, 10) };

        var tools = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var (label, kind) in new[] { (L.T("MAIÚSCULAS"), "upper"), (L.T("minúsculas"), "lower"), (L.T("Título"), "title"), (L.T("Limpar espaços"), "clean") })
        {
            var b = Ui.Button(label, 11, () => TransformLatest(kind), text: true);
            b.Margin = new Thickness(0, 0, 6, 0);
            tools.Children.Add(b);
        }
        var toolsTitle = Ui.Label(12, Ui.Dim);
        toolsTitle.Text = L.T("No último texto copiado");
        toolsTitle.Margin = new Thickness(0, 0, 0, 4);
        ExpandedView = new StackPanel { Children = { new Grid { Children = { title, clear } }, scroll, toolsTitle, tools } };

        // Janela só de mensagens para receber WM_CLIPBOARDUPDATE.
        _listener = new HwndSource(new HwndSourceParameters("IlhaClipboard") { ParentWindow = new IntPtr(-3) /* HWND_MESSAGE */ });
        _listener.AddHook(WndProc);
        AddClipboardFormatListener(_listener.Handle);
        Rebuild();
    }

    IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WM_CLIPBOARDUPDATE && !_writingOurs) _ui.BeginInvoke(ReadClipboard);
        return IntPtr.Zero;
    }

    void ReadClipboard()
    {
        try
        {
            // As três marcas que gerenciadores de senha usam para pedir "não guarde isto".
            if (Clipboard.ContainsData("ExcludeClipboardContentFromMonitorProcessing") || Clipboard.ContainsData("Clipboard Viewer Ignore") || !AllowedInHistory()) return;
            Item? item = Clipboard.ContainsFileDropList() ? new Item(null, Clipboard.GetFileDropList())
                : Clipboard.ContainsText() ? new Item(Clipboard.GetText(), null) : null;
            if (item == null || (item.Text != null && item.Text.Trim().Length == 0)) return;
            _items.RemoveAll(i => i.SameAs(item));
            _items.Insert(0, item);
            if (_items.Count > MaxItems) _items.RemoveAt(_items.Count - 1);
            Rebuild();
        }
        catch (COMException) { /* outro programa está com a área de transferência aberta: perde esta cópia */ }
    }

    // "CanIncludeInClipboardHistory" = 0 é como gerenciadores de senha pedem para ficar fora do histórico.
    static bool AllowedInHistory()
    {
        if (Clipboard.GetData("CanIncludeInClipboardHistory") is not MemoryStream flag || flag.Length < 4) return true;
        var bytes = new byte[4];
        flag.Read(bytes, 0, 4);
        return BitConverter.ToInt32(bytes) != 0;
    }

    void Rebuild()
    {
        _list.Children.Clear();
        foreach (var item in _items)
        {
            var b = Ui.Button(item.Preview, 12, () => Paste(item), text: true);
            b.HorizontalContentAlignment = HorizontalAlignment.Left;
            b.HorizontalAlignment = HorizontalAlignment.Stretch;
            b.Background = System.Windows.Media.Brushes.Transparent;
            b.Margin = new Thickness(0, 0, 0, 2);
            b.ToolTip = item.Text?.Length > 300 ? item.Text[..300] + "…" : item.Text ?? item.Preview;
            if (b.Content is string s && s.Length > 60) b.Content = s[..60] + "…";
            _list.Children.Add(b);
        }
        if (_items.Count == 0) _list.Children.Add(new TextBlock { Text = L.T("Nada copiado ainda."), Foreground = Ui.Dim, FontSize = 12, Margin = new Thickness(2, 0, 0, 0) });
        Changed?.Invoke();
    }

    void Paste(Item item)
    {
        if (!SetClipboard(item)) return;
        // Ctrl+V para o app em primeiro plano, que continua sendo o seu (a ilha não pega o foco).
        keybd_event(0x11, 0, 0, 0);
        keybd_event(0x56, 0, 0, 0);
        keybd_event(0x56, 0, 2, 0);
        keybd_event(0x11, 0, 2, 0);
    }

    bool SetClipboard(Item item)
    {
        _writingOurs = true;
        try
        {
            if (item.Files != null) Clipboard.SetFileDropList(item.Files);
            else Clipboard.SetText(item.Text!);
            _items.RemoveAll(i => i.SameAs(item));
            _items.Insert(0, item);
            Rebuild();
            return true;
        }
        catch (COMException) { return false; }
        finally { _ui.BeginInvoke(() => _writingOurs = false, DispatcherPriority.Background); }
    }

    void TransformLatest(string kind)
    {
        var latest = _items.FirstOrDefault(i => i.Text != null);
        if (latest == null) return;
        SetClipboard(new Item(Transform(latest.Text!, kind), null));
    }

    static string Transform(string text, string kind) => kind switch
    {
        "upper" => text.ToUpper(PtBr),
        "lower" => text.ToLower(PtBr),
        "title" => PtBr.TextInfo.ToTitleCase(text.ToLower(PtBr)),
        _ => Regex.Replace(text.Trim(), @"\s+", " "),
    };

    [DllImport("user32.dll")] static extern bool AddClipboardFormatListener(IntPtr hwnd);
    [DllImport("user32.dll")] static extern void keybd_event(byte vk, byte scan, uint flags, uint extra);
}
