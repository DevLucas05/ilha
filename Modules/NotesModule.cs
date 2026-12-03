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

    readonly List<string> _notes = Load();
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
        _input.FontFamily = Ui.TextFont;
        _input.FontSize = 13;
        _input.KeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; Add(); } };
        _placeholder.Text = "Nova nota…";
        _placeholder.Margin = new Thickness(11, 0, 0, 0);
        _placeholder.IsHitTestVisible = false;
        _input.TextChanged += (_, _) => _placeholder.Visibility = _input.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        var field = new Border { Background = Ui.Track, CornerRadius = new CornerRadius(10), Child = new Grid { Children = { _input, _placeholder } } };
        var scroll = new ScrollViewer { MaxHeight = 220, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, Content = _list, Margin = new Thickness(0, 0, 0, 8) };
        ExpandedView = new StackPanel { Children = { scroll, field } };
        Rebuild();
    }

    static List<string> Load()
    {
        try { return System.IO.File.Exists(File) ? System.IO.File.ReadAllLines(File).Where(l => l.Length > 0).ToList() : []; }
        catch (IOException) { return []; }
    }

    // Grava num arquivo temporário e troca: uma queda no meio não perde as notas que já existiam.
    void Save()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(File)!);
        var temp = File + ".tmp";
        System.IO.File.WriteAllLines(temp, _notes);
        System.IO.File.Move(temp, File, overwrite: true);
    }

    void Add()
    {
        var text = string.Join(' ', _input.Text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries)).Trim();
        if (text.Length == 0) return;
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
            var text = new TextBlock { Text = note, Foreground = Ui.Text, FontSize = 13, FontFamily = Ui.TextFont, TextWrapping = TextWrapping.Wrap, Cursor = Cursors.Hand, ToolTip = "Clique para copiar" };
            text.MouseLeftButtonUp += (_, e) => { try { Clipboard.SetText(note); } catch (System.Runtime.InteropServices.COMException) { } e.Handled = true; };
            text.MouseLeftButtonDown += (_, e) => e.Handled = true;   // não vira arraste nem trava da ilha
            var remove = Ui.Button("", 10, () => { _notes.Remove(note); Save(); Rebuild(); });
            remove.ToolTip = "Apagar";
            DockPanel.SetDock(remove, Dock.Right);
            _list.Children.Add(new DockPanel { Margin = new Thickness(2, 0, 0, 6), Children = { remove, text } });
        }
        if (_notes.Count == 0) _list.Children.Add(new TextBlock { Text = "Nenhuma nota ainda.", Foreground = Ui.Dim, FontSize = 12, Margin = new Thickness(2, 0, 0, 0) });
        Changed?.Invoke();
    }
}
