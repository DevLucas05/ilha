using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Windows.Media.Ocr;
using BitmapFrame = System.Windows.Media.Imaging.BitmapFrame;
using BitmapPixelFormat = Windows.Graphics.Imaging.BitmapPixelFormat;
using SoftwareBitmap = Windows.Graphics.Imaging.SoftwareBitmap;
using Forms = System.Windows.Forms;

namespace Ilha;

/// <summary>
/// Prints, texto (o OCR do próprio Windows) e QR (ZXing) das ações rápidas. A ilha está fora das capturas
/// (WDA_EXCLUDEFROMCAPTURE), então nunca aparece no print.
/// </summary>
static class Capture
{
    static Capture() => SelfTest();

    /// <summary>A tela inteira do monitor sob o cursor; <paramref name="bounds"/> em pixels físicos.</summary>
    public static BitmapSource MonitorUnderCursor(out System.Drawing.Rectangle bounds)
    {
        var b = bounds = Forms.Screen.FromPoint(Forms.Cursor.Position).Bounds;
        IntPtr screen = GetDC(IntPtr.Zero), memory = CreateCompatibleDC(screen), bitmap = CreateCompatibleBitmap(screen, b.Width, b.Height);
        try
        {
            var old = SelectObject(memory, bitmap);
            // CAPTUREBLT: pega também janelas em camadas de outros programas (menus, dicas, sobreposições).
            // GDI direto: o Graphics.CopyFromScreen do System.Drawing recusa SourceCopy | CaptureBlt.
            BitBlt(memory, 0, 0, b.Width, b.Height, screen, b.Left, b.Top, SRCCOPY | CAPTUREBLT);
            SelectObject(memory, old);
            var shot = Imaging.CreateBitmapSourceFromHBitmap(bitmap, IntPtr.Zero, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            shot.Freeze();
            return shot;
        }
        finally
        {
            DeleteObject(bitmap);
            DeleteDC(memory);
            ReleaseDC(IntPtr.Zero, screen);
        }
    }

    const uint SRCCOPY = 0x00CC0020, CAPTUREBLT = 0x40000000;
    [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr hwnd);
    [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr hwnd, IntPtr dc);
    [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleBitmap(IntPtr dc, int width, int height);
    [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr dc, IntPtr obj);
    [DllImport("gdi32.dll")] static extern bool BitBlt(IntPtr dest, int x, int y, int w, int h, IntPtr src, int sx, int sy, uint rop);
    [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr dc);

    /// <summary>Salva em Imagens\Capturas de tela (a pasta do Win+PrtScn) e devolve o caminho.</summary>
    public static string SavePng(BitmapSource image)
    {
        string dir = Native.KnownFolder("B7BEDE81-DF94-4682-A7D8-57A52620B86F")   // FOLDERID_Screenshots
            ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "Screenshots");
        Directory.CreateDirectory(dir);
        string name = $"Ilha {DateTime.Now:yyyy-MM-dd HH-mm-ss}", path = Path.Combine(dir, name + ".png");
        for (int i = 2; File.Exists(path); i++) path = Path.Combine(dir, $"{name} ({i}).png");   // dois prints no mesmo segundo
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(image));
        using var file = File.Create(path);
        encoder.Save(file);
        return path;
    }

    /// <summary>Texto da imagem, uma linha por linha lida; null se o Windows não tem idioma de OCR instalado.</summary>
    public static async Task<string?> RecognizeTextAsync(BitmapSource image)
    {
        var engine = OcrEngine.TryCreateFromUserProfileLanguages();
        if (engine == null) return null;
        // Letra de tela é pequena para o OCR: ampliar 2x (dentro do limite do Windows) acerta bem mais.
        double k = Math.Min(2, OcrEngine.MaxImageDimension / (double)Math.Max(image.PixelWidth, image.PixelHeight));
        var (pixels, w, h) = Bgra(k == 1 ? image : new TransformedBitmap(image, new ScaleTransform(k, k)));
        using var bitmap = SoftwareBitmap.CreateCopyFromBuffer(pixels.AsBuffer(), BitmapPixelFormat.Bgra8, w, h);
        var result = await engine.RecognizeAsync(bitmap);
        return string.Join(Environment.NewLine, result.Lines.Select(l => l.Text));
    }

    /// <summary>Conteúdo do QR na imagem, ou null se não achou.</summary>
    public static string? DecodeQr(BitmapSource image)
    {
        var (pixels, w, h) = Bgra(image);
        return DecodeQr(pixels, w, h);
    }

    static string? DecodeQr(byte[] bgra, int w, int h)
    {
        var reader = new ZXing.BarcodeReaderGeneric
        {
            AutoRotate = true,
            Options = { TryHarder = true, PossibleFormats = [ZXing.BarcodeFormat.QR_CODE] },
        };
        return reader.Decode(bgra, w, h, ZXing.RGBLuminanceSource.BitmapFormat.BGRA32)?.Text;
    }

    static (byte[] Pixels, int Width, int Height) Bgra(BitmapSource image)
    {
        var bgra = new FormatConvertedBitmap(image, PixelFormats.Bgra32, null, 0);
        int w = bgra.PixelWidth, h = bgra.PixelHeight;
        var pixels = new byte[w * h * 4];
        bgra.CopyPixels(pixels, w * 4, 0);
        return (pixels, w, h);
    }

    // Um QR gerado pelo próprio ZXing tem de voltar igual (só no Debug).
    [Conditional("DEBUG")]
    static void SelfTest()
    {
        var qr = new ZXing.BarcodeWriterPixelData { Format = ZXing.BarcodeFormat.QR_CODE, Options = { Width = 120, Height = 120 } }.Write("https://ilha.test/qr");
        Debug.Assert(DecodeQr(qr.Pixels, qr.Width, qr.Height) == "https://ilha.test/qr");
    }

    [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr handle);
}
