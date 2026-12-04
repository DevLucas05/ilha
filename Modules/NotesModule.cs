using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Ilha;

/// <summary>
/// Aba "Notas": notas rápidas, como no Atoll. Enter salva; × apaga; clicar no texto copia.
/// Ficam em %LOCALAPPDATA%\Ilha\notas.txt, uma por linha (quebras de linha da nota viram espaço).
/// </summary>
sealed class NotesModule : IIslandModule
{
    static readonly string File = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Ilha", "notas.txt");

    List<string> _notes = [];
    bool _loaded;   // notas.txt lido; antes disso nada é gravado
    string _problem = "";
    readonly StackPanel _list = new();
    readonly TextBox _input = new();
    readonly TextBlock _placeholder = Ui.Label(13, Ui.Dim);

    public FrameworkElement CompactView { get; } = new Grid();
    public FrameworkElement ExpandedView { get; }
    public int Priority => 0;
    public string Page => "Notas";
    public string PageGlyph => "";
    public event Action? Changed;

    public NotesModule()
    {
        _input.Background = Brushes.Transparent;
        _input.Foreground = Ui.Text;
        _input.CaretBrush = Ui.Text;
        _input.BorderThickness = new Thickness(0);
        _input.Padding = new Thickness(8, 7, 8, 7);
        Ui.WithFont(_input);
        _input.FontSize = 13;
        _input.KeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; Add(); } };
        _placeholder.Text = L.T("Nova nota…");
        _placeholder.Margin = new Thickness(11, 0, 0, 0);
        _placeholder.IsHitTestVisible = false;
        _input.TextChanged += (_, _) => _placeholder.Visibility = _input.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        var field = new Border { Background = Ui.Track, CornerRadius = new CornerRadius(10), Child = new Grid { Children = { _input, _placeholder } } };
        var scroll = new ScrollViewer { MaxHeight = 220, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, Content = _list, Margin = new Thickness(0, 0, 0, 8) };
        ExpandedView = new StackPanel { Children = { scroll, field } };
        ExpandedView.IsVisibleChanged += (_, _) => { if (!_loaded && ExpandedView.IsVisible && TryLoad()) Rebuild(); };
        TryLoad();
        Rebuild();
    }

    // Sem conseguir ler notas.txt (antivírus ou backup com o arquivo aberto) nada é gravado: gravar a lista vazia por
    // cima apagaria as notas que estão lá. Tenta de novo ao abrir a aba e ao adicionar.
    bool TryLoad()
    {
        if (_loaded) return true;
        try
        {
            _notes = System.IO.File.Exists(File) ? System.IO.File.ReadAllLines(File).Where(l => l.Length > 0).ToList() : [];
            _loaded = true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        return _loaded;
    }

    // Grava num arquivo temporário e troca: uma queda no meio não perde as notas que já existiam.
    void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(File)!);
            var temp = File + ".tmp";
            System.IO.File.WriteAllLines(temp, _notes);
            System.IO.File.Move(temp, File, overwrite: true);
            _problem = "";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _problem = L.F("Não deu para salvar as notas agora: {0}", ex.Message);   // ficam na tela; a próxima mudança tenta de novo
        }
    }

    void Add()
    {
        var text = string.Join(' ', _input.Text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries)).Trim();
        if (text.Length == 0) return;
        if (!TryLoad()) { Rebuild(); return; }   // a nota fica no campo
        _notes.Insert(0, text);
        _input.Clear();
        Save();
        Rebuild();
    }

    void Rebuild()
    {
        _list.Children.Clear();
        foreach (var note in _notes)
        {
            var text = new TextBlock { Text = note, Foreground = Ui.Text, FontSize = 13, TextWrapping = TextWrapping.Wrap, Cursor = Cursors.Hand, ToolTip = L.T("Clique para copiar") };
            text.MouseLeftButtonUp += (_, e) => { try { Clipboard.SetText(note); } catch (System.Runtime.InteropServices.COMException) { } e.Handled = true; };
            text.MouseLeftButtonDown += (_, e) => e.Handled = true;   // não vira arraste nem trava da ilha
            var remove = Ui.Button("", 10, () => { _notes.Remove(note); Save(); Rebuild(); });
            remove.ToolTip = L.T("Apagar");
            DockPanel.SetDock(remove, Dock.Right);
            _list.Children.Add(new DockPanel { Margin = new Thickness(2, 0, 0, 6), Children = { remove, text } });
        }
        string message = !_loaded ? L.T("Não deu para ler as notas agora (outro programa está com o arquivo). Tento de novo ao abrir esta aba.")
            : _problem.Length > 0 ? _problem : _notes.Count == 0 ? L.T("Nenhuma nota ainda.") : "";
        if (message.Length > 0)
            _list.Children.Add(new TextBlock { Text = message, Foreground = Ui.Dim, FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(2, 0, 0, 0) });
        Changed?.Invoke();
    }
}
