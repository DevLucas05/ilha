using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Ilha;

/// <summary>
/// Copia, em 1/4 da resolução, a área da tela atrás da janela para um WriteableBitmap: o fundo do vidro.
/// A janela precisa estar fora das capturas (WDA_EXCLUDEFROMCAPTURE), senão ela copiaria a si mesma.
/// </summary>
sealed class ScreenBackdrop
{
    public const int Scale = 4;          // barato, e o desfoque esconde a perda de resolução
    const uint SRCCOPY = 0x00CC0020;
    const int HALFTONE = 4;              // média dos pixels ao reduzir, em vez de pular pixels

    IntPtr _memDc, _dib, _bits;
    byte[] _pixels = [];
    int _w, _h, _lastHash;

    public WriteableBitmap? Bitmap { get; private set; }

    /// <summary>Copia a área (pixels físicos da tela). Devolve false se nada mudou desde a última cópia.</summary>
    public bool Capture(int x, int y, int width, int height)
    {
        int w = Math.Max(1, width / Scale), h = Math.Max(1, height / Scale);
        if (w != _w || h != _h) Allocate(w, h);
        var screen = GetDC(IntPtr.Zero);
        try { StretchBlt(_memDc, 0, 0, w, h, screen, x, y, width, height, SRCCOPY); }
        finally { ReleaseDC(IntPtr.Zero, screen); }
        GdiFlush();
        Marshal.Copy(_bits, _pixels, 0, _pixels.Length);
        // Fundo parado (o caso comum no topo da tela): não redesenha a janela transparente à toa.
        var hash = new HashCode();
        hash.AddBytes(_pixels);
        int now = hash.ToHashCode();
        if (now == _lastHash) return false;
        _lastHash = now;
        Bitmap!.WritePixels(new Int32Rect(0, 0, w, h), _pixels, w * 4, 0);
        return true;
    }

    /// <summary>Brilho médio (0 = preto, 1 = branco) de um retângulo da última cópia, em pixels da cópia.</summary>
    public double Luminance(int x, int y, int w, int h) => Luminance(_pixels, _w, _h, x, y, w, h);

    static ScreenBackdrop() =>
        System.Diagnostics.Debug.Assert(Math.Abs(Luminance([255, 255, 255, 0, 0, 0, 0, 0], 2, 1, 0, 0, 2, 1) - 0.5) < 0.01);

    static double Luminance(byte[] bgra, int width, int height, int x, int y, int w, int h)
    {
        int x0 = Math.Clamp(x, 0, width), y0 = Math.Clamp(y, 0, height);
        int x1 = Math.Clamp(x + w, 0, width), y1 = Math.Clamp(y + h, 0, height);
        double sum = 0;
        int count = 0;
        for (int row = y0; row < y1; row++)
            for (int col = x0; col < x1; col++, count++)
            {
                int i = (row * width + col) * 4;
                sum += 0.0722 * bgra[i] + 0.7152 * bgra[i + 1] + 0.2126 * bgra[i + 2];
            }
        return count == 0 ? 0 : sum / count / 255;
    }

    void Allocate(int w, int h)
    {
        if (_memDc != IntPtr.Zero) { DeleteDC(_memDc); DeleteObject(_dib); }
        var header = new BitmapInfoHeader { Size = 40, Width = w, Height = -h, Planes = 1, BitCount = 32 };   // -h: de cima para baixo
        _dib = CreateDIBSection(IntPtr.Zero, ref header, 0, out _bits, IntPtr.Zero, 0);
        _memDc = CreateCompatibleDC(IntPtr.Zero);
        SelectObject(_memDc, _dib);
        SetStretchBltMode(_memDc, HALFTONE);
        SetBrushOrgEx(_memDc, 0, 0, IntPtr.Zero);   // obrigatório depois de HALFTONE
        _pixels = new byte[w * h * 4];
        // Bgr32: o GDI deixa o byte de alfa em 0, que em Bgra32 seria tudo transparente.
        Bitmap = new WriteableBitmap(w, h, 96, 96, PixelFormats.Bgr32, null);
        (_w, _h, _lastHash) = (w, h, 0);
    }

    [StructLayout(LayoutKind.Sequential)]
    struct BitmapInfoHeader
    {
        public int Size, Width, Height;
        public short Planes, BitCount;
        public int Compression, SizeImage, XPelsPerMeter, YPelsPerMeter, ClrUsed, ClrImportant;
    }

    [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr hwnd);
    [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr hwnd, IntPtr dc);
    [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [DllImport("gdi32.dll")] static extern IntPtr CreateDIBSection(IntPtr dc, ref BitmapInfoHeader header, uint usage, out IntPtr bits, IntPtr section, uint offset);
    [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr dc, IntPtr obj);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr obj);
    [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr dc);
    [DllImport("gdi32.dll")] static extern int SetStretchBltMode(IntPtr dc, int mode);
    [DllImport("gdi32.dll")] static extern bool SetBrushOrgEx(IntPtr dc, int x, int y, IntPtr previous);
    [DllImport("gdi32.dll")] static extern bool StretchBlt(IntPtr dst, int x, int y, int w, int h, IntPtr src, int sx, int sy, int sw, int sh, uint rop);
    [DllImport("gdi32.dll")] static extern bool GdiFlush();
}
