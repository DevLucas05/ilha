using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage;

namespace Ilha;

/// <summary>
/// Aba "Prateleira", como no Atoll: arquivos soltos na ilha ficam guardados (lista em prateleira.txt) para arrastar
/// para outro programa depois. Juntos dá para zipar, compartilhar (painel do Windows) e converter imagens.
/// Clique duplo abre o arquivo; o × tira da prateleira (o arquivo fica onde está).
/// </summary>
sealed class ShelfModule : IIslandModule
{
    static readonly string ListFile = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Ilha", "prateleira.txt");
    static readonly string[] Images = [".png", ".jpg", ".jpeg", ".bmp", ".gif", ".tif", ".tiff", ".webp"];

    readonly List<string> _items = [];
    readonly StackPanel _rows = new();
    readonly TextBlock _empty = Ui.Label(12, Ui.Dim), _status = Ui.Label(12, Ui.Dim);
    readonly WrapPanel _actions = new() { Margin = new Thickness(0, 8, 0, 0) };
    readonly Button _toPng, _toJpg;
    DataTransferManager? _share;

    public FrameworkElement CompactView { get; } = new Grid();
    public FrameworkElement ExpandedView { get; }
    public int Priority => 0;
    public string Page => "Prateleira";
    public string PageGlyph => "\uE7B8";   // caixa
    public bool AcceptsFiles => true;
    public event Action? Changed;

    static ShelfModule() => Debug.Assert(FreeName(@"C:\nao-existe\foto.png", ".jpg") == @"C:\nao-existe\foto.jpg");

    public ShelfModule()
    {
        _empty.Text = L.T("Solte arquivos aqui para guardar e arrastar depois");
        _empty.TextWrapping = TextWrapping.Wrap;   // em inglês a frase passa da largura da ilha
        _empty.TextTrimming = TextTrimming.None;
        _status.TextWrapping = TextWrapping.Wrap;
        _status.TextTrimming = TextTrimming.None;
        _status.Margin = new Thickness(0, 6, 0, 0);
        _toPng = Action(L.T("Converter p/ PNG"), () => Convert(".png"));
        _toJpg = Action(L.T("Converter p/ JPG"), () => Convert(".jpg"));
        _actions.Children.Add(Action(L.T("Zipar"), Zip));
        _actions.Children.Add(Action(L.T("Compartilhar"), Share));
        _actions.Children.Add(_toPng);
        _actions.Children.Add(_toJpg);
        _actions.Children.Add(Action(L.T("Limpar"), () => { _items.Clear(); Save(); Rebuild(); }));
        var scroll = new ScrollViewer { MaxHeight = 190, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, Content = _rows };
        ExpandedView = new StackPanel { Children = { _empty, scroll, _actions, _status } };
        try { if (File.Exists(ListFile)) _items.AddRange(File.ReadAllLines(ListFile).Where(p => File.Exists(p) || Directory.Exists(p))); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { _unread = true; }
        Rebuild();
    }

    static Button Action(string text, Action onClick)
    {
        var b = Ui.Button(text, 11, onClick, text: true);
        b.Margin = new Thickness(0, 0, 6, 4);
        return b;
    }

    public void TakeFiles(string[] files)
    {
        foreach (var f in files)
            if (!_items.Contains(f, StringComparer.OrdinalIgnoreCase) && (File.Exists(f) || Directory.Exists(f))) _items.Add(f);
        Save();
        Rebuild();
        Say(L.F("{0} na prateleira. Arraste de volta para qualquer programa.", files.Length));
    }

    bool _unread;   // prateleira.txt não foi lido: gravar por cima apagaria a lista que está lá

    void Save()
    {
        if (_unread) return;
        try
        {
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(ListFile)!);
            File.WriteAllLines(ListFile, _items);
        }
        catch (IOException) { /* a lista só não sobrevive a reiniciar */ }
    }

    void Say(string text)
    {
        _status.Text = text;
        Changed?.Invoke();
    }

    void Rebuild()
    {
        _rows.Children.Clear();
        foreach (var path in _items) _rows.Children.Add(Row(path));
        _empty.Visibility = _items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        _actions.Visibility = _items.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        bool images = _items.Any(IsImage);
        _toPng.Visibility = _toJpg.Visibility = images ? Visibility.Visible : Visibility.Collapsed;
        Changed?.Invoke();
    }

