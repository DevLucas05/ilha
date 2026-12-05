using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Media.Imaging;

namespace Ilha;

/// <summary>
/// Personagem próprio: a animação que você importa (GIF ou PNG; a parada e, se quiser, a do clique). A importação roda
/// uma vez: tira o fundo (a cor do canto que encosta na borda), acha os dois olhos em cada quadro (manchas escuras
/// fechadas dentro do rosto, lado a lado) e põe os olhos numa camada só deles, que a ilha desloca na direção do mouse;
/// o buraco que fica no rosto é pintado com a cor em volta do olho. Fica em %LOCALAPPDATA%\Ilha\personagem: uma tira
/// PNG por animação (em cima o rosto, embaixo os olhos, um quadro ao lado do outro) e um .txt com a duração e onde
/// ficam os olhos em cada quadro.
/// </summary>
static class PetImage
{
    public const string Id = "Proprio";
    const int CellW = (int)(PetLayer.W * 2), CellH = (int)(PetLayer.H * 2);   // 2×: reduz com qualidade na tela
    const int Tolerance = 40;   // diferença por canal que ainda conta como cor do fundo
    const int Dark = 70;        // brilho abaixo disto é escuro (olho)
    const int Halo = 3;         // a borda suavizada do olho vai junto com ele

    /// <summary>A pasta da importação (o teste do Debug troca por uma de teste).</summary>
    internal static string Folder = Path.Combine(App.DataFolder, "personagem");

    /// <summary>Um quadro: rosto, camada dos olhos, duração e o centro dos dois olhos (em pixels do personagem), se achou.</summary>
    public sealed record Frame(BitmapSource Face, BitmapSource Eyes, int Ms, System.Windows.Point[]? EyeAt);

    static readonly Dictionary<string, (DateTime Stamp, Frame[]? Frames)> Loaded = [];

