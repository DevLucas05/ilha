using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using Windows.Media;
using Windows.Media.Playback;
using Windows.Storage.Streams;

namespace Ilha;

/// <summary>
/// Player de sites de música (aba Player) numa janela com WebView2, o Edge que vem no Windows. O WebView2 não desenha
/// dentro da ilha (janela transparente), por isso é uma janela à parte. O login nos sites fica em
/// %LOCALAPPDATA%\Ilha\player. Minimizar continua tocando; fechar para.
/// O WebView2 não entra sozinho no controle de mídia do Windows (o Edge e o Chrome entram), então a janela faz a ponte:
/// um script lê o mediaSession da página (título, artista, capa, tocando) e guarda os botões do site; a janela publica
/// isso no controle de mídia e devolve play, pausa, próxima, anterior e posição. Assim o site aparece na aba Início.
/// </summary>
sealed class PlayerWindow : Window
{
    static readonly string DataFolder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Ilha", "player");
    static PlayerWindow? _current;   // uma janela só: outro site troca o da janela aberta

    // Roda em cada página antes do site. Só na página principal; mensagens da página são só texto para mostrar.
    // ponytail: a página manda o estado a cada 1 s; eventos de play/pause no script se a pausa demorar a aparecer na ilha
    const string Bridge = """
        (() => {
          if (window !== window.top || !navigator.mediaSession) return;
          const session = navigator.mediaSession, handlers = {}, set = session.setActionHandler.bind(session);
          session.setActionHandler = (action, handler) => { handlers[action] = handler; set(action, handler); };
          const media = () => [...document.querySelectorAll('video,audio')].sort((a, b) => a.paused - b.paused)[0];
          setInterval(() => {
            const m = session.metadata, el = media(), art = m?.artwork?.length ? m.artwork[m.artwork.length - 1].src : '';
            const state = session.playbackState !== 'none' ? session.playbackState : el ? (el.paused ? 'paused' : 'playing') : 'none';
            chrome.webview.postMessage({ title: m?.title || '', artist: m?.artist || '', album: m?.album || '', art, state,
              position: el?.currentTime || 0, duration: isFinite(el?.duration) ? el.duration : 0,
              next: !!handlers.nexttrack, previous: !!handlers.previoustrack });
          }, 1000);
          chrome.webview.addEventListener('message', e => {
            const [action, value] = String(e.data).split(':'), el = media();
            if (handlers[action]) handlers[action]({ action, seekTime: Number(value) });
            else if (action === 'play') el?.play();
            else if (action === 'pause') el?.pause();
            else if (action === 'seekto' && el) el.currentTime = Number(value);
          });
        })();
        """;

    readonly WebView2 _web = new();
    readonly Task _ready;
    readonly MediaPlayer _controls = new();   // sem som: só a entrada no controle de mídia do Windows
    string _art = "";

    public static void Open(string url)
    {
        if (_current == null)
        {
            _current = new PlayerWindow(DataFolder, null);
            _current.Closed += (_, _) => _current = null;
            _current.Show();
        }
        _ = _current.Go(url);
        if (_current.WindowState == WindowState.Minimized) _current.WindowState = WindowState.Normal;
        _current.Activate();
    }

    PlayerWindow(string dataFolder, string? browserArguments)
    {
        Title = L.T("Ilha — player");
        Width = 1100;
        Height = 720;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Content = _web;
        _controls.CommandManager.IsEnabled = false;   // os botões vão para o site, não para este MediaPlayer
        var smtc = _controls.SystemMediaTransportControls;
        smtc.IsEnabled = smtc.IsPlayEnabled = smtc.IsPauseEnabled = true;
        smtc.DisplayUpdater.Type = MediaPlaybackType.Music;   // antes disso o Windows recusa ler o MusicProperties
        smtc.ButtonPressed += (_, e) => Dispatcher.BeginInvoke(() => Send(e.Button switch
        {
            SystemMediaTransportControlsButton.Play => "play",
            SystemMediaTransportControlsButton.Pause => "pause",
            SystemMediaTransportControlsButton.Next => "nexttrack",
            SystemMediaTransportControlsButton.Previous => "previoustrack",
            _ => "",
        }));
        smtc.PlaybackPositionChangeRequested += (_, e) => Dispatcher.BeginInvoke(() => Send("seekto:" + e.RequestedPlaybackPosition.TotalSeconds));
        _ready = Init(dataFolder, browserArguments);
        Closed += (_, _) => { _web.Dispose(); _controls.Dispose(); };   // fecha o WebView2 (a música para) e sai do controle de mídia
    }

