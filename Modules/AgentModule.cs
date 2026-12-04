using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows.Documents;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace Ilha;

/// <summary>
/// Agente do Claude Code na aba "Claude": usa o claude.exe instalado e o login da sua conta (sem chave de API).
/// Um processo por conversa, recebendo as mensagens pelo stdin em stream-json; o texto chega aos poucos.
/// Primeira versão só com busca e leitura na web, sem acesso aos seus arquivos: leitura local e web juntas
/// abririam caminho para uma página maliciosa induzir o agente a mandar um arquivo seu para fora.
/// </summary>
sealed class AgentModule : IIslandModule
{
    static readonly string Dir = System.IO.Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Ilha", "agent");

    const string SystemPrompt =
        "Você é o assistente da Ilha, uma ilha no topo da tela do Windows do usuário. Responda em português do Brasil, " +
        "curto e direto: a resposta aparece num espaço pequeno, então evite tabelas e títulos. " +
        "Pesquise na web quando a pergunta depender de informação atual.";

    // Sessão enxuta: sem skills, sem MCPs e sem as configurações do usuário (nem os hooks da própria Ilha);
    // medido: ~5,7 mil tokens de contexto na primeira mensagem, contra ~43 mil na configuração padrão.
    static readonly string[] Args =
    [
        "-p", "--input-format", "stream-json", "--output-format", "stream-json", "--verbose", "--include-partial-messages",
        "--effort", "low", "--tools", "WebSearch,WebFetch", "--allowedTools", "WebSearch,WebFetch",
        "--disable-slash-commands", "--strict-mcp-config", "--setting-sources", "", "--system-prompt", L.T(SystemPrompt),   // em inglês, pede a resposta em inglês
    ];

    static readonly Brush Working = Freeze(new SolidColorBrush(Color.FromRgb(0x0A, 0x84, 0xFF)));
    static readonly Brush Done = Freeze(new SolidColorBrush(Color.FromRgb(0x30, 0xD1, 0x58)));

    readonly Dispatcher _ui = Dispatcher.CurrentDispatcher;
    readonly DispatcherTimer _idle = new() { Interval = TimeSpan.FromMinutes(10) };
    readonly DispatcherTimer _doneHighlight = new() { Interval = TimeSpan.FromSeconds(30) };
    readonly StackPanel _transcript = new();
    readonly ScrollViewer _scroll;
    readonly TextBox _input;
    readonly TextBlock _placeholder = Ui.Label(13, Ui.Dim), _status = Ui.Label(11, Ui.Dim);
    readonly Ellipse _compactDot = new() { Width = 7, Height = 7, VerticalAlignment = VerticalAlignment.Center };
    readonly TextBlock _compactText = Ui.Label(12, Ui.Text);
    Process? _process;
    string? _sessionId;
    volatile string? _lastError;
    TextBlock? _answer;
    string _raw = "";
    bool _busy, _justDone;

    public FrameworkElement CompactView { get; }
    public FrameworkElement ExpandedView { get; }
    public int Priority => _busy ? 30 : _justDone ? 55 : 0;
    public string Page => "Claude";
    public FrameworkElement? PageIcon => ClaudeSpark();
    public event Action? Changed;

    // A "faísca" do Claude desenhada em vetor (aproximação): 12 raios de pontas redondas, na cor do Claude.
    static FrameworkElement ClaudeSpark()
    {
        double[] angles = [0, 28, 62, 90, 118, 152, 180, 208, 242, 270, 298, 332];
        double[] lengths = [6.2, 5.0, 5.6, 6.2, 4.8, 5.6, 6.2, 5.0, 5.6, 6.2, 4.8, 5.6];
        var rays = new StreamGeometry();
        using (var g = rays.Open())
        {
            for (int i = 0; i < angles.Length; i++)
            {
                double a = angles[i] * Math.PI / 180;
                g.BeginFigure(new Point(7, 7), false, false);
                g.LineTo(new Point(7 + lengths[i] * Math.Sin(a), 7 - lengths[i] * Math.Cos(a)), true, false);
            }
        }
        rays.Freeze();
        return new System.Windows.Shapes.Path
        {
            Data = rays, Width = 14, Height = 14, Stroke = ClaudeOrange, StrokeThickness = 1.7,
            StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round,
        };
    }

