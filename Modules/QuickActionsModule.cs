using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace Ilha;

/// <summary>
/// Ações rápidas do Atoll, no topo da aba Ferramentas: recorte e tela inteira (copiados e salvos em Capturas de tela),
/// texto da tela (OCR do Windows), QR e conta-gotas. O resultado aparece na ilha compacta por alguns segundos
/// (a ilha nunca abre sozinha); aberta, a aba mostra o último resultado com "Abrir".
/// </summary>
sealed class QuickActionsModule : IIslandModule
{
    const string CameraGlyph = "\uE722", TextGlyph = "\uE8C8", QrGlyph = "\uED14", VideoGlyph = "\uE714", ErrorGlyph = "\uE783";

    readonly DispatcherTimer _notice = new() { Interval = TimeSpan.FromSeconds(4) };
    readonly TextBlock _compactGlyph = Ui.Glyph("", 13, Ui.Text), _compactText = Ui.Label(12, Ui.Text);
    readonly TextBlock _lastGlyph = Ui.Glyph("", 13, Ui.Text), _lastText = Ui.Label(12, Ui.Dim);
    readonly Ellipse _compactDot = Dot(), _lastDot = Dot();
    readonly CheckIcon _copiedCheck = new(18, Ui.Text) { Visibility = Visibility.Collapsed };
    readonly Button _open;
    string? _target;   // o que o "Abrir" abre: o arquivo do print ou o link do QR
    BitmapSource? _shot;   // último print, para o "Editar"
    readonly Button _edit;
    bool _busy;

    public FrameworkElement CompactView { get; }
    public FrameworkElement ExpandedView { get; }
    public int Priority => _notice.IsEnabled ? 80 : 0;
    public string Page => "Ferramentas";
    public string PageGlyph => "\uE90F";   // a mesma da aba Ferramentas (ClipboardModule)
    public event Action? Changed;

    static QuickActionsModule()
    {
        Debug.Assert(WebLink(" https://exemplo.com/a b ") == "https://exemplo.com/a%20b" && WebLink("file:///C:/Windows/system32/cmd.exe") == null && WebLink("javascript:alert(1)") == null);
    }

    public QuickActionsModule()
    {
        _notice.Tick += (_, _) => { _notice.Stop(); Changed?.Invoke(); };
        _compactText.Margin = _lastText.Margin = new Thickness(7, 0, 0, 0);
        _compactText.MaxWidth = 260;
        CompactView = new StackPanel
        {
            Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center,
            Children = { _compactGlyph, _copiedCheck, _compactDot, _compactText },
        };

        var title = Ui.Label(12, Ui.Dim);
        title.Text = L.T("Ações rápidas");
        var actions = new WrapPanel { Margin = new Thickness(0, 4, 0, 6) };
        foreach (var (label, run) in new (string, Func<Task>)[]
                 { (L.T("Recorte"), RegionShot), (L.T("Tela inteira"), FullShot), (L.T("Texto"), ReadText), ("QR", ReadQr), (L.T("Cor"), PickColor) })
            actions.Children.Add(Ui.Chip(label, () => Run(run)));
        _open = Ui.Button(L.T("Abrir"), 11, Open, text: true);
        _open.Margin = new Thickness(8, 0, 0, 0);
        _edit = Ui.Button(L.T("Editar"), 11, () =>
        {
            if (_shot == null || _target == null) return;
            try { new ScreenshotEditor(_shot, _target).Show(); }
            catch (Exception ex) { Notify(ErrorGlyph, L.F("Não deu: {0}", ex.Message)); }
        }, text: true);
        _edit.Margin = new Thickness(6, 0, 0, 0);
        _edit.Visibility = Visibility.Collapsed;
        _lastText.MaxWidth = 300;
        _lastText.TextWrapping = TextWrapping.Wrap;   // a explicação da NVIDIA é longa
        var last = new StackPanel { Orientation = Orientation.Horizontal, Children = { _lastGlyph, _lastDot, _lastText, _open, _edit }, Visibility = Visibility.Collapsed };
        ExpandedView = new StackPanel { Margin = new Thickness(0, 0, 0, 10), Children = { title, actions } };
        if (Nvidia.Available) ((StackPanel)ExpandedView).Children.Add(NvidiaRow());
        ((StackPanel)ExpandedView).Children.Add(last);
    }

