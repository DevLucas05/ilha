using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Ilha;

/// <summary>Bilhete no vidro: texto livre, salvo sozinho (um arquivo por widget). Clicar no texto pega o teclado.</summary>
sealed class NoteWidget : Grid
{
    readonly TextBox _text = new()
    {
        AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, Background = Brushes.Transparent, BorderThickness = new Thickness(0),
        FontSize = 14, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden,
    };
    readonly DispatcherTimer _save = new() { Interval = TimeSpan.FromSeconds(1) };
    readonly string _file;

    public NoteWidget(string id)
    {
        _file = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Ilha", $"bilhete-{id}.txt");
        _text.Foreground = _text.CaretBrush = Ui.Text;
        System.Windows.Automation.AutomationProperties.SetName(_text, L.T("Bilhete"));
        var hint = new TextBlock { Text = L.T("Escreva aqui…"), Foreground = Ui.Dim, FontSize = 14, IsHitTestVisible = false, TextWrapping = TextWrapping.Wrap };
        try { if (File.Exists(_file)) _text.Text = File.ReadAllText(_file); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Sem ler o bilhete, digitar gravaria por cima do que está lá: fica só leitura até abrir de novo.
            _text.IsReadOnly = true;
            hint.Text = L.T("Não deu para ler este bilhete agora; feche e abra o widget de novo.");
        }
        hint.Visibility = _text.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        // Salva um segundo depois da última tecla: nada se perde, e o disco não é gravado a cada letra.
        _text.TextChanged += (_, _) =>
        {
            hint.Visibility = _text.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            _save.Stop();
            _save.Start();
        };
        _save.Tick += (_, _) => { _save.Stop(); Save(); };
        // Fechando antes do segundo de espera grava o que faltava. Sair do app e encerrar a sessão não descarregam o
        // widget (sem Unloaded), por isso também ouve Exit e SessionEnding enquanto está aberto.
        void Flush(object? sender, EventArgs e) { if (!_save.IsEnabled) return; _save.Stop(); Save(); }
        Application.Current.Exit += Flush;
        Application.Current.SessionEnding += Flush;
        Unloaded += (s, e) => { Flush(s, e); Application.Current.Exit -= Flush; Application.Current.SessionEnding -= Flush; };
        Children.Add(hint);
        Children.Add(_text);
    }

    void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_file)!);
            File.WriteAllText(_file, _text.Text);
        }
        catch (IOException) { /* tenta de novo na próxima tecla */ }
    }
}

/// <summary>
/// Fotos da pasta Imagens, trocando a cada 10 s com um esmaecer.
/// "Neste dia": fotos deste mesmo dia em anos anteriores vêm primeiro, com o ano na legenda (data do arquivo).
/// </summary>
sealed class PhotoWidget : Grid
{
    static readonly string[] Extensions = [".jpg", ".jpeg", ".png", ".bmp", ".gif", ".webp"];
    readonly Image _image = new() { Stretch = Stretch.UniformToFill };
    readonly TextBlock _caption = new() { FontSize = 11 };
    readonly DispatcherTimer _next = new() { Interval = TimeSpan.FromSeconds(10) };
    List<(string Path, DateTime Taken)> _photos = [];
    int _index;

    static PhotoWidget() =>
        Debug.Assert(Order([("a", new DateTime(2020, 1, 5)), ("b", new DateTime(2023, 12, 3))], new DateTime(2026, 12, 3))[0].Path == "b");

