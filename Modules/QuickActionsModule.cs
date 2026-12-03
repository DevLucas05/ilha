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
    const string CameraGlyph = "\uE722", TextGlyph = "\uE8C8", QrGlyph = "\uED14", ColorGlyph = "\uE790", ErrorGlyph = "\uE783";

    readonly DispatcherTimer _notice = new() { Interval = TimeSpan.FromSeconds(4) };
    readonly TextBlock _compactGlyph = Glyph(), _compactText = Ui.Label(12, Ui.Text);
    readonly TextBlock _lastGlyph = Glyph(), _lastText = Ui.Label(12, Ui.Dim);
    readonly Ellipse _compactDot = Dot(), _lastDot = Dot();
    readonly Button _open;
    string? _target;   // o que o "Abrir" abre: o arquivo do print ou o link do QR
    bool _busy;

    public FrameworkElement CompactView { get; }
    public FrameworkElement ExpandedView { get; }
    public int Priority => _notice.IsEnabled ? 80 : 0;
    public string Page => "Ferramentas";
    public string PageGlyph => "\uE90F";   // a mesma da aba Ferramentas (ClipboardModule)
    public event Action? Changed;

    static QuickActionsModule()
    {
        Debug.Assert(IsWebLink("https://exemplo.com/a?b=1") && !IsWebLink("file:///C:/Windows/system32/cmd.exe") && !IsWebLink("javascript:alert(1)"));
    }

    public QuickActionsModule()
    {
        _notice.Tick += (_, _) => { _notice.Stop(); Changed?.Invoke(); };
        _compactText.Margin = _lastText.Margin = new Thickness(7, 0, 0, 0);
        _compactText.MaxWidth = 260;
        CompactView = new StackPanel
        {
            Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center,
            Children = { _compactGlyph, _compactDot, _compactText },
        };

        var title = Ui.Label(12, Ui.Dim);
        title.Text = "Ações rápidas";
        var actions = new WrapPanel { Margin = new Thickness(0, 4, 0, 6) };
        foreach (var (label, run) in new (string, Func<Task>)[]
                 { ("Recorte", RegionShot), ("Tela inteira", FullShot), ("Texto", ReadText), ("QR", ReadQr), ("Cor", PickColor) })
        {
            var b = Ui.Button(label, 12, () => Run(run), text: true);
            b.Margin = new Thickness(0, 0, 6, 4);
            actions.Children.Add(b);
        }
        _open = Ui.Button("Abrir", 11, Open, text: true);
        _open.Margin = new Thickness(8, 0, 0, 0);
        _lastText.MaxWidth = 280;
        var last = new StackPanel { Orientation = Orientation.Horizontal, Children = { _lastGlyph, _lastDot, _lastText, _open }, Visibility = Visibility.Collapsed };
        ExpandedView = new StackPanel { Margin = new Thickness(0, 0, 0, 10), Children = { title, actions, last } };
    }

    static TextBlock Glyph() => new() { FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = 13, Foreground = Ui.Text, VerticalAlignment = VerticalAlignment.Center };

    static Ellipse Dot() => new() { Width = 10, Height = 10, Margin = new Thickness(4, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, Visibility = Visibility.Collapsed };

    async void Run(Func<Task> action)
    {
        if (_busy) return;   // um recorte de cada vez
        _busy = true;
        try { await action(); }
        // Disco cheio, pasta sem permissão, área de transferência presa por outro programa: avisa, não derruba a ilha.
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ExternalException)
        {
            Notify(ErrorGlyph, "Não deu: " + ex.Message);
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
        string path = Capture.SavePng(image);
        bool copied = TryCopy(() => Clipboard.SetImage(image));
        Notify(CameraGlyph, copied ? "Print copiado e salvo" : "Print salvo (não deu para copiar)", target: path);
    }

    async Task ReadText()
    {
        var shot = Capture.MonitorUnderCursor(out var bounds);
        if (await RegionPicker.PickRegionAsync(shot, bounds) is not { } area) return;
        var text = await Capture.RecognizeTextAsync(area);
        if (text == null) { Notify(ErrorGlyph, "O Windows não tem idioma com OCR instalado"); return; }
        if (text.Length == 0) { Notify(TextGlyph, "Nenhum texto encontrado nessa área"); return; }
        Notify(TextGlyph, (TryCopy(() => Clipboard.SetText(text)) ? "Texto copiado: " : "Texto: ") + OneLine(text));
    }

    async Task ReadQr()
    {
        var shot = Capture.MonitorUnderCursor(out var bounds);
        if (await RegionPicker.PickRegionAsync(shot, bounds) is not { } area) return;
        var text = Capture.DecodeQr(area);
        if (text == null) { Notify(QrGlyph, "Nenhum QR nessa área: pegue o código inteiro"); return; }
        Notify(QrGlyph, (TryCopy(() => Clipboard.SetText(text)) ? "QR copiado: " : "QR: ") + OneLine(text), target: IsWebLink(text) ? text : null);
    }

    async Task PickColor()
    {
        var shot = Capture.MonitorUnderCursor(out var bounds);
        if (await RegionPicker.PickColorAsync(shot, bounds) is not { } color) return;
        string hex = RegionPicker.Hex(color);
        Notify(null, TryCopy(() => Clipboard.SetText(hex)) ? $"{hex} copiado" : hex, color: color);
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

    // Fronteira de confiança: o texto de um QR qualquer só vira link clicável se for http(s).
    static bool IsWebLink(string text) =>
        Uri.TryCreate(text.Trim(), UriKind.Absolute, out var uri) && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps);

    void Notify(string? glyph, string text, string? target = null, Color? color = null)
    {
        foreach (var (g, dot, label) in new[] { (_compactGlyph, _compactDot, _compactText), (_lastGlyph, _lastDot, _lastText) })
        {
            g.Text = glyph ?? "";
            g.Visibility = glyph == null ? Visibility.Collapsed : Visibility.Visible;
            dot.Fill = color is { } c ? new SolidColorBrush(c) : null;
            dot.Visibility = color == null ? Visibility.Collapsed : Visibility.Visible;
            label.Text = text;
        }
        _target = target;
        _open.Visibility = target == null ? Visibility.Collapsed : Visibility.Visible;
        ((FrameworkElement)_lastText.Parent).Visibility = Visibility.Visible;
        _notice.Stop();
        _notice.Start();
        Changed?.Invoke();
    }

    void Open()
    {
        if (_target == null) return;
        // Só o arquivo que a própria ilha salvou, ou um link http(s) já conferido.
        if (!File.Exists(_target) && !IsWebLink(_target)) return;
        try { Process.Start(new ProcessStartInfo(_target) { UseShellExecute = true }); }
        catch (System.ComponentModel.Win32Exception) { Notify(ErrorGlyph, "Nenhum programa abre isso no Windows"); }
    }
}