    static PetImage()
    {
        // Rosto laranja num fundo preto, dois olhos pretos com brilho e um bigode preto que sai pela borda do rosto:
        // a silhueta guarda o bigode dentro do rosto (preto como o fundo) e os olhos achados são os dois (o bigode
        // encosta no fundo, então não é olho).
        const int w = 40, h = 30;
        var px = new int[w * h];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                bool face = Math.Pow((x - 20) / 15.0, 2) + Math.Pow((y - 15) / 11.0, 2) <= 1;
                bool eye = (x is >= 12 and < 16 || x is >= 24 and < 28) && y is >= 10 and < 15;
                bool shine = x is 13 or 25 && y == 11, whisker = y == 18 && x is >= 2 and < 12;
                px[y * w + x] = unchecked((int)(!face || whisker || eye && !shine ? 0xFF000000 : shine ? 0xFFFFFFFF : 0xFFE8A030));
            }
        var opaque = Silhouette(px, w, h, px[0]);
        Debug.Assert(opaque[18 * w + 8] && !opaque[18 * w + 2] && !opaque[0]);
        var eyes = FindEyes(px, opaque, w, h);
        Debug.Assert(eyes.Length == 2 && eyes[0].Box == new Rectangle(12, 10, 4, 5) && eyes[1].Box == new Rectangle(24, 10, 4, 5));
    }

    /// <summary>Já importou (a animação parada existe).</summary>
    public static bool Exists => File.Exists(Path.Combine(Folder, "parado.txt"));

    /// <summary>
    /// Importa as animações (leva uns segundos com GIF grande: chame fora da tela) e troca a importação anterior.
    /// Devolve quantos quadros ficaram e em quantos achou os olhos.
    /// </summary>
    public static (int Frames, int WithEyes) Import(string still, string? click)
    {
        var files = click == null ? new[] { ("parado", still) } : [("parado", still), ("clique", click)];
        // 1ª passada: a cor do fundo (canto do primeiro quadro) e o retângulo que o personagem ocupa em todos os quadros.
        int background = 0;
        bool first = true;
        var box = Rectangle.Empty;
        foreach (var (_, file) in files)
            EachFrame(file, (px, w, h, _) =>
            {
                if (first) (background, first) = (px[0], false);
                var b = Bounds(px, w, h, background);
                if (!b.IsEmpty) box = box.IsEmpty ? b : Rectangle.Union(box, b);
            });
        if (box.IsEmpty) throw new InvalidDataException(L.T("A imagem está vazia (só fundo)"));
        // Cabe na caixa do personagem: embaixo e no meio, sem esticar.
        float scale = Math.Min((float)CellW / box.Width, (float)CellH / box.Height);
        var place = new RectangleF((CellW - box.Width * scale) / 2, CellH - box.Height * scale, box.Width * scale, box.Height * scale);

        string temp = Folder + ".novo";
        if (Directory.Exists(temp)) Directory.Delete(temp, true);
        Directory.CreateDirectory(temp);
        int total = 0, withEyes = 0;
        foreach (var (name, file) in files)
        {
            var cells = new List<(Bitmap Face, Bitmap Eyes)>();
            var lines = new List<string>();
            EachFrame(file, (px, w, _, ms) =>
            {
                int cw = box.Width, ch = box.Height;
                var crop = new int[cw * ch];
                for (int y = 0; y < ch; y++) Array.Copy(px, (box.Y + y) * w + box.X, crop, y * cw, cw);
                var opaque = Silhouette(crop, cw, ch, background);
                var face = new int[crop.Length];
                var eyeLayer = new int[crop.Length];
                for (int i = 0; i < crop.Length; i++) face[i] = opaque[i] ? Opaque(crop[i]) : 0;
                var eyes = FindEyes(crop, opaque, cw, ch);
                foreach (var eye in eyes) Lift(eye, face, eyeLayer, crop, opaque, cw, ch);
                cells.Add((Cell(face, cw, ch, place), Cell(eyeLayer, cw, ch, place)));
                // "duração x1 y1 x2 y2": o centro de cada olho em pixels do personagem (1×); sem olhos, só a duração.
                var line = new List<string> { ms.ToString(CultureInfo.InvariantCulture) };
                foreach (var (_, eyeBox) in eyes)
                {
                    line.Add(((place.X + (eyeBox.X + eyeBox.Width / 2f) * scale) / 2).ToString("0.##", CultureInfo.InvariantCulture));
                    line.Add(((place.Y + (eyeBox.Y + eyeBox.Height / 2f) * scale) / 2).ToString("0.##", CultureInfo.InvariantCulture));
                }
                lines.Add(string.Join(" ", line));
                if (eyes.Length > 0) withEyes++;
            });
            total += cells.Count;
            using (var strip = new Bitmap(CellW * cells.Count, CellH * 2, PixelFormat.Format32bppPArgb))
            {
                using (var g = Graphics.FromImage(strip))
                    for (int i = 0; i < cells.Count; i++)
                    {
                        g.DrawImageUnscaled(cells[i].Face, i * CellW, 0);
                        g.DrawImageUnscaled(cells[i].Eyes, i * CellW, CellH);
                    }
                strip.Save(Path.Combine(temp, name + ".png"), ImageFormat.Png);
            }
            foreach (var (f, e) in cells) { f.Dispose(); e.Dispose(); }
            File.WriteAllLines(Path.Combine(temp, name + ".txt"), lines);
        }
        if (Directory.Exists(Folder)) Directory.Delete(Folder, true);
        Directory.Move(temp, Folder);
        return (total, withEyes);
    }

    /// <summary>Os quadros de uma animação importada ("parado" ou "clique"), ou null se não há (ou não abre).</summary>
    public static Frame[]? Load(string name)
    {
        string png = Path.Combine(Folder, name + ".png"), txt = Path.Combine(Folder, name + ".txt");
        var stamp = File.Exists(txt) ? File.GetLastWriteTimeUtc(txt) : default;
        if (Loaded.TryGetValue(name, out var cached) && cached.Stamp == stamp) return cached.Frames;   // a ilha reaplica a cada ajuste
        Frame[]? frames = null;
        if (stamp != default && File.Exists(png))
            try
            {
                var strip = new BitmapImage();
                strip.BeginInit();
                strip.UriSource = new Uri(png);
                strip.CacheOption = BitmapCacheOption.OnLoad;                   // solta o arquivo (a próxima importação apaga)
                strip.CreateOptions = BitmapCreateOptions.IgnoreImageCache;     // mesmo caminho, imagem nova
                strip.EndInit();
                strip.Freeze();
                frames = File.ReadAllLines(txt).Select((line, i) =>
                {
                    var v = line.Split(' ').Select(s => double.Parse(s, CultureInfo.InvariantCulture)).ToArray();
                    BitmapSource Cut(int row) => (BitmapSource)new CroppedBitmap(strip, new System.Windows.Int32Rect(i * CellW, row * CellH, CellW, CellH)).GetAsFrozen();
                    return new Frame(Cut(0), Cut(1), (int)v[0], v.Length == 5 ? [new(v[1], v[2]), new(v[3], v[4])] : null);
                }).ToArray();
            }
            catch (Exception e) when (e is IOException or FormatException or NotSupportedException or ArgumentException or IndexOutOfRangeException)
            {
                frames = null;   // importação estragada: fica como se não houvesse
            }
        Loaded[name] = (stamp, frames);
        return frames;
    }

    /// <summary>Cada quadro já montado (GIF com quadros parciais vem inteiro), em ARGB, com a duração como os navegadores.</summary>
    static void EachFrame(string file, Action<int[], int, int, int> each)
    {
        using var image = (Bitmap)Image.FromFile(file);
        int count = image.FrameDimensionsList.Contains(FrameDimension.Time.Guid) ? image.GetFrameCount(FrameDimension.Time) : 1;
        byte[]? delays = image.PropertyIdList.Contains(0x5100) ? image.GetPropertyItem(0x5100)?.Value : null;   // centésimos, 4 bytes cada
        var px = new int[image.Width * image.Height];
        for (int i = 0; i < count; i++)
        {
            if (count > 1) image.SelectActiveFrame(FrameDimension.Time, i);
            var data = image.LockBits(new Rectangle(0, 0, image.Width, image.Height), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            Marshal.Copy(data.Scan0, px, 0, px.Length);   // 32 bits por pixel: sem sobra no fim da linha
            image.UnlockBits(data);
            int ms = delays != null && delays.Length >= (i + 1) * 4 ? BitConverter.ToInt32(delays, i * 4) * 10 : 100;
            each(px, image.Width, image.Height, ms <= 10 ? 100 : ms);   // 0 a 10 ms: os navegadores mostram por 100
        }
    }

    static bool IsBackground(int p, int background)
    {
        if ((uint)p >> 24 < 128) return true;
        if ((uint)background >> 24 < 128) return false;   // fundo transparente: só o transparente é fundo
        return Math.Abs((p >> 16 & 255) - (background >> 16 & 255)) <= Tolerance && Math.Abs((p >> 8 & 255) - (background >> 8 & 255)) <= Tolerance
            && Math.Abs((p & 255) - (background & 255)) <= Tolerance;
    }

    static bool IsDark(int p) => (uint)p >> 24 >= 128 && ((p >> 16 & 255) * 299 + (p >> 8 & 255) * 587 + (p & 255) * 114) / 1000 < Dark;

    static int Opaque(int p) => p | unchecked((int)0xFF000000);

    static Rectangle Bounds(int[] px, int w, int h, int background)
    {
        int x0 = w, y0 = h, x1 = -1, y1 = -1;
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
                if (!IsBackground(px[y * w + x], background))
                {
                    if (x < x0) x0 = x;
                    if (x > x1) x1 = x;
                    if (y < y0) y0 = y;
                    y1 = y;
                }
        return x1 < 0 ? Rectangle.Empty : Rectangle.FromLTRB(x0, y0, x1 + 1, y1 + 1);
    }

    /// <summary>
    /// O personagem: tudo menos o fundo que encosta na borda (o preto do olho, cercado pelo rosto, fica). Um traço da cor
    /// do fundo que entra no personagem (bigode preto num fundo preto) sai junto; fechar a silhueta (crescer e encolher)
    /// devolve o que é mais fino que o raio e está entre partes do personagem.
    /// </summary>
    static bool[] Silhouette(int[] px, int w, int h, int background)
    {
        var outside = new bool[w * h];
        var stack = new Stack<int>();
        void Visit(int i)
        {
            if (outside[i] || !IsBackground(px[i], background)) return;
            outside[i] = true;
            stack.Push(i);
        }
        for (int x = 0; x < w; x++) { Visit(x); Visit((h - 1) * w + x); }
        for (int y = 0; y < h; y++) { Visit(y * w); Visit(y * w + w - 1); }
        while (stack.Count > 0)
        {
            int i = stack.Pop(), x = i % w;
            if (x > 0) Visit(i - 1);
            if (x < w - 1) Visit(i + 1);
            if (i >= w) Visit(i - w);
            if (i + w < w * h) Visit(i + w);
        }
        var inside = Array.ConvertAll(outside, o => !o);
        int r = Math.Max(1, (int)Math.Round(Math.Max(w, h) * 0.012));
        return Grow(Grow(inside, w, h, r, shrink: false), w, h, r, shrink: true);
    }

    /// <summary>
    /// Os dois olhos: manchas escuras que não encostam no fundo, cheias (o brilho de dentro conta), de tamanho parecido,
    /// na mesma altura e lado a lado; o par maior ganha. Quadro sem isso (piscando, de olho fechado) volta vazio.
    /// </summary>
    static (List<int> Pixels, Rectangle Box)[] FindEyes(int[] px, bool[] opaque, int w, int h)
    {
        var seen = new bool[w * h];
        var spots = new List<(List<int> Pixels, Rectangle Box)>();
        long min = Math.Max(4, (long)w * h / 2000), max = (long)w * h / 20;
        var stack = new Stack<int>();
        for (int start = 0; start < w * h; start++)
        {
            if (seen[start] || !opaque[start] || !IsDark(px[start])) continue;
            var pixels = new List<int>();
            bool touches = false;
            int x0 = w, y0 = h, x1 = 0, y1 = 0;
            seen[start] = true;
            stack.Push(start);
            while (stack.Count > 0)
            {
                int i = stack.Pop(), x = i % w, y = i / w;
                pixels.Add(i);
                x0 = Math.Min(x0, x); x1 = Math.Max(x1, x); y0 = Math.Min(y0, y); y1 = Math.Max(y1, y);
                foreach (int n in (ReadOnlySpan<int>)[x > 0 ? i - 1 : -1, x < w - 1 ? i + 1 : -1, y > 0 ? i - w : -1, y < h - 1 ? i + w : -1])
                {
                    if (n < 0 || !opaque[n]) { touches = true; continue; }
                    if (seen[n] || !IsDark(px[n])) continue;
                    seen[n] = true;
                    stack.Push(n);
                }
            }
            var box = Rectangle.FromLTRB(x0, y0, x1 + 1, y1 + 1);
            if (touches || pixels.Count > max) continue;
            var filled = WithHoles(pixels, box, w);
            if (filled.Count >= min && filled.Count <= max && filled.Count >= 0.55 * box.Width * box.Height) spots.Add((filled, box));
        }
        (List<int> Pixels, Rectangle Box)[] best = [];
        long bestArea = 0;
        for (int a = 0; a < spots.Count; a++)
            for (int b = a + 1; b < spots.Count; b++)
            {
                var (p, q) = spots[a].Box.X < spots[b].Box.X ? (spots[a], spots[b]) : (spots[b], spots[a]);
                long area = p.Pixels.Count + q.Pixels.Count;
                bool alike = Math.Max(p.Pixels.Count, q.Pixels.Count) <= 2 * Math.Min(p.Pixels.Count, q.Pixels.Count);
                bool level = Math.Abs(p.Box.Y + p.Box.Height / 2.0 - (q.Box.Y + q.Box.Height / 2.0)) <= 0.75 * Math.Max(p.Box.Height, q.Box.Height);
                if (alike && level && p.Box.Right <= q.Box.X && area > bestArea) (best, bestArea) = ([p, q], area);
            }
        return best;
    }

    /// <summary>A mancha mais os buracos dela (o brilho branco dentro do olho).</summary>
    static List<int> WithHoles(List<int> pixels, Rectangle box, int w)
    {
        int lw = box.Width + 2, lh = box.Height + 2;
        var state = new byte[lw * lh];   // 1 = mancha, 2 = fora
        foreach (int i in pixels) state[(i / w - box.Y + 1) * lw + i % w - box.X + 1] = 1;
        var stack = new Stack<int>();
        stack.Push(0);
        state[0] = 2;
        while (stack.Count > 0)
        {
            int k = stack.Pop(), x = k % lw;
            foreach (int n in (ReadOnlySpan<int>)[x > 0 ? k - 1 : -1, x < lw - 1 ? k + 1 : -1, k - lw, k + lw])
                if (n >= 0 && n < state.Length && state[n] == 0) { state[n] = 2; stack.Push(n); }
        }
        var filled = new List<int>();
        for (int k = 0; k < state.Length; k++)
            if (state[k] != 2) filled.Add((k / lw - 1 + box.Y) * w + k % lw - 1 + box.X);
        return filled;
    }

    /// <summary>Tira o olho do rosto (com a borda suavizada) para a camada dos olhos e pinta o lugar com a cor em volta.</summary>
    static void Lift((List<int> Pixels, Rectangle Box) eye, int[] face, int[] eyeLayer, int[] crop, bool[] opaque, int w, int h)
    {
        int ring = Halo + 4;
        var area = Rectangle.Intersect(Rectangle.Inflate(eye.Box, ring + 1, ring + 1), new Rectangle(0, 0, w, h));
        var mask = new bool[area.Width * area.Height];
        foreach (int i in eye.Pixels) mask[(i / w - area.Y) * area.Width + i % w - area.X] = true;
        var near = Grow(mask, area.Width, area.Height, Halo, shrink: false);
        var around = Grow(mask, area.Width, area.Height, ring, shrink: false);
        long r = 0, g = 0, b = 0, n = 0;
        for (int k = 0; k < mask.Length; k++)
        {
            int i = (k / area.Width + area.Y) * w + k % area.Width + area.X;
            if (!around[k] || near[k] || !opaque[i] || IsDark(crop[i])) continue;
            r += crop[i] >> 16 & 255; g += crop[i] >> 8 & 255; b += crop[i] & 255; n++;
        }
        if (n == 0) return;   // sem rosto em volta: deixa o olho onde está
        int fill = unchecked((int)0xFF000000) | (int)(r / n) << 16 | (int)(g / n) << 8 | (int)(b / n);
        for (int k = 0; k < mask.Length; k++)
        {
            int i = (k / area.Width + area.Y) * w + k % area.Width + area.X;
            if (!near[k] || !opaque[i]) continue;
            eyeLayer[i] = face[i];
            face[i] = fill;
        }
    }

    /// <summary>Cresce (algum vizinho no quadrado de raio r) ou encolhe (todos; fora da imagem conta como sim), linhas e depois colunas.</summary>
    static bool[] Grow(bool[] mask, int w, int h, int r, bool shrink)
    {
        var rows = new bool[mask.Length];
        var result = new bool[mask.Length];
        Pass(mask, rows, w, h, r, shrink, horizontal: true);
        Pass(rows, result, w, h, r, shrink, horizontal: false);
        return result;
    }

    static void Pass(bool[] from, bool[] to, int w, int h, int r, bool shrink, bool horizontal)
    {
        int lines = horizontal ? h : w, length = horizontal ? w : h;
        var sum = new int[length + 1];
        for (int line = 0; line < lines; line++)
        {
            int At(int k) => horizontal ? line * w + k : k * w + line;
            for (int k = 0; k < length; k++) sum[k + 1] = sum[k] + (from[At(k)] ? 1 : 0);
            for (int k = 0; k < length; k++)
            {
                int lo = Math.Max(0, k - r), hi = Math.Min(length - 1, k + r), count = sum[hi + 1] - sum[lo];
                to[At(k)] = shrink ? count == hi - lo + 1 : count > 0;
            }
        }
    }

    /// <summary>Uma camada reduzida para a caixa do personagem (2×). Alfa só 0 ou 255: os pixels já valem como pré-multiplicados.</summary>
    static Bitmap Cell(int[] layer, int w, int h, RectangleF place)
    {
        using var full = new Bitmap(w, h, PixelFormat.Format32bppPArgb);
        var data = full.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.WriteOnly, PixelFormat.Format32bppPArgb);
        Marshal.Copy(layer, 0, data.Scan0, layer.Length);
        full.UnlockBits(data);
        var cell = new Bitmap(CellW, CellH, PixelFormat.Format32bppPArgb);
        using var g = Graphics.FromImage(cell);
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.CompositingQuality = CompositingQuality.HighQuality;
        using var wrap = new ImageAttributes();
        wrap.SetWrapMode(WrapMode.TileFlipXY);   // sem a borda escura que o bicúbico puxa de fora da imagem
        g.DrawImage(full, [new PointF(place.Left, place.Top), new PointF(place.Right, place.Top), new PointF(place.Left, place.Bottom)],
            new RectangleF(0, 0, w, h), GraphicsUnit.Pixel, wrap);
        return cell;
    }
}
