using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Windows.Media;
using Windows.Media.Core;
using Windows.Media.Playback;
using Windows.Storage;
using System.Runtime.InteropServices.WindowsRuntime;
using Windows.Storage.Streams;

namespace Ilha;

/// <summary>
/// Aba "Player", o player próprio da ilha, como no Atoll: sites de música numa janela (PlayerWindow) e músicas do
/// computador no player do Windows (MediaPlayer). Os dois entram no controle de mídia do Windows como qualquer
/// player, então capa, barra, pausa e próxima ficam na aba Início (MusicModule); aqui só se escolhe o que tocar.
/// </summary>
sealed class PlayerModule : IIslandModule
{
    const string AudioFilter = "*.mp3;*.m4a;*.aac;*.flac;*.wav;*.wma;*.ogg;*.opus";

    readonly Dispatcher _ui = Dispatcher.CurrentDispatcher;
    readonly TextBlock _status = Ui.Label(12, Ui.Dim);
    readonly Button _stop;
    MediaPlayer? _player;   // só existe tocando: parado, nenhuma sessão a mais no controle de mídia do Windows
    MediaPlaybackList? _list;

    public FrameworkElement CompactView { get; } = new Grid();
    public FrameworkElement ExpandedView { get; }
    public int Priority => 0;
    public string Page => "Player";
    public string PageGlyph => "";   // nota musical
    public event Action? Changed;

    public PlayerModule()
    {
        // Sites: abrem na janela do player (PlayerWindow), com login guardado.
        var sitesTitle = Ui.Label(12, Ui.Dim);
        sitesTitle.Text = L.T("Sites de música");
        var sites = new WrapPanel { Margin = new Thickness(0, 4, 0, 8) };
        foreach (var (name, url) in new[] { ("YouTube Music", "https://music.youtube.com/"), ("Spotify", "https://open.spotify.com/"), ("Deezer", "https://www.deezer.com/") })
        {
            var site = Action(name, () => PlayerWindow.Open(url));
            site.ToolTip = L.T("Abre numa janela; minimizar continua tocando, fechar para");
            sites.Children.Add(site);
        }
        var title = Ui.Label(12, Ui.Dim);
        title.Text = L.T("Músicas do computador");
        var open = Action(L.T("Abrir músicas…"), Pick);
        _stop = Action(L.T("Parar"), Stop);
        _status.TextWrapping = TextWrapping.Wrap;
        _status.TextTrimming = TextTrimming.None;
        ExpandedView = new StackPanel
        {
            Margin = new Thickness(0, 0, 0, 8),
            Children = { sitesTitle, sites, title, new WrapPanel { Margin = new Thickness(0, 4, 0, 2), Children = { open, _stop } }, _status },
        };
        Show();
    }

    static Button Action(string text, Action onClick)
    {
        var b = Ui.Button(text, 12, onClick, text: true);
        b.Margin = new Thickness(0, 0, 6, 4);
        return b;
    }

    void Pick()
    {
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = L.T("Abrir músicas…"), Multiselect = true,
            Filter = L.T("Músicas") + "|" + AudioFilter,
            InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyMusic),
        };
        if (dialog.ShowDialog() == true) _ = Play(dialog.FileNames);
    }

    /// <summary>Toca os arquivos em fila, do primeiro ao último. muted: para os testes (nada sai na caixa de som).</summary>
    public async Task Play(IReadOnlyList<string> files, bool muted = false)
    {
        var list = new MediaPlaybackList();
        foreach (var path in files)
        {
            try { list.Items.Add(await Item(path)); }
            catch (Exception) { /* sumiu, sem permissão ou não é áudio: a fila segue sem ele */ }
        }
        if (list.Items.Count == 0) { Say(L.T("Nenhum desses arquivos toca no Windows.")); return; }
        if (_player == null)
        {
            _player = new MediaPlayer { AudioCategory = MediaPlayerAudioCategory.Media };
            _player.CurrentStateChanged += (_, _) => _ui.BeginInvoke(Show);
            _player.MediaFailed += (_, e) => _ui.BeginInvoke(() => Say(L.F("Não deu para tocar: {0}", e.ErrorMessage)));
        }
        _list = list;
        list.CurrentItemChanged += (_, _) => _ui.BeginInvoke(Show);
        _player.IsMuted = muted;
        _player.Source = list;
        _player.Play();
    }

    // Título, artista e capa vão para o controle de mídia do Windows: é de lá que a aba Início lê.
    static async Task<MediaPlaybackItem> Item(string path)
    {
        var file = await StorageFile.GetFileFromPathAsync(path);
        var item = new MediaPlaybackItem(MediaSource.CreateFromStorageFile(file));
        var tags = await file.Properties.GetMusicPropertiesAsync();
        var shown = item.GetDisplayProperties();
        shown.Type = MediaPlaybackType.Music;
        shown.MusicProperties.Title = tags.Title is { Length: > 0 } title ? title : Path.GetFileNameWithoutExtension(path);
        shown.MusicProperties.Artist = tags.Artist ?? "";
        shown.MusicProperties.AlbumTitle = tags.Album ?? "";
        if (Native.EmbeddedCover(path) is { } cover)
        {
            var stream = new InMemoryRandomAccessStream();
            await stream.WriteAsync(cover.AsBuffer());
            stream.Seek(0);
            shown.Thumbnail = RandomAccessStreamReference.CreateFromStream(stream);
        }
        item.ApplyDisplayProperties(shown);
        return item;
    }

    void Stop()
    {
        _player?.Dispose();   // some do controle de mídia do Windows (e da aba Início) junto
        _player = null;
        _list = null;
        Show();
    }

    void Show()
    {
        bool playing = _player != null && _list != null;
        _stop.Visibility = playing ? Visibility.Visible : Visibility.Collapsed;
        if (playing && _list!.CurrentItem is { } item)
        {
            int at = (int)_list.CurrentItemIndex + 1, count = _list.Items.Count;
            string title = item.GetDisplayProperties().MusicProperties.Title;
            _status.Text = count > 1 ? $"{title} · {at}/{count}" : title;
        }
        else _status.Text = L.T("Tocam no player do Windows; capa e controles ficam na aba Início.");
        Changed?.Invoke();
    }

    void Say(string text)
    {
        _status.Text = text;
        Changed?.Invoke();
    }
}
