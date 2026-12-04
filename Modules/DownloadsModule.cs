using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace Ilha;

/// <summary>
/// Downloads do navegador em andamento, como no Atoll: arquivos parciais na pasta Downloads (.crdownload do
/// Chrome/Edge, .part do Firefox, .download). Na compacta, nome e velocidade; ao terminar, "Concluído" por 5 s.
/// </summary>
sealed class DownloadsModule : IIslandModule
{
    static readonly string[] Partial = [".crdownload", ".part", ".download"];

    readonly string? _folder = Native.DownloadsFolder();
    readonly DispatcherTimer _poll = new() { Interval = TimeSpan.FromSeconds(1) };
    readonly DispatcherTimer _doneHighlight = new() { Interval = TimeSpan.FromSeconds(5) };
    readonly Dictionary<string, (long Size, double Speed)> _active = [];
    readonly TextBlock _compactText = Ui.Label(12, Ui.Text), _rows = Ui.Label(12, Ui.Dim);
    string? _justDone;
    readonly DownloadIcon _icon = new(18, Ui.Text);

    public FrameworkElement CompactView { get; }
    public FrameworkElement ExpandedView => _rows;
    public int Priority => _justDone != null ? 55 : _active.Count > 0 ? 40 : 0;
    public event Action? Changed;

    static DownloadsModule()
    {
        Debug.Assert(FinalName("relatorio.pdf.crdownload") == "relatorio.pdf");
        Debug.Assert(Speed(2_400_000).Replace(',', '.') == "2.3 MB/s");   // vírgula ou ponto: depende do idioma
    }

    public DownloadsModule()
    {
        _compactText.Margin = new Thickness(6, 0, 0, 0);
        _compactText.MaxWidth = 150;
        CompactView = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Children = { _icon, _compactText } };
        _rows.TextWrapping = TextWrapping.Wrap;
        _rows.TextTrimming = TextTrimming.None;
        _rows.Visibility = Visibility.Collapsed;
        _doneHighlight.Tick += (_, _) => { _doneHighlight.Stop(); _justDone = null; Show(); };
        if (_folder == null) return;
        _poll.Tick += (_, _) => Scan();
        // A pasta só é lida enquanto há download: o Windows avisa quando aparece um parcial (criado ou renomeado,
        // como o "Unconfirmed 123.crdownload" do Chrome). Varrer os ~400 arquivos a cada segundo pesava à toa.
        var ui = _poll.Dispatcher;
        void Wake() => ui.InvokeAsync(() => { if (!_poll.IsEnabled) { _poll.Start(); Scan(); } });
        _watcher = new FileSystemWatcher(_folder) { NotifyFilter = NotifyFilters.FileName };
        _watcher.Created += (_, e) => { if (IsPartial(e.Name)) Wake(); };
        _watcher.Renamed += (_, e) => { if (IsPartial(e.Name)) Wake(); };
        _watcher.Error += (_, _) => Wake();   // fila do aviso estourou: confere pela varredura
        _watcher.EnableRaisingEvents = true;
        _poll.Start();   // download que já estava em andamento ao abrir a ilha
    }

    readonly FileSystemWatcher? _watcher;

    static bool IsPartial(string? name) => Partial.Contains(Path.GetExtension(name), StringComparer.OrdinalIgnoreCase);

    static string FinalName(string partial) => Path.GetFileNameWithoutExtension(partial);

    static string Speed(double bytesPerSecond) => bytesPerSecond >= 1_000_000
        ? (bytesPerSecond / 1_048_576).ToString("0.0", L.Culture) + " MB/s"
        : (bytesPerSecond / 1024).ToString("0", L.Culture) + " KB/s";

    void Scan()
    {
        var now = new Dictionary<string, long>();
        try
        {
            foreach (var file in Directory.EnumerateFiles(_folder!))
                if (IsPartial(file))
                    now[file] = new FileInfo(file).Length;
        }
        catch (IOException) { return; }
        catch (UnauthorizedAccessException) { return; }

        bool changed = false;
        // Sumiu o parcial e apareceu o arquivo final: terminou.
        foreach (var gone in _active.Keys.Except(now.Keys).ToList())
        {
            _active.Remove(gone);
            changed = true;
            var final = Path.Combine(_folder!, FinalName(gone));
            if (File.Exists(final)) { _justDone = Path.GetFileName(final); _doneHighlight.Stop(); _doneHighlight.Start(); }
        }
        foreach (var (file, size) in now)
        {
            double speed = _active.TryGetValue(file, out var before) ? 0.6 * before.Speed + 0.4 * Math.Max(0, size - before.Size) : 0;
            if (!_active.ContainsKey(file)) changed = true;
            _active[file] = (size, speed);
        }
        if (changed || _active.Count > 0) Show();
        if (_active.Count == 0) _poll.Stop();   // nada baixando: volta a esperar o aviso da pasta
    }

    void Show()
    {
        _icon.Done = _justDone != null && _active.Count == 0;   // a seta desce e vira um visto
        if (_justDone != null && _active.Count == 0) _compactText.Text = L.F("Concluído: {0}", _justDone);
        else if (_active.Count > 0)
        {
            var (file, (_, speed)) = _active.First();
            _compactText.Text = $"{FinalName(Path.GetFileName(file))} · {Speed(speed)}";
        }
        _rows.Text = string.Join("\n", _active.Select(a => L.F("Baixando {0} · {1} MB · {2}",
            FinalName(Path.GetFileName(a.Key)), (a.Value.Size / 1_048_576.0).ToString("0.0", L.Culture), Speed(a.Value.Speed))));
        _rows.Visibility = _active.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        Changed?.Invoke();
    }
}
