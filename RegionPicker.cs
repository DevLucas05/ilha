using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using Forms = System.Windows.Forms;

namespace Ilha;

/// <summary>
/// A tela congelada e escurecida, como o recorte do Windows: arrastar escolhe uma área; no modo cor, clicar
/// escolhe o pixel. Esc, botão direito ou trocar de janela cancela. É uma janela comum: precisa do foco para o Esc.
/// </summary>
sealed class RegionPicker : Window
{
    static readonly Brush Shade = Freeze(new SolidColorBrush(Color.FromArgb(0x88, 0, 0, 0)));

    readonly BitmapSource _shot;
    readonly bool _colorMode;
    readonly Path _shade = new() { Fill = Shade, IsHitTestVisible = false };
    readonly Rectangle _box = new() { Stroke = Brushes.White, StrokeThickness = 1, IsHitTestVisible = false, Visibility = Visibility.Collapsed };
    readonly Border _loupe;
    readonly TextBlock _loupeText = new() { Foreground = Brushes.White, FontSize = 12, Margin = new Thickness(6, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
    readonly Rectangle _loupeColor = new() { Width = 14, Height = 14, RadiusX = 3, RadiusY = 3, Stroke = Brushes.White, StrokeThickness = 1 };
    readonly Canvas _canvas = new();
    readonly TaskCompletionSource<object?> _result = new();
    Point? _start;

    /// <summary>Área escolhida do print, ou null se cancelou.</summary>
    public static async Task<BitmapSource?> PickRegionAsync(BitmapSource shot, System.Drawing.Rectangle bounds) =>
        await Open(shot, bounds, colorMode: false) as BitmapSource;

    /// <summary>Cor do pixel clicado, ou null se cancelou.</summary>
    public static async Task<Color?> PickColorAsync(BitmapSource shot, System.Drawing.Rectangle bounds) =>
        await Open(shot, bounds, colorMode: true) as Color?;

    static Task<object?> Open(BitmapSource shot, System.Drawing.Rectangle bounds, bool colorMode)
    {
        var picker = new RegionPicker(shot, bounds, colorMode);
        picker.Show();
        picker.Activate();
        picker.Focus();
        return picker._result.Task;
    }

    RegionPicker(BitmapSource shot, System.Drawing.Rectangle bounds, bool colorMode)
    {
        _shot = shot;
        _colorMode = colorMode;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        Topmost = true;
        Background = Brushes.Black;
        Cursor = Cursors.Cross;
        // Pixels físicos em DIPs: a ilha não declara DPI por monitor, então o WPF usa o DPI do sistema.
        double k = SystemParameters.PrimaryScreenWidth / Forms.Screen.PrimaryScreen!.Bounds.Width;
        (Left, Top, Width, Height) = (bounds.Left * k, bounds.Top * k, bounds.Width * k, bounds.Height * k);

        _loupe = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(0xE0, 0x1C, 0x1C, 0x1E)), CornerRadius = new CornerRadius(6),
            Padding = new Thickness(6, 4, 8, 4), IsHitTestVisible = false, Visibility = Visibility.Collapsed,
            Child = new StackPanel { Orientation = Orientation.Horizontal, Children = { _loupeColor, _loupeText } },
        };
        var hint = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(0xE0, 0x1C, 0x1C, 0x1E)), CornerRadius = new CornerRadius(8),
            Padding = new Thickness(12, 6, 12, 6), Margin = new Thickness(0, 60, 0, 0), IsHitTestVisible = false,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top,
            Child = new TextBlock
            {
                Foreground = Brushes.White, FontSize = 13,
                Text = L.T(colorMode ? "Clique na cor que quer copiar · Esc cancela" : "Arraste para escolher a área · Esc cancela"),
            },
        };
        _canvas.Children.Add(_box);
        _canvas.Children.Add(_loupe);
        Content = new Grid { Children = { new Image { Source = shot, Stretch = Stretch.Fill }, _shade, _canvas, hint } };
        Loaded += (_, _) => ShadeAllBut(Rect.Empty);

        MouseLeftButtonDown += (_, e) => { _start = e.GetPosition(this); CaptureMouse(); };
        MouseMove += (_, e) => Moved(e.GetPosition(this));
        MouseLeftButtonUp += (_, e) => Released(e.GetPosition(this));
        MouseRightButtonUp += (_, _) => Finish(null);
        KeyDown += (_, e) => { if (e.Key == Key.Escape) Finish(null); };
        Deactivated += (_, _) => Finish(null);
    }

    static T Freeze<T>(T f) where T : Freezable { f.Freeze(); return f; }

    void Moved(Point p)
    {
        if (_colorMode)
        {
            var c = PixelAt(p);
            _loupeColor.Fill = new SolidColorBrush(c);
            _loupeText.Text = Hex(c);
            _loupe.Visibility = Visibility.Visible;
            Canvas.SetLeft(_loupe, p.X + 16);
            Canvas.SetTop(_loupe, p.Y + 16);
            return;
        }
        if (_start is not Point s) return;
        var r = new Rect(s, p);
        ShadeAllBut(r);
        _box.Visibility = Visibility.Visible;
        (_box.Width, _box.Height) = (r.Width, r.Height);
        Canvas.SetLeft(_box, r.X);
        Canvas.SetTop(_box, r.Y);
    }

    void Released(Point p)
    {
        ReleaseMouseCapture();
        if (_colorMode) { Finish(PixelAt(p)); return; }
        if (_start is not Point s) return;
        _start = null;
        var px = ToPixels(new Rect(s, p));
        if (px.Width < 4 || px.Height < 4)   // clique sem arrastar: continua escolhendo
        {
            _box.Visibility = Visibility.Collapsed;
            ShadeAllBut(Rect.Empty);
            return;
        }
        var crop = new CroppedBitmap(_shot, px);
        crop.Freeze();
        Finish(crop);
    }

    void Finish(object? result)
    {
        if (!_result.TrySetResult(result)) return;   // Deactivated chega também depois do Close
        Close();
    }

    void ShadeAllBut(Rect hole) =>
        _shade.Data = new CombinedGeometry(GeometryCombineMode.Exclude, new RectangleGeometry(new Rect(0, 0, ActualWidth, ActualHeight)), new RectangleGeometry(hole));

    // DIPs da janela em pixels do print (a imagem está esticada na janela inteira).
    Int32Rect ToPixels(Rect r)
    {
        double sx = _shot.PixelWidth / ActualWidth, sy = _shot.PixelHeight / ActualHeight;
        int x = (int)Math.Clamp(r.X * sx, 0, _shot.PixelWidth - 1), y = (int)Math.Clamp(r.Y * sy, 0, _shot.PixelHeight - 1);
        return new Int32Rect(x, y, Math.Min((int)(r.Width * sx), _shot.PixelWidth - x), Math.Min((int)(r.Height * sy), _shot.PixelHeight - y));
    }

    Color PixelAt(Point p)
    {
        var px = ToPixels(new Rect(p, new Size(0, 0)));
        var one = new FormatConvertedBitmap(new CroppedBitmap(_shot, new Int32Rect(px.X, px.Y, 1, 1)), PixelFormats.Bgra32, null, 0);
        var bgra = new byte[4];
        one.CopyPixels(bgra, 4, 0);
        return Color.FromRgb(bgra[2], bgra[1], bgra[0]);
    }

    public static string Hex(Color c) => $"#{c.R:X2}{c.G:X2}{c.B:X2}";
}