    static Ellipse Dot() => new() { Width = 10, Height = 10, Margin = new Thickness(4, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, Visibility = Visibility.Collapsed };

    // ---- gravação pela NVIDIA App: os últimos minutos (Replay instantâneo) ou gravar/parar

    readonly Dispatcher _ui = Dispatcher.CurrentDispatcher;
    readonly DispatcherTimer _replayCheck = new() { Interval = TimeSpan.FromSeconds(20) };
    FileSystemWatcher? _videos;   // campo: coletado pelo GC, pararia de avisar

    FrameworkElement NvidiaRow()
    {
        int s = Nvidia.ReplaySeconds;
        var row = new WrapPanel { Margin = new Thickness(0, 0, 0, 6) };
        var label = Ui.Label(12, Ui.Dim);
        label.Text = "NVIDIA";
        label.Margin = new Thickness(0, 0, 8, 4);
        row.Children.Add(label);
        foreach (var (text, hotkey) in new[]
                 { (s >= 60 ? L.F("Últimos {0} min", s / 60) : L.F("Últimos {0} s", s), Nvidia.SaveReplay), (L.T("Gravar / parar"), Nvidia.Record), (L.T("Replay liga/desliga"), Nvidia.ToggleReplay) })
        {
            var b = Ui.Chip(text, () => PressNvidia(text, hotkey));
            if (Nvidia.Hotkey(hotkey) is { } keys) b.ToolTip = Nvidia.Describe(keys);
            row.Children.Add(b);
        }
        // Vídeo novo na pasta da NVIDIA (Replay salvo, gravação parada, por aqui ou pelo atalho): aparece na ilha.
        if (Nvidia.Folder is { } folder && Directory.Exists(folder))
        {
            _videos = new FileSystemWatcher(folder, "*.mp4") { IncludeSubdirectories = true, EnableRaisingEvents = true };
            _videos.Created += (_, e) => _ui.BeginInvoke(() => VideoSaved(e.FullPath));
        }
        _replayCheck.Tick += (_, _) =>
        {
            _replayCheck.Stop();
            Notify(ErrorGlyph, L.T("A NVIDIA não salvou. Ligue o Replay e, fora de jogos, a captura da área de trabalho (Alt+Z › Configurações › Controle de privacidade)."));
        };
        return row;
    }

    void PressNvidia(string label, string hotkey)
    {
        if (!Nvidia.Press(hotkey)) { Notify(ErrorGlyph, L.T("O Windows não aceitou o atalho da NVIDIA (programa de administrador na frente?)")); return; }
        Notify(VideoGlyph, $"NVIDIA: {label} ({Nvidia.Describe(Nvidia.Hotkey(hotkey)!)})");
        if (hotkey == Nvidia.SaveReplay) _replayCheck.Start();   // sem vídeo em 20 s, a ilha diz o porquê
    }

    void VideoSaved(string path)
    {
        _replayCheck.Stop();
        Notify(VideoGlyph, L.F("Vídeo salvo: {0}", System.IO.Path.GetFileName(path)), target: path);
    }

    async void Run(Func<Task> action)
    {
        if (_busy) { Notify(CameraGlyph, L.T("Termine ou cancele (Esc) a captura em andamento")); return; }   // um recorte de cada vez
        _busy = true;
        try { await action(); }
        // Disco cheio, pasta sem permissão, área de transferência presa por outro programa: avisa, não derruba a ilha.
        // Qualquer outra falha (OCR sem idioma, captura recusada, seletor fechado de repente) também avisa: async void
        // sem catch derrubaria o app, e o clique ficaria mudo.
        catch (Exception ex)
        {
            Notify(ErrorGlyph, L.F("Não deu: {0}", ex.Message));
        }
        finally { _busy = false; }
    }

    async Task RegionShot()
    {
        var shot = Capture.MonitorUnderCursor(out var bounds);
        if (await RegionPicker.PickRegionAsync(shot, bounds) is { } area) Deliver(area);
    }

    Task FullShot()
    {
        Deliver(Capture.MonitorUnderCursor(out _));
        return Task.CompletedTask;
    }

    void Deliver(BitmapSource image)
    {
        _shot = image;
        string path = Capture.SavePng(image);
        bool copied = TryCopy(() => Clipboard.SetImage(image));
        Notify(CameraGlyph, copied ? L.T("Print copiado e salvo") : L.T("Print salvo (não deu para copiar)"), target: path, copied: copied);
    }

    async Task ReadText()
    {
        var shot = Capture.MonitorUnderCursor(out var bounds);
        if (await RegionPicker.PickRegionAsync(shot, bounds) is not { } area) return;
        var text = await Capture.RecognizeTextAsync(area);
        if (text == null) { Notify(ErrorGlyph, L.T("O Windows não tem idioma com OCR instalado")); return; }
        if (text.Length == 0) { Notify(TextGlyph, L.T("Nenhum texto encontrado nessa área")); return; }
        bool copied = TryCopy(() => Clipboard.SetText(text));
        Notify(TextGlyph, copied ? L.F("Texto copiado: {0}", OneLine(text)) : L.F("Texto: {0}", OneLine(text)), copied: copied);
    }

    async Task ReadQr()
    {
        var shot = Capture.MonitorUnderCursor(out var bounds);
        if (await RegionPicker.PickRegionAsync(shot, bounds) is not { } area) return;
        var text = Capture.DecodeQr(area);
        if (text == null) { Notify(QrGlyph, L.T("Nenhum QR nessa área: pegue o código inteiro")); return; }
        bool copied = TryCopy(() => Clipboard.SetText(text));
        Notify(QrGlyph, copied ? L.F("QR copiado: {0}", OneLine(text)) : "QR: " + OneLine(text), target: WebLink(text), copied: copied);
    }

    async Task PickColor()
    {
        var shot = Capture.MonitorUnderCursor(out var bounds);
        if (await RegionPicker.PickColorAsync(shot, bounds) is not { } color) return;
        string hex = RegionPicker.Hex(color);
        bool copied = TryCopy(() => Clipboard.SetText(hex));
        Notify(null, copied ? L.F("{0} copiado", hex) : hex, color: color, copied: copied);
    }

    static string OneLine(string text)
    {
        var line = string.Join(" ", text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries));
        return line.Length > 80 ? line[..80] + "…" : line;
    }