    async Task Init(string dataFolder, string? browserArguments)
    {
        try
        {
            var options = new CoreWebView2EnvironmentOptions { AdditionalBrowserArguments = browserArguments };
            await _web.EnsureCoreWebView2Async(await CoreWebView2Environment.CreateAsync(null, dataFolder, options));
        }
        catch (Exception e) when (e is WebView2RuntimeNotFoundException or System.Runtime.InteropServices.COMException)
        {
            Content = new TextBlock { Text = L.F("O WebView2 do Windows não abriu: {0}", e.Message), Margin = new Thickness(20), TextWrapping = TextWrapping.Wrap };
            return;
        }
        var core = _web.CoreWebView2;
        await core.AddScriptToExecuteOnDocumentCreatedAsync(Bridge);   // antes da primeira página
        // O título mostra o site de verdade (o endereço), não só o que a página diz ser: o login é feito aqui.
        void ShowSite() => Title = $"{L.T("Ilha — player")} · {(Uri.TryCreate(core.Source, UriKind.Absolute, out var at) ? at.Host : "")} · {core.DocumentTitle}";
        core.DocumentTitleChanged += (_, _) => ShowSite();
        core.SourceChanged += (_, _) => ShowSite();
        // Janela nova (popup, window.open): abre aqui mesmo, sem uma janela sem barra de endereço; o que não for
        // http(s) não abre.
        core.NewWindowRequested += (_, e) =>
        {
            e.Handled = true;
            if (Uri.TryCreate(e.Uri, UriKind.Absolute, out var target) && target.Scheme is "https" or "http") core.Navigate(target.AbsoluteUri);
        };
        core.WebMessageReceived += (_, e) => Publish(e.WebMessageAsJson);
    }

    async Task Go(string url)
    {
        await _ready;
        _web.CoreWebView2?.Navigate(url);   // null: o WebView2 não abriu (a janela mostra por quê)
    }

    void Send(string action)
    {
        if (action.Length > 0 && _web.CoreWebView2 != null) _web.CoreWebView2.PostWebMessageAsString(action);
    }

    // O que a página mandou vira a entrada do controle de mídia (é de lá que a aba Início lê).
    void Publish(string json)
    {
        // A página é de fora: qualquer site pode mandar qualquer coisa. Errado ou absurdo, é ignorado.
        PageState? page;
        try { page = JsonSerializer.Deserialize<PageState>(json); }
        catch (Exception ex) when (ex is JsonException or NotSupportedException) { return; }
        if (page is null || page.title is null || page.artist is null || page.album is null || page.art is null || page.state is null) return;
        if (!double.IsFinite(page.duration) || !double.IsFinite(page.position)) return;
        page = page with { duration = Math.Clamp(page.duration, 0, 86_400), position = Math.Clamp(page.position, 0, 86_400) };
        var smtc = _controls.SystemMediaTransportControls;
        smtc.PlaybackStatus = page.state switch { "playing" => MediaPlaybackStatus.Playing, "paused" => MediaPlaybackStatus.Paused, _ => MediaPlaybackStatus.Closed };
        smtc.IsNextEnabled = page.next;
        smtc.IsPreviousEnabled = page.previous;
        var shown = smtc.DisplayUpdater;
        if (shown.MusicProperties.Title != page.title || shown.MusicProperties.Artist != page.artist || _art != page.art)
        {
            shown.MusicProperties.Title = page.title;
            shown.MusicProperties.Artist = page.artist;
            shown.MusicProperties.AlbumTitle = page.album;
            _art = page.art;
            shown.Thumbnail = Uri.TryCreate(page.art, UriKind.Absolute, out var art) && art.Scheme is "https" or "http"
                ? RandomAccessStreamReference.CreateFromUri(art) : null;
            shown.Update();
        }
        if (page.duration > 0)
            smtc.UpdateTimelineProperties(new SystemMediaTransportControlsTimelineProperties
            {
                StartTime = TimeSpan.Zero, MinSeekTime = TimeSpan.Zero,
                EndTime = TimeSpan.FromSeconds(page.duration), MaxSeekTime = TimeSpan.FromSeconds(page.duration),
                Position = TimeSpan.FromSeconds(Math.Min(page.position, page.duration)),
            });
    }