    static bool IsImage(string path) => Images.Contains(System.IO.Path.GetExtension(path), StringComparer.OrdinalIgnoreCase);

    // Uma linha: ícone do Windows, nome, ×. Arrastar a linha leva o arquivo para outro programa.
    FrameworkElement Row(string path)
    {
        var name = Ui.Label(12, Ui.Text);
        name.Text = System.IO.Path.GetFileName(path.TrimEnd('\\'));
        name.Margin = new Thickness(8, 0, 0, 0);
        name.MaxWidth = 290;
        var remove = Ui.Button("\uE711", 10, () => { _items.Remove(path); Save(); Rebuild(); });
        remove.Padding = new Thickness(6, 2, 6, 2);
        System.Windows.Automation.AutomationProperties.SetName(remove, L.F("Tirar {0}", name.Text));
        DockPanel.SetDock(remove, Dock.Right);
        // Alfinete: põe o app, atalho ou pasta no dock (aba Apps).
        var pin = Ui.Button("", 10, () => { DockModule.Pin(path); Say(L.F("{0} está no dock (aba Apps).", name.Text)); });
        pin.Padding = new Thickness(6, 2, 6, 2);
        pin.ToolTip = L.T("Fixar no dock");
        System.Windows.Automation.AutomationProperties.SetName(pin, L.F("Fixar {0}", name.Text));
        DockPanel.SetDock(pin, Dock.Right);
        var row = new DockPanel
        {
            Background = Brushes.Transparent, Margin = new Thickness(0, 1, 0, 1), Cursor = Cursors.Hand, ToolTip = path,
            Children = { remove, pin, Icon(path), name },
        };
        Point? press = null;
        row.MouseLeftButtonDown += (_, e) =>
        {
            if (e.ClickCount == 2) Open(path);
            press = e.GetPosition(row);
            row.CaptureMouse();   // a linha tem 14 px: um puxão rápido sai dela antes dos 5 px, e sem captura o arraste se perde
            e.Handled = true;     // não vira arraste da ilha
        };
        row.MouseLeftButtonUp += (_, _) => { press = null; row.ReleaseMouseCapture(); };
        row.MouseMove += (_, e) =>
        {
            if (press is not Point p || e.LeftButton != MouseButtonState.Pressed) { press = null; return; }
            if ((e.GetPosition(row) - p).Length < 5) return;
            press = null;
            row.ReleaseMouseCapture();
            DragDrop.DoDragDrop(row, new DataObject(DataFormats.FileDrop, new[] { path }), DragDropEffects.Copy);   // só cópia: mover tirava o original do lugar (e na Lixeira, apagava)
        };
        return row;
    }

    static FrameworkElement Icon(string path)
    {
        if (Native.FileIcon(path) is { } icon) return new Image { Width = 18, Height = 18, VerticalAlignment = VerticalAlignment.Center, Source = icon };
        return new TextBlock { FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = 15, Text = Directory.Exists(path) ? "\uE8B7" : "\uE8A5", Foreground = Ui.Text, VerticalAlignment = VerticalAlignment.Center };
    }

    void Open(string path)
    {
        try { Process.Start(new ProcessStartInfo(path) { UseShellExecute = true }); }
        catch (System.ComponentModel.Win32Exception) { Say(L.T("Nenhum programa abre esse arquivo.")); }
    }

    // Zip ao lado do primeiro item (ou em Downloads, se lá não der); pastas entram inteiras. O zip vai para a prateleira.
    async void Zip()
    {
        var items = _items.ToList();
        string name = $"Prateleira {DateTime.Now:yyyy-MM-dd HH-mm-ss}.zip";
        Say(L.T("Zipando…"));
        try
        {
            string zip = await Task.Run(() =>
            {
                foreach (var dir in new[] { System.IO.Path.GetDirectoryName(items[0].TrimEnd('\\')), Native.KnownFolder("374DE290-123F-4565-9164-39C4925E467B") })
                {
                    if (dir == null) continue;
                    string target = System.IO.Path.Combine(dir, name);
                    try { WriteZip(target, items); return target; }
                    catch (UnauthorizedAccessException) { /* pasta sem permissão: tenta Downloads */ }
                }
                throw new UnauthorizedAccessException(L.T("sem pasta para gravar o zip"));
            });
            _items.Add(zip);
            Save();
            Rebuild();
            Say(L.F("Zip criado: {0}", System.IO.Path.GetFileName(zip)));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Say(L.F("Não deu para zipar: {0}", ex.Message)); }
    }