    public PhotoWidget()
    {
        ClipToBounds = true;
        _caption.Foreground = Ui.Text;
        System.Windows.Automation.AutomationProperties.SetName(_image, L.T("Foto"));
        Children.Add(new Border { CornerRadius = new CornerRadius(8), ClipToBounds = true, Child = _image });
        Children.Add(new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(0x99, 0, 0, 0)), VerticalAlignment = VerticalAlignment.Bottom,
            Padding = new Thickness(6, 2, 6, 2), Child = _caption,
        });
        _caption.Text = L.T("Procurando fotos…");
        string dir = Environment.GetFolderPath(Environment.SpecialFolder.MyPictures);
        _next.Tick += (_, _) => Show(_index + 1);
        Widgets.Run(this, _next, () => _photos.Count > 1);
        bool closed = false;
        Unloaded += (_, _) => closed = true;
        // A pasta pode ser grande: varre fora da tela (até 3000 fotos).
        Task.Run(() => Scan(dir)).ContinueWith(t => Dispatcher.BeginInvoke(() =>
        {
            if (closed) return;   // fechado durante a varredura: não liga nada
            _photos = Order(t.Result, DateTime.Today);
            if (_photos.Count == 0) { _caption.Text = L.F("Nenhuma foto em {0}", Path.GetFileName(dir)); return; }
            Show(0);
            _next.IsEnabled = !Widgets.Paused && _photos.Count > 1;
        }));
    }

    static List<(string, DateTime)> Scan(string dir)
    {
        try
        {
            return Directory.EnumerateFiles(dir, "*.*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true })
                .Where(f => Extensions.Contains(Path.GetExtension(f), StringComparer.OrdinalIgnoreCase))
                .Take(3000)
                .Select(f => (f, File.GetLastWriteTime(f)))
                .ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return []; }
    }

    static bool OnThisDay(DateTime taken, DateTime today) => taken.Month == today.Month && taken.Day == today.Day && taken.Year < today.Year;

    // Neste dia (mesmo dia e mês, ano anterior) primeiro, do mais novo; o resto embaralhado.
    static List<(string Path, DateTime Taken)> Order(List<(string Path, DateTime Taken)> photos, DateTime today) =>
        photos.Where(p => OnThisDay(p.Taken, today)).OrderByDescending(p => p.Taken)
            .Concat(photos.Where(p => !OnThisDay(p.Taken, today)).OrderBy(_ => Random.Shared.Next()))
            .ToList();

    void Show(int index)
    {
        while (_photos.Count > 0)
        {
            _index = index % _photos.Count;
            var (path, taken) = _photos[_index];
            try
            {
                var bitmap = new BitmapImage();
                bitmap.BeginInit();
                bitmap.UriSource = new Uri(path);
                bitmap.DecodePixelWidth = 400;   // miniatura: não carrega a foto de 20 MB inteira
                bitmap.CacheOption = BitmapCacheOption.OnLoad;
                bitmap.EndInit();
                bitmap.Freeze();
                _image.Source = bitmap;
                _image.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(Ui.Motion ? 500 : 0)));
                _caption.Text = OnThisDay(taken, DateTime.Today) ? L.F("Neste dia, {0}", taken.Year)
                    : taken.ToString(L.T("d 'de' MMMM 'de' yyyy"), L.Culture);
                return;
            }
            catch (Exception ex) when (ex is NotSupportedException or IOException or UriFormatException or ArgumentException or FileFormatException)
            {
                _photos.RemoveAt(_index);   // arquivo que o Windows não sabe abrir: sai da fila e tenta o próximo
            }
        }
        _caption.Text = L.T("Nenhuma foto que dê para abrir");
    }
}

/// <summary>Clima de agora (o mesmo da aba Clima, sem consultar de novo): temperatura, condição e cidade.</summary>
sealed class WeatherWidget : StackPanel
{
    readonly TextBlock _temp = new() { FontSize = 40, FontWeight = FontWeights.Light, HorizontalAlignment = HorizontalAlignment.Center };
    readonly TextBlock _condition = new() { FontSize = 13, HorizontalAlignment = HorizontalAlignment.Center };
    readonly TextBlock _place = new() { FontSize = 11, HorizontalAlignment = HorizontalAlignment.Center };

    public WeatherWidget()
    {
        VerticalAlignment = VerticalAlignment.Center;
        _place.Foreground = Ui.Dim;
        Children.Add(_temp);
        Children.Add(_condition);
        Children.Add(new Viewbox { Child = _place, StretchDirection = StretchDirection.DownOnly });
        WeatherModule.Updated += Show;
        Unloaded += (_, _) => WeatherModule.Updated -= Show;   // fechado, não fica preso ao evento estático
        Show();
    }

    void Show()
    {
        if (WeatherModule.Last is not { } w) { _temp.Text = "—"; _condition.Text = L.T("Escolha a cidade na aba Clima"); return; }
        (_temp.Text, _condition.Text, _place.Text) = w;
    }
}
