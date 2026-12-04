using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using Windows.UI.Notifications;
using Windows.UI.Notifications.Management;

namespace Ilha;

/// <summary>
/// Aba "Avisos", como no Atoll: as notificações do Windows numa pilha de cartões (clique abre o app, × dispensa) e
/// um contador por mensageiro (WhatsApp, Discord, Telegram...) no topo. Notificação nova aparece na compacta por
/// alguns segundos, com o sino balançando; a ilha não abre sozinha. Lê pelo leitor de notificações do Windows
/// (UserNotificationListener), que responde mesmo sem identidade de pacote; sem permissão, a aba diz onde ligar.
/// </summary>
sealed class NotificationsModule : IIslandModule
{
    static readonly string[] Messengers = ["WhatsApp", "Discord", "Telegram", "Viber", "Signal", "Teams", "Slack", "Messenger"];

    readonly UserNotificationListener _listener = UserNotificationListener.Current;
    // Cada leitura traz todas as notificações da Central de Ações com o conteúdo, por RPC (~35 ms de CPU somando a
    // thread do Windows que faz a chamada): a cada 5 s com alguém no PC, a cada 30 s ausente há 5 min, e nenhuma em
    // tela cheia (a ilha está escondida; o que chegar aparece como novo quando ela voltar).
    readonly DispatcherTimer _poll = new() { Interval = TimeSpan.FromSeconds(5) };
    int _awayTicks;
    readonly DispatcherTimer _notice = new() { Interval = TimeSpan.FromSeconds(6) };
    readonly HashSet<uint> _seen = [];
    readonly Dictionary<uint, Toast?> _read = [];
    readonly StackPanel _cards = new();
    readonly WrapPanel _counters = new() { Margin = new Thickness(0, 0, 0, 6) };
    readonly TextBlock _empty = Ui.Label(12, Ui.Dim), _compactText = Ui.Label(12, Ui.Text);
    readonly BellIcon _bell = new(18, Ui.Text);
    string _shown = "";
    bool _first = true, _asked, _allowed;

    public FrameworkElement CompactView { get; }
    public FrameworkElement ExpandedView { get; }
    public int Priority => _notice.IsEnabled ? 75 : 0;
    public string Page => "Avisos";
    public string PageGlyph => "";   // sino
    public event Action? Changed;

    record Toast(uint Id, string App, string Aumid, string Title, string Body, DateTimeOffset At);

    static NotificationsModule() => Debug.Assert(IsMessenger("WhatsApp Beta") && !IsMessenger("Configurações"));