    // Outro programa pode estar com a área de transferência aberta (CLIPBRD_E_CANT_OPEN).
    static bool TryCopy(Action copy)
    {
        try { copy(); return true; }
        catch (ExternalException) { return false; }
    }

    // Fronteira de confiança: o texto de um QR qualquer só vira link clicável se for http(s), e o que abre é o endereço
    // já interpretado (AbsoluteUri escapa espaços e aspas, que iriam crus para a linha de comando do navegador).
    static string? WebLink(string text) =>
        Uri.TryCreate(text.Trim(), UriKind.Absolute, out var uri) && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps) ? uri.AbsoluteUri : null;

    void Notify(string? glyph, string text, string? target = null, Color? color = null, bool copied = false)
    {
        foreach (var (g, dot, label) in new[] { (_compactGlyph, _compactDot, _compactText), (_lastGlyph, _lastDot, _lastText) })
        {
            g.Text = glyph ?? "";
            g.Visibility = glyph == null ? Visibility.Collapsed : Visibility.Visible;
            dot.Fill = color is { } c ? new SolidColorBrush(c) : null;
            dot.Visibility = color == null ? Visibility.Collapsed : Visibility.Visible;
            label.Text = text;
        }
        // Copiado: na compacta, um visto que se desenha no lugar do ícone.
        _copiedCheck.Visibility = copied ? Visibility.Visible : Visibility.Collapsed;
        if (copied) { _compactGlyph.Visibility = Visibility.Collapsed; _copiedCheck.Play(); }
        _target = target;
        _open.Visibility = target == null ? Visibility.Collapsed : Visibility.Visible;
        // Editar só para o print que acabou de sair (o alvo é o arquivo dele).
        _edit.Visibility = _shot != null && target != null && target.EndsWith(".png", StringComparison.OrdinalIgnoreCase) ? Visibility.Visible : Visibility.Collapsed;
        ((FrameworkElement)_lastText.Parent).Visibility = Visibility.Visible;
        _notice.Stop();
        _notice.Start();
        Changed?.Invoke();
    }

    void Open()
    {
        if (_target == null) return;
        // Só o arquivo que a própria ilha salvou, ou um link http(s) já conferido.
        if (!File.Exists(_target) && WebLink(_target) == null) { Notify(ErrorGlyph, L.T("O arquivo não existe mais")); return; }
        if (!Ui.Open(_target)) Notify(ErrorGlyph, L.T("Nenhum programa abre isso no Windows"));
    }
}
