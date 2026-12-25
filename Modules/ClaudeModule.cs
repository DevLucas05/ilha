using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace Ilha;

/// <summary>
/// Status das sessões do Claude Code, alimentado pelos hooks dele: o próprio exe roda como hook
/// (<c>Ilha.exe --claude-hook</c>, assíncrono) e grava o estado de cada sessão em um arquivo; o módulo lê a pasta.
/// </summary>
sealed class ClaudeModule : IIslandModule
{
    static readonly string Dir = System.IO.Path.Combine(App.DataFolder, "claude");
    static readonly TimeSpan DoneHighlight = TimeSpan.FromSeconds(30), Stale = TimeSpan.FromHours(12), CodexStale = TimeSpan.FromMinutes(10);
    static readonly Brush Waiting = Ui.Orange, Working = Ui.Blue, Done = Ui.Green;

    // O aviso da pasta traz cada mudança na hora; o timer só cobre o "terminou" que sai da compacta depois de 30 s
    // e a limpeza de sessões velhas.
    readonly DispatcherTimer _poll = new() { Interval = TimeSpan.FromSeconds(5) };
    readonly FileSystemWatcher _watcher;
    readonly Ellipse _compactDot = Dot();
    readonly SolidColorBrush _statusBrush = new(Colors.White);
    readonly SpinnerCheckIcon _compactStatus;
    readonly TextBlock _compactText = Ui.Label(12, Ui.Text);
    readonly StackPanel _rows = new();
    string _last = "";

    public FrameworkElement CompactView { get; }
    public FrameworkElement ExpandedView => _rows;
    public int Priority { get; private set; }
    public event Action? Changed;

    static ClaudeModule()
    {
        Debug.Assert(Next("Stop", null, "working") == "done");
        Debug.Assert(Next("PostToolUse", null, "done") == null);   // hook atrasado não desfaz o "terminou"
    }

