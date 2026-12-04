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

    readonly Dispatcher _ui = Dispatcher.CurrentDispatcher;
    readonly List<Request> _queue = [];
    readonly TextBlock _compactText = Ui.Label(12, Ui.Text), _title = Ui.Label(13, Ui.Text, FontWeights.SemiBold),
        _detail = Ui.Label(12, Ui.Dim), _more = Ui.Label(11, Ui.Dim);
    readonly StackPanel _view;

    sealed record Request(string Project, string Tool, string Detail, TaskCompletionSource<string> Answer);

    public FrameworkElement CompactView { get; }
    public FrameworkElement ExpandedView => _view;
    public int Priority => _queue.Count > 0 ? 90 : 0;
    public event Action? Changed;

    static ClaudePermissionModule()
    {
        using var input = JsonDocument.Parse("""{"command":"npm test","description":"Rodar os testes"}""");
        Debug.Assert(Detail("Bash", input.RootElement) == "npm test");
    }

    public ClaudePermissionModule()
    {
        _compactText.Margin = new Thickness(7, 0, 0, 0);
        CompactView = new StackPanel
        {
            Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center,
            Children = { new Ellipse { Width = 7, Height = 7, Fill = Waiting, VerticalAlignment = VerticalAlignment.Center }, _compactText },
        };
        _detail.FontFamily = new FontFamily("Cascadia Mono, Consolas");
        _detail.TextWrapping = TextWrapping.Wrap;
        _detail.TextTrimming = TextTrimming.CharacterEllipsis;
        _detail.MaxHeight = 48;
        _detail.Margin = new Thickness(0, 4, 0, 8);
        var allow = Ui.Button(L.T("Permitir"), 12, () => Answer("allow"), text: true);
        allow.Background = Ui.Accent;
        allow.Foreground = Brushes.Black;
        var deny = Ui.Button(L.T("Negar"), 12, () => Answer("deny"), text: true);
        var terminal = Ui.Button(L.T("No terminal"), 12, () => Answer("ask"), text: true);
        deny.Margin = terminal.Margin = new Thickness(6, 0, 0, 0);
        _more.Margin = new Thickness(10, 0, 0, 0);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Children = { allow, deny, terminal, _more } };
        _view = new StackPanel { Visibility = Visibility.Collapsed, Children = { _title, _detail, buttons } };
        _ = Task.Run(ServeAsync);
    }

    static T Freeze<T>(T f) where T : Freezable { f.Freeze(); return f; }

    // O que mostrar do pedido: o comando, o arquivo, o endereço ou a busca; senão um pedaço do JSON.
    static string Detail(string tool, JsonElement input)
    {
        foreach (var field in new[] { "command", "file_path", "notebook_path", "url", "query", "pattern" })
            if (input.ValueKind == JsonValueKind.Object && input.TryGetProperty(field, out var v) && v.ValueKind == JsonValueKind.String)
                return v.GetString()!;
        var raw = input.ValueKind == JsonValueKind.Undefined ? "" : input.GetRawText();
        return raw.Length > 200 ? raw[..200] + "…" : raw;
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
            var writer = new StreamWriter(pipe, new UTF8Encoding(false)) { AutoFlush = true };
            var reader = new StreamReader(pipe, Encoding.UTF8);
            string cwd = request.TryGetProperty("cwd", out var c) && c.ValueKind == JsonValueKind.String ? c.GetString()! : "";
            string tool = request.TryGetProperty("tool_name", out var t) && t.ValueKind == JsonValueKind.String ? t.GetString()! : "?";
            var input = request.TryGetProperty("tool_input", out var i) ? i : default;
            writer.WriteLine(JsonSerializer.Serialize(new
            {
                project = System.IO.Path.GetFileName(cwd.TrimEnd('\\', '/')),
                tool,
                detail = Detail(tool, input),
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
            var server = new NamedPipeServerStream(PipeName, PipeDirection.InOut, NamedPipeServerStream.MaxAllowedServerInstances,
                PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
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
                var answer = await await _ui.InvokeAsync(() => Enqueue(Get("project"), Get("tool"), Get("detail")));
                await writer.WriteLineAsync(answer);
            }
            catch (Exception ex) when (ex is IOException or JsonException or ObjectDisposedException) { /* o Claude Code desistiu */ }
        }
    }

    Task<string> Enqueue(string project, string tool, string detail)
    {
        // Ilha escondida (tela cheia, "Esconder a ilha", virou alça): ninguém veria o pedido; o terminal pergunta na hora.
        if (!Application.Current.Windows.OfType<IslandWindow>().Any(w => w.IsVisible && !w.Tucked)) return Task.FromResult("ask");
        var request = new Request(project, tool, detail, new TaskCompletionSource<string>());
        _queue.Add(request);
        Show();
        _ = Task.Delay(IslandWait).ContinueWith(_ => _ui.InvokeAsync(() => Resolve(request, "ask")));
        return request.Answer.Task;
    }

    void Answer(string decision)
    {
        if (_queue.Count > 0) Resolve(_queue[0], decision);
    }

    void Resolve(Request request, string decision)
    {
        if (!_queue.Remove(request)) return;   // já respondido
        request.Answer.TrySetResult(decision);
        Show();
    }

    void Show()
    {
        if (_queue.Count > 0)
        {
            var r = _queue[0];
            _compactText.Text = L.F("Claude quer usar {0}", r.Tool);
            _title.Text = L.F("Claude · {0} quer usar {1}", r.Project.Length > 0 ? r.Project : L.T("sessão"), r.Tool);
            _detail.Text = r.Detail;
            _more.Text = _queue.Count > 1 ? L.F("+{0} na fila", _queue.Count - 1) : "";
        }
        _view.Visibility = _queue.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        Changed?.Invoke();
    }
}