    sealed record PageState(string title, string artist, string album, string art, string state, double position, double duration, bool next, bool previous);

#if DEBUG
    /// <summary>
    /// Teste (Ilha.exe --web-probe saida.txt url [args do Edge]): abre o site no mudo, com autoplay liberado e uma pasta
    /// de dados de teste. Depois de carregar anota o título, se toca conteúdo protegido (Widevine, PlayReady) e a sessão
    /// de teste no controle de mídia (título "Teste…"; as do usuário só pela AUMID); se ela existir, pausa por lá e
    /// confere que a página pausou. Fecha o app no fim.
    /// </summary>
    public static void Probe(string output, string url, string extraArguments)
    {
        var window = new PlayerWindow(Path.Combine(Path.GetTempPath(), "ilha-player-teste"), "--autoplay-policy=no-user-gesture-required " + extraArguments);
        window.ShowActivated = false;   // o teste não rouba o foco de quem está usando o PC
        window.Show();
        _ = Run();

        async Task Run()
        {
            var lines = new List<string>();
            try
            {
                await window._ready;
                var core = window._web.CoreWebView2;
                core.IsMuted = true;
                int received = 0;
                string last = "";
                core.WebMessageReceived += (_, e) => { received++; last = e.WebMessageAsJson; };
                var loaded = new TaskCompletionSource();
                core.NavigationCompleted += (_, _) => loaded.TrySetResult();
                core.Navigate(url);
                await loaded.Task;
                await Task.Delay(5000);   // o site monta o player, o áudio começa e a ponte manda o primeiro estado
                await core.ExecuteScriptAsync("""
                    (async () => {
                      const cfg = [{ initDataTypes: ['cenc'], audioCapabilities: [{ contentType: 'audio/mp4; codecs="mp4a.40.2"' }] }];
                      const has = async k => { try { await navigator.requestMediaKeySystemAccess(k, cfg); return true; } catch { return false; } };
                      window.__ilhaDrm = { widevine: await has('com.widevine.alpha'), playready: await has('com.microsoft.playready.recommendation') };
                    })()
                    """);   // ExecuteScriptAsync não espera Promise: a resposta fica numa variável e é lida depois
                await Task.Delay(3000);
                const string MediaState = "JSON.stringify([...document.querySelectorAll('audio,video')].map(m => ({ paused: m.paused, t: Math.round(m.currentTime) })))";
                lines.Add($"título: {core.DocumentTitle}");
                lines.Add($"drm: {await core.ExecuteScriptAsync("JSON.stringify(window.__ilhaDrm ?? 'sem resposta')")}");
                lines.Add($"som: {core.IsDocumentPlayingAudio} · mídias: {await core.ExecuteScriptAsync(MediaState)}");
                var shown = window._controls.SystemMediaTransportControls;
                lines.Add($"ponte: {received} mensagens, última {last} · publicado: '{shown.DisplayUpdater.MusicProperties.Title}' ({shown.PlaybackStatus})");
                var manager = await Windows.Media.Control.GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
                Windows.Media.Control.GlobalSystemMediaTransportControlsSession? test = null;
                var all = new List<string>();
                foreach (var s in manager.GetSessions())
                {
                    var media = await s.TryGetMediaPropertiesAsync();
                    // As do usuário só pela AUMID; as da própria ilha (Ilha.exe) e as de teste por inteiro.
                    if (!media.Title.StartsWith("Teste") && s.SourceAppUserModelId != "Ilha.exe") { all.Add(s.SourceAppUserModelId); continue; }
                    test = s;
                    all.Add($"{s.SourceAppUserModelId}: {media.Title} · {media.Artist} · capa {(media.Thumbnail != null ? "sim" : "não")} ({s.GetPlaybackInfo().PlaybackStatus})");
                }
                lines.Add($"sessões: {string.Join(" | ", all)}");
                if (test != null)
                {
                    lines.Add($"pausa pelo controle de mídia aceita: {await test.TryPauseAsync()}");
                    await Task.Delay(2500);
                    lines.Add($"depois: {test.GetPlaybackInfo().PlaybackStatus} · mídias: {await core.ExecuteScriptAsync(MediaState)}");
                }
            }
            catch (Exception e) { lines.Add("erro: " + e); }
            File.WriteAllLines(output, lines);
            Application.Current.Shutdown();
        }
    }
#endif
}
