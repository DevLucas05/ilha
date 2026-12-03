using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace Ilha;

/// <summary>
/// Downloads do navegador em andamento, como no Atoll: arquivos parciais na pasta Downloads (.crdownload do
/// Chrome/Edge, .part do Firefox, .download). Na compacta, nome e velocidade; ao terminar, "Concluído" por 5 s.
/// </summary>
sealed class DownloadsModule : IIslandModule
{
    static readonly string[] Partial = [".crdownload", ".part", ".download"];
    static readonly CultureInfo PtBr = CultureInfo.GetCultureInfo("pt-BR");

    readonly string? _folder = DownloadsFolder();
    readonly DispatcherTimer _poll = new() { Interval = TimeSpan.FromSeconds(1) };
    readonly DispatcherTimer _doneHighlight = new() { Interval = TimeSpan.FromSeconds(5) };
    readonly Dictionary<string, (long Size, double Speed)> _active = [];
    readonly TextBlock _compactText = Ui.Label(12, Ui.Text), _rows = Ui.Label(12, Ui.Dim);
    string? _justDone;

    public FrameworkElement CompactView { get; }
    public FrameworkElement ExpandedView => _rows;
    public int Priority => _justDone != null ? 55 : _active.Count > 0 ? 40 : 0;
    public event Action? Changed;

    static DownloadsModule()
    {
        Debug.Assert(FinalName("relatorio.pdf.crdownload") == "relatorio.pdf");
        Debug.Assert(Speed(2_400_000) == "2,3 MB/s");
    }

    public DownloadsModule()
    {
        var glyph = new TextBlock { FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = 12, Text = "", Foreground = Ui.Text, VerticalAlignment = VerticalAlignment.Center };
        _compactText.Margin = new Thickness(6, 0, 0, 0);
        _compactText.MaxWidth = 150;
        CompactView = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Children = { glyph, _compactText } };
        _rows.TextWrapping = TextWrapping.Wrap;
        _rows.TextTrimming = TextTrimming.None;
        _rows.Visibility = Visibility.Collapsed;
        _doneHighlight.Tick += (_, _) => { _doneHighlight.Stop(); _justDone = null; Show(); };
        if (_folder == null) return;
        _poll.Tick += (_, _) => Scan();
        _poll.Start();
    }

    static string FinalName(string partial) => Path.GetFileNameWithoutExtension(partial);

    static string Speed(double bytesPerSecond) => bytesPerSecond >= 1_000_000
        ? (bytesPerSecond / 1_048_576).ToString("0.0", PtBr) + " MB/s"
        : (bytesPerSecond / 1024).ToString("0", PtBr) + " KB/s";

    void Scan()
    {
        var now = new Dictionary<string, long>();
        try
        {
            foreach (var file in Directory.EnumerateFiles(_folder!))
                if (Partial.Contains(Path.GetExtension(file), StringComparer.OrdinalIgnoreCase))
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
    }

    void Show()
    {
        var before = _rows.Visibility;
        if (_justDone != null && _active.Count == 0) _compactText.Text = "Concluído: " + _justDone;
        else if (_active.Count > 0)
        {
            var (file, (_, speed)) = _active.First();
            _compactText.Text = $"{FinalName(Path.GetFileName(file))} · {Speed(speed)}";
        }
        _rows.Text = string.Join("\n", _active.Select(a => $"Baixando {FinalName(Path.GetFileName(a.Key))} · {a.Value.Size / 1_048_576.0:0.0} MB · {Speed(a.Value.Speed)}"));
        _rows.Visibility = _active.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        Changed?.Invoke();
    }

    static string? DownloadsFolder()
    {
        var id = new Guid("374DE290-123F-4565-9164-39C4925E467B");   // FOLDERID_Downloads
        if (SHGetKnownFolderPath(ref id, 0, IntPtr.Zero, out var path) != 0) return null;
        try { return Marshal.PtrToStringUni(path); }
        finally { Marshal.FreeCoTaskMem(path); }
    }

    [DllImport("shell32.dll")] static extern int SHGetKnownFolderPath(ref Guid id, uint flags, IntPtr token, out IntPtr path);
}
