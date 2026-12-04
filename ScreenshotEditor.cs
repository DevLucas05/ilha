using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Ink;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Ilha;

/// <summary>
/// Editor de print, como no Atoll: caneta e marca-texto (o InkCanvas do próprio WPF), borracha, desfazer, texto
/// (OCR do Windows) e copiar/salvar (por cima do arquivo do print). Janela comum: pega o foco, Esc fecha.
/// A tradução do Atoll fica de fora: precisa de um serviço externo, que o usuário não aprovou.
/// </summary>
sealed class ScreenshotEditor : Window
{
    static readonly (string Name, Color Color)[] Inks =
        [(L.T("Vermelho"), Color.FromRgb(0xFF, 0x3B, 0x30)), (L.T("Amarelo"), Color.FromRgb(0xFF, 0xD6, 0x0A)), (L.T("Azul"), Color.FromRgb(0x0A, 0x84, 0xFF)), (L.T("Preto"), Colors.Black), (L.T("Branco"), Colors.White)];

    readonly BitmapSource _image;
    readonly string _path;
    readonly InkCanvas _ink;
    readonly TextBlock _status = new() { Foreground = Brushes.Gainsboro, Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
    Color _color = Inks[0].Color;
    bool _highlighter;

    public ScreenshotEditor(BitmapSource image, string path)
    {
        _image = image;
        _path = path;
        Title = L.T("Ilha — editar print");
        Background = new SolidColorBrush(Color.FromRgb(0x1C, 0x1C, 0x1E));
        FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI");
        // Do tamanho do print, até 80% da tela.
        double k = Math.Min(1, Math.Min(SystemParameters.WorkArea.Width * 0.8 / image.Width, (SystemParameters.WorkArea.Height * 0.8 - 60) / image.Height));
        Width = Math.Max(520, image.Width * k + 40);
        Height = image.Height * k + 110;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;

        // A tinta fica nas coordenadas do print (o Viewbox só mostra menor), então salvar não precisa reescalar traço.
        _ink = new InkCanvas { Width = image.Width, Height = image.Height, Background = new ImageBrush(image), Cursor = Cursors.Pen };
        System.Windows.Automation.AutomationProperties.SetName(_ink, L.T("Área de desenho"));
        Pen(highlighter: false);

        var tools = new WrapPanel { Margin = new Thickness(10, 8, 10, 4) };
        tools.Children.Add(Tool(L.T("Caneta"), () => Pen(highlighter: false)));
        tools.Children.Add(Tool(L.T("Marca-texto"), () => Pen(highlighter: true)));
        foreach (var (name, color) in Inks)
        {
            var swatch = Tool("", () => { _color = color; Pen(_highlighter); });
            swatch.Background = new SolidColorBrush(color);
            swatch.Width = swatch.Height = 22;
            swatch.ToolTip = name;
            System.Windows.Automation.AutomationProperties.SetName(swatch, L.F("Cor {0}", name));
            tools.Children.Add(swatch);
        }
        tools.Children.Add(Tool(L.T("Borracha"), () => _ink.EditingMode = InkCanvasEditingMode.EraseByStroke));
        tools.Children.Add(Tool(L.T("Desfazer"), () => { if (_ink.Strokes.Count > 0) _ink.Strokes.RemoveAt(_ink.Strokes.Count - 1); }));
        tools.Children.Add(Tool(L.T("Texto"), ReadText));
        tools.Children.Add(Tool(L.T("Copiar"), Copy));
        tools.Children.Add(Tool(L.T("Salvar"), Save));
        tools.Children.Add(_status);

        var canvas = new Viewbox { Child = _ink, Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly, Margin = new Thickness(10, 0, 10, 10) };
        var root = new DockPanel();
        DockPanel.SetDock(tools, Dock.Top);
        root.Children.Add(tools);
        root.Children.Add(canvas);
        Content = root;
        KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) Close();
            if (e.Key == Key.Z && Keyboard.Modifiers == ModifierKeys.Control && _ink.Strokes.Count > 0) _ink.Strokes.RemoveAt(_ink.Strokes.Count - 1);
        };
    }

    static Button Tool(string text, Action onClick)
    {
        var b = new Button { Content = text, Margin = new Thickness(0, 0, 6, 4), Padding = new Thickness(10, 3, 10, 3), MinHeight = 22 };
        b.Click += (_, _) => onClick();
        return b;
    }

    void Pen(bool highlighter)
    {
        _highlighter = highlighter;
        _ink.EditingMode = InkCanvasEditingMode.Ink;
        _ink.DefaultDrawingAttributes = new DrawingAttributes
        {
            Color = _color, IsHighlighter = highlighter, FitToCurve = true,
            Width = highlighter ? 18 : 4, Height = highlighter ? 18 : 4,
            StylusTip = highlighter ? StylusTip.Rectangle : StylusTip.Ellipse,
        };
    }

    // O print com a tinta, no tamanho original em pixels.
    BitmapSource Flatten()
    {
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawImage(_image, new Rect(0, 0, _image.Width, _image.Height));
            _ink.Strokes.Draw(dc);
        }
        var bmp = new RenderTargetBitmap(_image.PixelWidth, _image.PixelHeight, _image.DpiX, _image.DpiY, PixelFormats.Pbgra32);
        bmp.Render(visual);
        bmp.Freeze();
        return bmp;
    }

    void Copy()
    {
        try { Clipboard.SetImage(Flatten()); _status.Text = L.T("Copiado"); }
        catch (System.Runtime.InteropServices.ExternalException) { _status.Text = L.T("A área de transferência está ocupada"); }
    }

    void Save()
    {
        try
        {
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(Flatten()));
            using (var file = File.Create(_path)) encoder.Save(file);
            _status.Text = L.F("Salvo em {0}", System.IO.Path.GetFileName(_path));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { _status.Text = L.F("Não deu para salvar: {0}", ex.Message); }
    }

    async void ReadText()
    {
        _status.Text = L.T("Lendo…");
        var text = await Capture.RecognizeTextAsync(_image);
        if (string.IsNullOrWhiteSpace(text)) { _status.Text = L.T(text == null ? "O Windows não tem idioma com OCR" : "Nenhum texto no print"); return; }
        try { Clipboard.SetText(text); _status.Text = L.T("Texto copiado"); }
        catch (System.Runtime.InteropServices.ExternalException) { _status.Text = L.T("A área de transferência está ocupada"); }
    }
}
