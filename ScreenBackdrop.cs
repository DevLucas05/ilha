using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Ilha;

/// <summary>
/// Copia, em 1/4 da resolução, a área da tela atrás da janela: o fundo do vidro. A janela precisa estar fora das
/// capturas (WDA_EXCLUDEFROMCAPTURE), senão ela copiaria a si mesma.
/// A cópia roda numa thread própria: cada uma espera ~7 ms pelo compositor do Windows (DWM), qualquer que seja o
/// tamanho, e na thread da interface isso travava a ilha. Ritmo: 10 por segundo com a tela mudando (cada imagem nova é
/// um quadro da janela inteira; o desfoque esconde o resto), 30 com a janela sendo arrastada, 5 logo depois de parar e
/// 1 por segundo com ela parada; Wake() copia na hora (outra janela na frente).
/// </summary>
sealed class ScreenBackdrop
{
    public const int Scale = 4;          // barato, e o desfoque esconde a perda de resolução
    const int HALFTONE = 4;              // média dos pixels ao reduzir, em vez de pular pixels

    // Imagem e onde ela foi copiada (X, Y: pixels da tela a partir do canto da janela).
    sealed class Frame { public byte[] Pixels = []; public int W, H, X, Y; }

    readonly IntPtr _hwnd;
    readonly Action _changed;
    readonly AutoResetEvent _wake = new(false);
    readonly object _swap = new();
    (int X, int Y, int W, int H) _area;   // o que copiar, relativo à janela; W = 0: a janela inteira (sob _swap)
    Frame _back = new(), _ready = new(), _front = new();   // _back e o GDI: só a thread da cópia; _front: só a da UI
    bool _hasFrame;
    volatile bool _active;

    // GDI da thread da cópia
    IntPtr _memDc, _dib, _bits;
    int _w, _h, _lastHash;

    public WriteableBitmap? Bitmap { get; private set; }

    /// <param name="changed">Chamado na thread da cópia quando chega uma imagem diferente (Present a publica).</param>
    public ScreenBackdrop(IntPtr hwnd, Action changed)
    {
        (_hwnd, _changed) = (hwnd, changed);
        new Thread(Loop) { IsBackground = true, Name = "Ilha vidro" }.Start();
    }

    /// <summary>Copiar ou não (vidro na tela). Desligada, a thread dorme até religar.</summary>
    public bool Active
    {
        set { if (_active == value) return; _active = value; if (value) _wake.Set(); }
    }

    /// <summary>Copia agora, sem esperar o próximo passo do ritmo.</summary>
    public void Wake() => _wake.Set();

    /// <summary>
    /// Copia só esta área (pixels da tela, relativa ao canto da janela): a de trás da ilha, com folga para o desfoque.
    /// O CPU de cada cópia é proporcional à área (0,94 ms a janela inteira, 0,05 ms a compacta).
    /// </summary>
    public void SetArea(int x, int y, int w, int h)
    {
        lock (_swap) _area = (x, y, w, h);
        _wake.Set();
    }

    /// <summary>Onde a imagem publicada foi copiada (pixels da tela a partir do canto da janela).</summary>
    public (int X, int Y) Origin => (_front.X, _front.Y);

    void Loop()
    {
        int unchanged = 0;
        bool moved = false;
        var last = Native.WindowRect(_hwnd);
        while (true)
        {
            int wait = !_active ? Timeout.Infinite : moved ? 33 : unchanged == 0 ? 100 : unchanged < 10 ? 200 : 1000;
            _wake.WaitOne(wait);
            if (!_active) continue;
            var r = Native.WindowRect(_hwnd);
            moved = r.Left != last.Left || r.Top != last.Top || r.Right != last.Right;   // arrastando: o fundo acompanha a 30 por segundo
            last = r;
            (int X, int Y, int W, int H) a;
            lock (_swap) a = _area;
            if (a.W <= 0) a = (0, 0, r.Right - r.Left, r.Bottom - r.Top);
            if (Capture(r.Left + a.X, r.Top + a.Y, a.W, a.H, a.X, a.Y)) { unchanged = 0; _changed(); }
            else unchanged++;
        }
    }