    public NotificationsModule()
    {
        _compactText.Margin = new Thickness(8, 0, 0, 0);
        _compactText.MaxWidth = 300;
        CompactView = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Children = { _bell, _compactText } };
        _empty.Text = L.T("Nenhuma notificação");
        var scroll = new ScrollViewer { MaxHeight = 260, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, Content = _cards };
        ExpandedView = new StackPanel { Children = { _counters, _empty, scroll } };
        _notice.Tick += (_, _) => { _notice.Stop(); Changed?.Invoke(); };
        _poll.Tick += async (_, _) =>
        {
            if (Native.FullscreenInFront()) return;
            if (Native.IdleMilliseconds() > 300_000 && ++_awayTicks % 6 != 0) return;
            await PollAsync();
        };
        _poll.Start();
        _ = PollAsync();
    }

    static bool IsMessenger(string app) => Messengers.Any(m => app.Contains(m, StringComparison.OrdinalIgnoreCase));

    async Task PollAsync()
    {
        // A permissão é conferida até ser dada (cada consulta custa ~3 ms); revogada, a leitura falha e confere de novo.
        if (!_allowed)
        {
            if (_listener.GetAccessStatus() != UserNotificationListenerAccessStatus.Allowed)
            {
                // Pede uma vez (o Windows mostra a pergunta); recusado, a aba explica onde ligar.
                if (!_asked) { _asked = true; await _listener.RequestAccessAsync(); }
                if (_listener.GetAccessStatus() != UserNotificationListenerAccessStatus.Allowed)
                {
                    Show([], L.T("Sem acesso às notificações: Configurações do Windows › Privacidade e segurança › Notificações"));
                    return;
                }
            }
            _allowed = true;
        }
        IReadOnlyList<UserNotification> raw;
        try { raw = await _listener.GetNotificationsAsync(NotificationKinds.Toast); }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or UnauthorizedAccessException) { _allowed = false; return; }
        // Cada aviso é lido uma vez: ler todos a cada 3 s (texto, app e hora, um pedido ao Windows por campo)
        // segurava a interface ~190 ms. Os que saíram da Central de Ações saem daqui também.
        var ids = new HashSet<uint>();
        var toasts = new List<Toast>();
        foreach (var n in raw)
        {
            uint id = n.Id;
            ids.Add(id);
            if (!_read.TryGetValue(id, out var toast)) _read[id] = toast = Read(n);
            if (toast != null) toasts.Add(toast);
        }
        foreach (var gone in _read.Keys.Where(id => !ids.Contains(id)).ToList()) _read.Remove(gone);
        toasts = toasts.OrderByDescending(t => t.At).ToList();   // estável: a lista na tela não se refaz à toa
        // Primeira leitura: o que já estava na Central de Ações não é novidade.
        var fresh = _first ? [] : toasts.Where(t => !_seen.Contains(t.Id)).ToList();
        _first = false;
        _seen.Clear();
        _seen.UnionWith(toasts.Select(t => t.Id));
        if (fresh.Count > 0)
        {
            var t = fresh[0];
            _compactText.Text = $"{t.App} · {Line(t)}";
            _bell.Ring();
            _notice.Stop();
            _notice.Start();
        }
        Show(toasts, L.T("Nenhuma notificação"));
        if (fresh.Count > 0) Changed?.Invoke();
    }

    // Texto da notificação (modelo ToastGeneric): a primeira linha é o título, o resto o corpo. Notificação sem texto fica de fora.
    static Toast? Read(UserNotification n)
    {
        try
        {
            var texts = n.Notification.Visual.GetBinding(KnownNotificationBindings.ToastGeneric)?.GetTextElements().Select(e => e.Text).Where(s => s.Length > 0).ToList();
            if (texts == null || texts.Count == 0) return null;
            return new Toast(n.Id, n.AppInfo?.DisplayInfo.DisplayName ?? "App", n.AppInfo?.AppUserModelId ?? "", texts[0], string.Join(" ", texts.Skip(1)), n.CreationTime);
        }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or ArgumentException) { return null; }
    }

    static string Line(Toast t) => t.Body.Length > 0 ? $"{t.Title}: {t.Body}" : t.Title;

    void Show(List<Toast> toasts, string empty)
    {
        string key = string.Join(",", toasts.Select(t => t.Id)) + empty;
        if (key == _shown) return;
        _shown = key;
        _counters.Children.Clear();
        foreach (var group in toasts.Where(t => IsMessenger(t.App)).GroupBy(t => t.App))
        {
            var badge = Ui.Label(11, Ui.Text);
            badge.Text = $"{group.Key}  {group.Count()}";
            _counters.Children.Add(new Border { Background = Ui.Track, CornerRadius = new CornerRadius(8), Padding = new Thickness(8, 2, 8, 2), Margin = new Thickness(0, 0, 6, 4), Child = badge });
        }
        _counters.Visibility = _counters.Children.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        _cards.Children.Clear();
        foreach (var t in toasts.Take(10)) _cards.Children.Add(Card(t));
        _empty.Text = empty;
        _empty.Visibility = toasts.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        if (toasts.Count == 0) _bell.Clear();
        Changed?.Invoke();
    }

    FrameworkElement Card(Toast t)
    {
        var app = Ui.Label(11, Ui.Dim);
        app.Text = $"{t.App} · {Ago(t.At)}";
        var title = Ui.Label(13, Ui.Text, FontWeights.SemiBold);
        title.Text = t.Title;
        var body = Ui.Label(12, Ui.Dim);
        body.Text = t.Body;
        body.TextWrapping = TextWrapping.Wrap;
        body.MaxHeight = 34;
        body.Visibility = t.Body.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        Border? card = null;
        var dismiss = Ui.Button("", 10, () =>
        {
            try { _listener.RemoveNotification(t.Id); }
            catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or ArgumentException) { /* já saiu da Central de Ações */ }
            _cards.Children.Remove(card);   // some na hora; a próxima leitura confirma
            Changed?.Invoke();
        });
        dismiss.VerticalAlignment = VerticalAlignment.Top;
        System.Windows.Automation.AutomationProperties.SetName(dismiss, L.F("Dispensar {0}", t.Title));
        DockPanel.SetDock(dismiss, Dock.Right);
        card = new Border
        {
            Background = Ui.Track, CornerRadius = new CornerRadius(12), Padding = new Thickness(10, 8, 6, 8), Margin = new Thickness(0, 0, 0, 6),
            Cursor = Cursors.Hand, Child = new DockPanel { Children = { dismiss, new StackPanel { Children = { app, title, body } } } },
        };
        card.MouseLeftButtonUp += (_, e) => { OpenApp(t.Aumid); e.Handled = true; };
        card.MouseLeftButtonDown += (_, e) => e.Handled = true;   // não vira arraste da ilha
        return card;
    }

    static string Ago(DateTimeOffset at)
    {
        var d = DateTimeOffset.Now - at;
        return d.TotalMinutes < 1 ? L.T("agora") : d.TotalHours < 1 ? $"{(int)d.TotalMinutes} min" : d.TotalDays < 1 ? $"{(int)d.TotalHours} h" : at.LocalDateTime.ToString(L.T("dd/MM"), L.Culture);
    }

    // Abre o app da notificação pelo AUMID (o mesmo caminho do menu Iniciar).
    static void OpenApp(string aumid)
    {
        // O AUMID vem do app que mandou o aviso: sem espaço, vírgula ou aspas, que o explorer leria como outro argumento.
        if (aumid.Length == 0 || aumid.Any(c => char.IsWhiteSpace(c) || char.IsControl(c) || c is '"' or ',')) return;
        try { Process.Start(new ProcessStartInfo("explorer.exe", $"shell:AppsFolder\\{aumid}") { UseShellExecute = true }); }
        catch (System.ComponentModel.Win32Exception) { }
    }
}
