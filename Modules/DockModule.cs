using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Ilha;

/// <summary>
/// Aba "Apps": dock de apps e pastas, como no Atoll. Começa com o que está fixado na barra de tarefas (sem configurar
/// nada); itens da prateleira entram pelo alfinete de lá (lista em dock.txt). Um clique abre; botão direito tira um
/// item que veio da prateleira (os da barra de tarefas são do Windows).
/// </summary>
sealed class DockModule : IIslandModule
{
    static readonly string Pinned = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        @"Microsoft\Internet Explorer\Quick Launch\User Pinned\TaskBar");
    static readonly string ExtraFile = System.IO.Path.Combine(App.DataFolder, "dock.txt");
    static event Action? ExtrasChanged;
    static event Action<string>? ExtrasFailed;

    readonly WrapPanel _grid = new();
    readonly TextBlock _hint = Ui.Label(11, Ui.Dim);
    static string HintText => L.T("Da barra de tarefas; mais pelo alfinete da Prateleira");

    public FrameworkElement CompactView { get; } = new Grid();
    public FrameworkElement ExpandedView { get; }
    public int Priority => 0;
    public string Page => "Apps";
    public string PageGlyph => "\uE71D";   // grade de apps
    public event Action? Changed;

    static DockModule() => Debug.Assert(Title(@"C:\x\Visual Studio Code.lnk") == "Visual Studio Code" && Title(@"C:\Users\x\Fotos\") == "Fotos");

    public DockModule()
    {
        _hint.Text = HintText;
        _hint.Margin = new Thickness(0, 4, 0, 0);
        ExpandedView = new StackPanel { Children = { _grid, _hint } };
        // A barra de tarefas pode mudar a qualquer hora: lê de novo toda vez que a aba aparece.
        _grid.Loaded += (_, _) => Rebuild();
        ExtrasChanged += Rebuild;
        ExtrasFailed += msg => { _hint.Text = L.F("Não deu para salvar o dock: {0}", msg); _hint.Foreground = Ui.Red; };
    }

    /// <summary>Põe um app, atalho ou pasta no dock (alfinete da prateleira).</summary>
    public static void Pin(string path) =>
        ChangeExtras(e => { if (e.Contains(path, StringComparer.OrdinalIgnoreCase)) return false; e.Add(path); return true; });

    static void Unpin(string path) =>
        ChangeExtras(e => e.RemoveAll(p => string.Equals(p, path, StringComparison.OrdinalIgnoreCase)) > 0);

    // Sem conseguir ler o dock.txt não grava (por cima, apagaria o que está lá); erro de disco não derruba a ilha.
    static void ChangeExtras(Func<List<string>, bool> change)
    {
        if (Extras() is not { } extras || !change(extras)) return;
        try
        {
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(ExtraFile)!);
            File.WriteAllLines(ExtraFile, extras);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            ExtrasFailed?.Invoke(ex.Message);   // sem isto, o alfinete parecia não fazer nada
            return;
        }
        ExtrasChanged?.Invoke();
    }

    // Todas as linhas, mesmo as de um pendrive ou da rede fora agora (só não aparecem); null se não deu para ler.
    static List<string>? Extras()
    {
        try { return File.Exists(ExtraFile) ? File.ReadAllLines(ExtraFile).Where(p => p.Length > 0).ToList() : []; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }

    void Rebuild()
    {
        _grid.Children.Clear();
        _hint.Text = HintText;
        _hint.Foreground = Ui.Dim;
        List<string> pinned;
        try { pinned = Directory.Exists(Pinned) ? Directory.GetFiles(Pinned, "*.lnk").OrderBy(p => p).ToList() : []; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            pinned = [];
            _hint.Text = L.F("Não consegui ler a barra de tarefas: {0}", ex.Message);
            _hint.Foreground = Ui.Red;
        }
        foreach (var path in pinned) _grid.Children.Add(Item(path, removable: false));
        foreach (var path in Extras() ?? [])
            if (File.Exists(path) || Directory.Exists(path)) _grid.Children.Add(Item(path, removable: true));
        Changed?.Invoke();
    }

    static string Title(string path)
    {
        var trimmed = path.TrimEnd('\\', '/');
        return Directory.Exists(trimmed) || path.EndsWith('\\') ? System.IO.Path.GetFileName(trimmed) : System.IO.Path.GetFileNameWithoutExtension(trimmed);
    }

    FrameworkElement Item(string path, bool removable)
    {
        string title = Title(path);
        var name = new TextBlock
        {
            Text = title, FontSize = 10, Foreground = Ui.Dim, TextTrimming = TextTrimming.CharacterEllipsis,
            HorizontalAlignment = HorizontalAlignment.Center, MaxWidth = 64, Margin = new Thickness(0, 4, 0, 0),
        };
        Ui.WithFont(name);
        var button = Ui.Button("", 12, () =>
        {
            if (Ui.Open(path)) return;
            // Atalho quebrado ou app removido: diz o nome em vez de um clique mudo.
            _hint.Text = L.F("Não consegui abrir {0}", title);
            _hint.Foreground = Ui.Red;
        });
        button.Content = new StackPanel { Width = 64, Children = { Ui.FileIcon(path, 30, 26), name } };
        button.Padding = new Thickness(2, 6, 2, 4);
        button.Margin = new Thickness(0, 0, 4, 4);
        button.ToolTip = removable ? path + "\n" + L.T("Botão direito tira do dock") : path;
        System.Windows.Automation.AutomationProperties.SetName(button, title);
        if (removable) button.MouseRightButtonUp += (_, e) => { Unpin(path); e.Handled = true; };
        return button;
    }
}