    // Copia a área (pixels físicos da tela) para _ready. false se nada mudou desde a última cópia.
    bool Capture(int x, int y, int width, int height, int originX, int originY)
    {
        int w = Math.Max(1, width / Scale), h = Math.Max(1, height / Scale);
        if (w != _w || h != _h) Allocate(w, h);
        var screen = Native.GetDC(IntPtr.Zero);
        try { StretchBlt(_memDc, 0, 0, w, h, screen, x, y, width, height, Native.SRCCOPY); }
        finally { Native.ReleaseDC(IntPtr.Zero, screen); }
        GdiFlush();
        if (_back.Pixels.Length != w * h * 4) _back.Pixels = new byte[w * h * 4];
        (_back.W, _back.H, _back.X, _back.Y) = (w, h, originX, originY);
        Marshal.Copy(_bits, _back.Pixels, 0, _back.Pixels.Length);
        // Fundo parado (o caso comum no topo da tela): não redesenha a janela transparente à toa.
        var hash = new HashCode();
        hash.AddBytes(_back.Pixels);
        hash.Add(originX);
        hash.Add(originY);
        int now = hash.ToHashCode();
        if (now == _lastHash) return false;
        _lastHash = now;
        lock (_swap) { (_back, _ready) = (_ready, _back); _hasFrame = true; }
        return true;
    }

    /// <summary>Na thread da UI: publica a última imagem no Bitmap. false se não chegou nenhuma nova.</summary>
    public bool Present()
    {
        lock (_swap)
        {
            if (!_hasFrame) return false;
            (_ready, _front) = (_front, _ready);
            _hasFrame = false;
        }
        if (Bitmap == null || Bitmap.PixelWidth != _front.W || Bitmap.PixelHeight != _front.H)
            // Bgr32: o GDI deixa o byte de alfa em 0, que em Bgra32 seria tudo transparente.
            Bitmap = new WriteableBitmap(_front.W, _front.H, 96, 96, PixelFormats.Bgr32, null);
        Bitmap.WritePixels(new Int32Rect(0, 0, _front.W, _front.H), _front.Pixels, _front.W * 4, 0);
        return true;
    }

    /// <summary>Brilho médio (0 = preto, 1 = branco) de um retângulo da imagem publicada, em pixels da cópia.</summary>
    public double Luminance(int x, int y, int w, int h) => Luminance(_front.Pixels, _front.W, _front.H, x, y, w, h);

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
        if (_memDc != IntPtr.Zero) { Native.DeleteDC(_memDc); Native.DeleteObject(_dib); }
        var header = new BitmapInfoHeader { Size = 40, Width = w, Height = -h, Planes = 1, BitCount = 32 };   // -h: de cima para baixo
        _dib = CreateDIBSection(IntPtr.Zero, ref header, 0, out _bits, IntPtr.Zero, 0);
        _memDc = Native.CreateCompatibleDC(IntPtr.Zero);
        Native.SelectObject(_memDc, _dib);
        SetStretchBltMode(_memDc, HALFTONE);
        SetBrushOrgEx(_memDc, 0, 0, IntPtr.Zero);   // obrigatório depois de HALFTONE
        (_w, _h, _lastHash) = (w, h, 0);
    }

    [StructLayout(LayoutKind.Sequential)]
    struct BitmapInfoHeader
    {
        public int Size, Width, Height;
        public short Planes, BitCount;
        public int Compression, SizeImage, XPelsPerMeter, YPelsPerMeter, ClrUsed, ClrImportant;
    }

    [DllImport("gdi32.dll")] static extern IntPtr CreateDIBSection(IntPtr dc, ref BitmapInfoHeader header, uint usage, out IntPtr bits, IntPtr section, uint offset);
    [DllImport("gdi32.dll")] static extern int SetStretchBltMode(IntPtr dc, int mode);
    [DllImport("gdi32.dll")] static extern bool SetBrushOrgEx(IntPtr dc, int x, int y, IntPtr previous);
    [DllImport("gdi32.dll")] static extern bool StretchBlt(IntPtr dst, int x, int y, int w, int h, IntPtr src, int sx, int sy, int sw, int sh, uint rop);
    [DllImport("gdi32.dll")] static extern bool GdiFlush();
}