    public ClaudeModule()
    {
        _compactText.Margin = new Thickness(7, 0, 0, 0);
        _compactStatus = new SpinnerCheckIcon(13, _statusBrush) { Visibility = Visibility.Collapsed };
        CompactView = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Children = { _compactDot, _compactStatus, _compactText } };
        _rows.Visibility = Visibility.Collapsed;
        _poll.Tick += (_, _) => Update();
        _poll.Start();
        Directory.CreateDirectory(Dir);
        var ui = _poll.Dispatcher;
        _watcher = new FileSystemWatcher(Dir, "*.txt") { NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite };
        FileSystemEventHandler changed = (_, _) => ui.InvokeAsync(Update);
        _watcher.Created += changed;
        _watcher.Changed += changed;
        _watcher.Deleted += changed;
        _watcher.Renamed += (_, _) => ui.InvokeAsync(Update);
        _watcher.EnableRaisingEvents = true;
        Update();
    }

    // ---- lado do hook (processo curto, sem janela)

    /// <summary>
    /// Novo estado da sessão para um evento: null = não muda, "" = apagar. PostToolUse só tira o
    /// "precisa de você" depois que a permissão é respondida; como os hooks são assíncronos, um
    /// PostToolUse que chega atrasado não pode sobrescrever o "terminou" do Stop.
    /// </summary>
    static string? Next(string hookEvent, string? notificationType, string? current) => hookEvent switch
    {
        "UserPromptSubmit" => "working",
        "PermissionRequest" => "waiting",
        "Notification" when notificationType is "permission_prompt" or "elicitation_dialog" => "waiting",
        "PostToolUse" when current == "waiting" => "working",
        "Stop" => "done",
        "SessionEnd" => "",
        _ => null,
    };

    /// <summary>
    /// <c>Ilha.exe --claude-hook</c>: lê o JSON do evento no stdin e grava o estado da sessão. Só no PermissionRequest
    /// (hook síncrono) escreve no stdout: a decisão de Permitir/Negar dada na ilha, se houver.
    /// </summary>
    public static void HandleHook(TextReader stdin, TextWriter stdout)
    {
        try
        {
            using var json = JsonDocument.Parse(stdin.ReadToEnd());
            var root = json.RootElement;
            string id = Str(root, "session_id");
            // Fronteira de confiança: o id vira nome de arquivo, então só UUID.
            if (!Guid.TryParse(id, out _)) return;
            string file = System.IO.Path.Combine(Dir, id + ".txt");
            string? current = File.Exists(file) ? File.ReadAllLines(file).FirstOrDefault() : null;
            string hookEvent = Str(root, "hook_event_name");
            var next = Next(hookEvent, Str(root, "notification_type"), current);
            if (next == "") { File.Delete(file); return; }
            if (next != null)
            {
                Directory.CreateDirectory(Dir);
                File.WriteAllText(file, next + "\n" + Str(root, "cwd"));
            }
            if (hookEvent == "PermissionRequest") ClaudePermissionModule.AnswerFromIsland(root, stdout);
        }
        catch (Exception) { /* hook: nunca atrapalha o Claude Code; sem decisão, ele pergunta no terminal */ }
    }

    /// <summary>
    /// <c>Ilha.exe --codex-notify &lt;json&gt;</c>: o "notify" do Codex CLI chama com o JSON como último argumento ao fim de
    /// cada resposta (type "agent-turn-complete"). Vira um "terminou" igual ao do Claude, com o projeto da pasta.
    /// </summary>
    public static void HandleCodexNotify(string payload)
    {
        try
        {
            using var json = JsonDocument.Parse(payload);
            var root = json.RootElement;
            if (Str(root, "type") != "agent-turn-complete") return;
            // Fronteira de confiança: o id vira nome de arquivo, então só UUID; sem id, uma "última" por máquina.
            string thread = Guid.TryParse(Str(root, "thread-id"), out var g) ? g.ToString() : "ultima";
            string cwd = Str(root, "cwd") is { Length: > 0 } c ? c : Environment.CurrentDirectory;
            Directory.CreateDirectory(Dir);
            File.WriteAllText(System.IO.Path.Combine(Dir, $"codex-{thread}.txt"), "done\n" + cwd);
        }
        catch (Exception) { /* notify: nunca atrapalha o Codex */ }
    }

    static string Str(JsonElement root, string name) =>
        root.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()! : "";

    // ---- lado da ilha

    record Session(string State, string Project, DateTime At, string Agent);

    void Update()
    {
        var sessions = Read();
        _key.Clear();
        foreach (var s in sessions) _key.Append(s.Agent).Append(':').Append(s.Project).Append(':').Append(s.State).Append(':').Append(IsRecent(s)).Append(';');
        if (_key.Length == _last.Length && _key.Equals(_last.AsSpan())) return;
        _last = _key.ToString();

        _rows.Children.Clear();
        foreach (var s in sessions)
        {
            var text = Ui.Label(12, Ui.Dim);
            text.Margin = new Thickness(8, 0, 0, 0);
            text.Text = $"{s.Agent} · {s.Project}: {Describe(s.State)}";
            _rows.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 2, 0, 2), Children = { Dot(ColorOf(s.State)), text } });
        }
        _rows.Visibility = sessions.Count > 0 ? Visibility.Visible : Visibility.Collapsed;

        // A mais urgente vai para a ilha compacta.
        var top = sessions.MaxBy(PriorityOf);
        Priority = top == null ? 0 : PriorityOf(top);
        if (top != null)
        {
            // Precisa de você: ponto laranja. Trabalhando: arco girando; terminou: o arco fecha num visto.
            _compactDot.Fill = ColorOf(top.State);
            _compactDot.Visibility = top.State == "waiting" ? Visibility.Visible : Visibility.Collapsed;
            _compactStatus.Visibility = top.State == "waiting" ? Visibility.Collapsed : Visibility.Visible;
            _statusBrush.Color = ((SolidColorBrush)ColorOf(top.State)).Color;
            _compactStatus.Done = top.State == "done";
            _compactText.Text = (top.Agent == "Claude" ? "" : top.Agent + " · ") + $"{top.Project}: {Describe(top.State)}";
        }
        Changed?.Invoke();
    }

    static bool IsRecent(Session s) => DateTime.Now - s.At < DoneHighlight;

    // Precisa de você passa por cima de tudo; "terminou" aparece por 30 s, por cima da música (50);
    // trabalhando fica abaixo da música.
    static int PriorityOf(Session s) => s.State switch
    {
        "waiting" => 85,
        "done" when IsRecent(s) => 55,
        "working" => 30,
        _ => 0,
    };

    static string Describe(string state) => state switch
    {
        "waiting" => L.T("precisa de você"),
        "working" => L.T("trabalhando"),
        _ => L.T("terminou"),
    };

    static Brush ColorOf(string state) => state switch { "waiting" => Waiting, "working" => Working, _ => Done };

    // Arquivo que não mudou desde a última leitura (mesma hora de gravação) não é relido nem realocado.
    readonly Dictionary<string, (DateTime At, Session? S)> _cache = [];
    readonly HashSet<string> _present = [];
    readonly System.Text.StringBuilder _key = new();

    List<Session> Read()
    {
        var list = new List<Session>();
        if (!Directory.Exists(Dir)) { _cache.Clear(); return list; }
        _present.Clear();
        foreach (var file in Directory.EnumerateFiles(Dir, "*.txt"))
        {
            try
            {
                var at = File.GetLastWriteTime(file);
                _present.Add(file);
                if (_cache.TryGetValue(file, out var hit) && hit.At == at && DateTime.Now - at <= (hit.S?.Agent == "Codex" ? CodexStale : Stale))
                {
                    if (hit.S != null) list.Add(hit.S);
                    continue;
                }
                // Sessão que morreu sem SessionEnd (terminal fechado na marra): some depois de 12 h. O Codex não avisa
                // o fim da sessão: o "terminou" dele some em 10 min.
                bool codex = System.IO.Path.GetFileName(file).StartsWith("codex-", StringComparison.Ordinal);
                if (DateTime.Now - at > (codex ? CodexStale : Stale)) { File.Delete(file); _present.Remove(file); continue; }
                var lines = File.ReadAllLines(file);
                if (lines.Length == 0) { _cache[file] = (at, null); continue; }
                string cwd = lines.Length > 1 ? lines[1] : "";
                string project = System.IO.Path.GetFileName(cwd.TrimEnd('\\', '/'));
                var session = new Session(lines[0], project.Length > 0 ? project : L.T("sessão"), at, codex ? "Codex" : "Claude");
                _cache[file] = (at, session);
                list.Add(session);
            }
            catch (IOException) { /* o hook está escrevendo agora: lê no próximo segundo */ }
        }
        if (_cache.Count > _present.Count)
            foreach (var gone in _cache.Keys.Where(k => !_present.Contains(k)).ToList()) _cache.Remove(gone);   // só quando um arquivo some
        return list.Count > 1 ? list.OrderBy(s => s.Project).ToList() : list;
    }

    static Ellipse Dot(Brush? color = null) =>
        new() { Width = 7, Height = 7, Fill = color ?? Working, VerticalAlignment = VerticalAlignment.Center };
}