    static readonly Brush ClaudeOrange = Freeze(new SolidColorBrush(Color.FromRgb(0xD9, 0x77, 0x57)));

    static AgentModule()
    {
        using var ev = JsonDocument.Parse("""{"type":"content_block_delta","delta":{"type":"text_delta","text":"oi"}}""");
        Debug.Assert(TextDelta(ev.RootElement) == "oi");
        Debug.Assert(Segments("a [b](https://x.y) c").SequenceEqual([("a ", (string?)null), ("b", "https://x.y"), (" c", null)]));
    }

    public AgentModule()
    {
        _compactText.Margin = new Thickness(7, 0, 0, 0);
        CompactView = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Children = { _compactDot, _compactText } };

        _scroll = new ScrollViewer { MaxHeight = 220, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, Content = _transcript };
        _status.Margin = new Thickness(2, 0, 0, 6);
        _status.Visibility = Visibility.Collapsed;

        _input = new TextBox
        {
            Background = Brushes.Transparent, Foreground = Ui.Text, CaretBrush = Ui.Text, BorderThickness = new Thickness(0),
            Padding = new Thickness(8, 7, 8, 7), FontSize = 13, FocusVisualStyle = null,
        };
        _placeholder.Text = L.T("Pergunte ao Claude…");
        _placeholder.Margin = new Thickness(11, 0, 0, 0);
        _placeholder.IsHitTestVisible = false;
        _input.TextChanged += (_, _) => _placeholder.Visibility = _input.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        _input.KeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; Send(); } };
        // Clicou no campo: o processo já começa a subir, para a primeira resposta vir mais rápido.
        _input.GotKeyboardFocus += (_, _) => { try { EnsureProcess(); } catch (Exception) { /* o Send mostra o erro */ } };

        var send = Ui.Button("", 14, Send);
        send.ToolTip = L.T("Enviar");
        var reset = Ui.Button("", 14, NewConversation);
        reset.ToolTip = L.T("Nova conversa");
        // Voz: o ditado do próprio Windows (Win+H) escreve no campo; Enter envia como sempre. Nada de serviço novo.
        var voice = Ui.Button("", 14, Dictate);
        voice.ToolTip = L.T("Falar (ditado do Windows, Win+H)");
        System.Windows.Automation.AutomationProperties.SetName(voice, L.T("Falar com o agente"));
        DockPanel.SetDock(reset, Dock.Right);
        DockPanel.SetDock(send, Dock.Right);
        DockPanel.SetDock(voice, Dock.Right);
        var field = new Border { Background = Ui.Track, CornerRadius = new CornerRadius(10), Child = new Grid { Children = { _input, _placeholder } } };
        var row = new DockPanel { Children = { reset, send, voice, field } };
        ExpandedView = new StackPanel { Children = { _scroll, _status, row } };

        _idle.Tick += (_, _) => { _idle.Stop(); Kill(); };   // a conversa continua depois com --resume
        _doneHighlight.Tick += (_, _) => { _doneHighlight.Stop(); _justDone = false; Changed?.Invoke(); };
        Application.Current.Exit += (_, _) => Kill();
    }

    static T Freeze<T>(T f) where T : Freezable { f.Freeze(); return f; }

    // A ilha pega o teclado, o cursor vai para o campo e o Windows abre o ditado ali (o mesmo do Win+H em qualquer app).
    // Peculiaridade: o ditado do Windows 11 depende do "Reconhecimento de fala online"; desligado, ele não abre e não
    // avisa nada, então a ilha diz onde ligar (a configuração é de privacidade do usuário: a ilha não muda).
    void Dictate()
    {
        Application.Current.Windows.OfType<IslandWindow>().FirstOrDefault()?.TakeKeyboard();
        _input.Focus();
        Keyboard.Focus(_input);
        using var speech = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Speech_OneCore\Settings\OnlineSpeechPrivacy");
        SetStatus(speech?.GetValue("HasAccepted") is 1 ? null
            : L.T("Para falar, ligue o ditado do Windows: Configurações › Privacidade e segurança › Fala › Reconhecimento de fala online"));
        _input.Dispatcher.BeginInvoke(() => Native.SendChord(0x5B /* Win */, 0x48 /* H */), System.Windows.Threading.DispatcherPriority.Input);
    }

    static string Str(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()! : "";

    static string? TextDelta(JsonElement ev) =>
        Str(ev, "type") == "content_block_delta" && ev.TryGetProperty("delta", out var d) && Str(d, "type") == "text_delta"
            ? Str(d, "text") : null;

    // Markdown mínimo: links [texto](url) viram links clicáveis; negrito (**) some, porque não renderiza aqui.
    static IEnumerable<(string Text, string? Url)> Segments(string markdown)
    {
        int at = 0;
        foreach (Match m in Link.Matches(markdown))
        {
            if (m.Index > at) yield return (markdown[at..m.Index], null);
            yield return (m.Groups[1].Value, m.Groups[2].Value);
            at = m.Index + m.Length;
        }
        if (at < markdown.Length) yield return (markdown[at..], null);
    }

    // Sem retrocesso (tempo linear): a resposta vem do modelo, que uma página lida pode manipular; "[[[[…" sem "]"
    // fazia a regex comum gastar tempo quadrático a cada pedaço recebido e travava a ilha.
    static readonly Regex Link = new(@"\[([^\]]+)\]\((https?://[^)\s]+)\)", RegexOptions.NonBacktracking);
    static readonly Brush LinkColor = Freeze(new SolidColorBrush(Color.FromRgb(0x8C, 0xC4, 0xFF)));

    static void Render(TextBlock target, string markdown)
    {
        target.Inlines.Clear();
        foreach (var (text, url) in Segments(markdown.Replace("**", "")))
        {
            if (url == null) { target.Inlines.Add(new Run(text)); continue; }
            var link = new Hyperlink(new Run(text)) { Foreground = LinkColor, ToolTip = url };
            // O texto vem do modelo: a regex só aceita http/https, e abre no navegador padrão o endereço já interpretado
            // (AbsoluteUri escapa aspas e espaços, que iriam crus para a linha de comando do navegador).
            link.Click += (_, _) =>
            {
                if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme is not ("https" or "http")) return;
                try { Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true }); }
                catch (Win32Exception) { /* nenhum navegador associado */ }
            };
            target.Inlines.Add(link);
        }
    }

    TextBlock AddLine(string text, Brush color, double size)
    {
        var line = new TextBlock
        {
            Text = text, Foreground = color, FontSize = size,
            TextWrapping = TextWrapping.Wrap, Margin = new Thickness(2, 0, 2, 8),
        };
        _transcript.Children.Add(line);
        return line;
    }

    void Send()
    {
        var text = _input.Text.Trim();
        if (text.Length == 0 || _busy) return;
        _input.Clear();
        AddLine(text, Ui.Dim, 12);
        _answer = AddLine("", Ui.Text, 13);
        _raw = "";
        SetBusy(true, L.T("pensando…"));
        try
        {
            EnsureProcess();
            _process!.StandardInput.WriteLine(JsonSerializer.Serialize(new { type = "user", message = new { role = "user", content = text } }));
            _process.StandardInput.Flush();
        }
        catch (Win32Exception) { Fail(L.T("Não encontrei o Claude Code (claude.exe). Instale e entre na sua conta nele.")); }
        catch (Exception ex) when (ex is IOException or InvalidOperationException) { Fail(L.F("O Claude Code parou: {0}", _lastError ?? ex.Message)); }
    }

    void EnsureProcess()
    {
        if (_process is { HasExited: false }) return;
        Directory.CreateDirectory(Dir);
        var psi = new ProcessStartInfo("claude.exe")
        {
            UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = Dir,
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8, StandardInputEncoding = new UTF8Encoding(false),
        };
        foreach (var a in Args) psi.ArgumentList.Add(a);
        if (_sessionId != null) { psi.ArgumentList.Add("--resume"); psi.ArgumentList.Add(_sessionId); }
        var p = Process.Start(psi)!;
        p.OutputDataReceived += (_, e) => { if (e.Data != null) _ui.BeginInvoke(() => OnLine(p, e.Data)); };
        p.ErrorDataReceived += (_, e) => { if (!string.IsNullOrWhiteSpace(e.Data)) _lastError = e.Data; };
        p.EnableRaisingEvents = true;
        p.Exited += (_, _) => _ui.BeginInvoke(() => { if (_process == p && _busy) Fail(L.F("O Claude Code fechou: {0}", _lastError ?? L.T("sem detalhe"))); });
        p.BeginOutputReadLine();
        p.BeginErrorReadLine();
        _process = p;
    }

    void OnLine(Process p, string line)
    {
        if (p != _process) return;   // linha de uma conversa já encerrada
        JsonElement root;
        try { using var doc = JsonDocument.Parse(line); root = doc.RootElement.Clone(); }
        catch (JsonException) { return; }
        switch (Str(root, "type"))
        {
            case "system" when Str(root, "subtype") == "init":
                _sessionId = Str(root, "session_id");
                break;
            case "stream_event" when root.TryGetProperty("event", out var ev):
                OnStreamEvent(ev);
                break;
            case "result":
                Finish(root);
                break;
        }
    }

    void OnStreamEvent(JsonElement ev)
    {
        if (_answer == null) return;
        if (TextDelta(ev) is { } text)
        {
            _raw += text;
            Render(_answer, _raw);
            SetStatus(null);
            _scroll.ScrollToEnd();
            return;
        }
        if (Str(ev, "type") != "content_block_start" || !ev.TryGetProperty("content_block", out var block)) return;
        if (Str(block, "type") == "tool_use")
            SetStatus(Str(block, "name") == "WebSearch" ? L.T("pesquisando na web…") : L.T("lendo uma página…"));
        else if (Str(block, "type") == "text" && _raw.Length > 0)
            _raw += "\n\n";   // texto depois de usar uma ferramenta
    }

    void Finish(JsonElement result)
    {
        if (_answer == null) return;
        bool error = Str(result, "subtype") != "success" ||
                     (result.TryGetProperty("is_error", out var e) && e.ValueKind == JsonValueKind.True);
        if (error) _raw += (_raw.Length > 0 ? "\n\n" : "") + L.F("Erro: {0}", Str(result, "result") is { Length: > 0 } r ? r : Str(result, "subtype"));
        else if (_raw.Length == 0) _raw = Str(result, "result");
        Render(_answer, _raw);
        _scroll.ScrollToEnd();
        _justDone = true;
        _doneHighlight.Stop();
        _doneHighlight.Start();
        SetBusy(false, null);
        _idle.Stop();
        _idle.Start();
    }

    void Fail(string message)
    {
        if (_answer != null) _answer.Text = message;
        SetBusy(false, null);
    }

    void SetBusy(bool busy, string? status)
    {
        _busy = busy;
        SetStatus(status);
        _compactDot.Fill = busy ? Working : Done;
        _compactText.Text = busy ? L.T("Claude respondendo…") : L.T("Claude respondeu");
        Changed?.Invoke();
    }

    void SetStatus(string? status)
    {
        _status.Text = status ?? "";
        _status.Visibility = status == null ? Visibility.Collapsed : Visibility.Visible;
    }

    void NewConversation()
    {
        Kill();
        _sessionId = null;
        _transcript.Children.Clear();
        _answer = null;
        _justDone = false;
        SetBusy(false, null);
    }

    void Kill()
    {
        try { _process?.Kill(entireProcessTree: true); }
        catch (Exception) { /* já tinha saído */ }
        _process = null;
    }
}