    static void WriteZip(string target, List<string> items)
    {
        using var zip = ZipFile.Open(target, ZipArchiveMode.Create);
        foreach (var item in items)
        {
            if (File.Exists(item)) { zip.CreateEntryFromFile(item, System.IO.Path.GetFileName(item)); continue; }
            if (!Directory.Exists(item)) continue;
            string root = System.IO.Path.GetDirectoryName(item.TrimEnd('\\'))!;
            foreach (var file in Directory.EnumerateFiles(item, "*", SearchOption.AllDirectories))
                zip.CreateEntryFromFile(file, System.IO.Path.GetRelativePath(root, file));
        }
    }

    // Painel Compartilhar do Windows (o mesmo do Explorador) com os arquivos da prateleira.
    void Share()
    {
        var island = Application.Current.Windows.OfType<IslandWindow>().FirstOrDefault();
        if (island == null) return;
        var hwnd = new WindowInteropHelper(island).Handle;
        if (_share == null)
        {
            _share = DataTransferManagerInterop.GetForWindow(hwnd);
            _share.DataRequested += async (_, args) =>
            {
                var deferral = args.Request.GetDeferral();
                try
                {
                    var storage = new List<IStorageItem>();
                    foreach (var p in _items.ToList())
                        storage.Add(File.Exists(p) ? await StorageFile.GetFileFromPathAsync(p) : await StorageFolder.GetFolderFromPathAsync(p));
                    args.Request.Data.Properties.Title = L.T("Prateleira da Ilha");
                    args.Request.Data.SetStorageItems(storage);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { args.Request.FailWithDisplayText(L.T("Um arquivo da prateleira sumiu.")); }
                finally { deferral.Complete(); }
            };
        }
        island.TakeKeyboard();   // peculiaridade: o painel só abre para a janela da frente; sem foco, o Windows ignora em silêncio
        DataTransferManagerInterop.ShowShareUIForWindow(hwnd);
    }

    // Imagens da prateleira em PNG ou JPG, ao lado das originais (sem sobrescrever). JPG não tem transparência: fundo branco.
    void Convert(string extension)
    {
        int done = 0;
        foreach (var path in _items.Where(IsImage).ToList())
        {
            if (string.Equals(System.IO.Path.GetExtension(path), extension, StringComparison.OrdinalIgnoreCase)) continue;
            try
            {
                var frame = BitmapDecoder.Create(new Uri(path), BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.OnLoad).Frames[0];
                BitmapEncoder encoder = extension == ".png" ? new PngBitmapEncoder() : new JpegBitmapEncoder { QualityLevel = 92 };
                encoder.Frames.Add(BitmapFrame.Create(extension == ".jpg" ? OnWhite(frame) : frame));
                string target = FreeName(path, extension);
                using (var file = File.Create(target)) encoder.Save(file);
                _items.Add(target);
                done++;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or FileFormatException) { Say(L.F("Não deu para converter {0}: {1}", System.IO.Path.GetFileName(path), ex.Message)); }
        }
        Save();
        Rebuild();
        if (done > 0) Say(L.F("{0} convertida(s) para {1}, ao lado das originais.", done, extension[1..].ToUpperInvariant()));
    }

    static BitmapSource OnWhite(BitmapSource image)
    {
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            var rect = new Rect(0, 0, image.PixelWidth, image.PixelHeight);
            dc.DrawRectangle(Brushes.White, null, rect);
            dc.DrawImage(image, rect);
        }
        var target = new RenderTargetBitmap(image.PixelWidth, image.PixelHeight, 96, 96, PixelFormats.Pbgra32);
        target.Render(visual);
        return target;
    }

    // foto.png → foto.jpg, ou foto (2).jpg se já existe.
    static string FreeName(string path, string extension)
    {
        string dir = System.IO.Path.GetDirectoryName(path)!, name = System.IO.Path.GetFileNameWithoutExtension(path);
        string target = System.IO.Path.Combine(dir, name + extension);
        for (int i = 2; File.Exists(target); i++) target = System.IO.Path.Combine(dir, $"{name} ({i}){extension}");
        return target;
    }
}
