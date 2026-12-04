using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace Ilha;

/// <summary>
/// Chamada do Discord numa mini-ilha, como no Atoll: enquanto o Discord usa o microfone (é assim que o Windows
/// mostra uma chamada de voz), uma pílula pequena encosta do lado direito da ilha compacta com o tempo da chamada
/// e um botão de microfone. O botão muta o microfone do Discord no próprio Windows (sessão de áudio de captura),
/// sem depender do atalho do Discord. Some com a ilha aberta, em alça ou escondida.
/// </summary>
sealed class DiscordCallModule : IIslandModule
{
    const string MicGlyph = "", MicOffGlyph = "", CallGlyph = "";
    static readonly Brush Blurple = Frozen(new SolidColorBrush(Color.FromRgb(0x58, 0x65, 0xF2)));
    static readonly Brush MutedRed = Frozen(new SolidColorBrush(Color.FromRgb(0xEF, 0x44, 0x44)));

    readonly DispatcherTimer _poll = new() { Interval = TimeSpan.FromSeconds(1) };
    readonly TextBlock _time = Ui.Label(12, Ui.Text);
    readonly Button _mic;
    readonly Window _pill;
    DateTime? _since;

    public FrameworkElement CompactView { get; } = new Grid();
    public FrameworkElement ExpandedView { get; } = new Grid { Visibility = Visibility.Collapsed };
    public int Priority => 0;
    public event Action? Changed { add { } remove { } }

    static DiscordCallModule() => Debug.Assert(Elapsed(TimeSpan.FromSeconds(75)) == "1:15" && Elapsed(TimeSpan.FromMinutes(61)) == "1:01:00");

    public DiscordCallModule()
    {
        var call = new TextBlock { FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = 13, Text = CallGlyph, Foreground = Blurple, VerticalAlignment = VerticalAlignment.Center };
        _time.Margin = new Thickness(7, 0, 4, 0);
        _mic = Ui.Button(MicGlyph, 12, ToggleMute);
        _mic.Padding = new Thickness(6, 2, 6, 2);
        _mic.ToolTip = L.T("Muta o microfone do Discord no Windows");
        System.Windows.Automation.AutomationProperties.SetName(_mic, L.T("Microfone do Discord"));
        var body = new Border
        {
            Height = 32, CornerRadius = new CornerRadius(16), Padding = new Thickness(12, 0, 6, 0),
            Background = new SolidColorBrush(Color.FromArgb(0xE6, 0x10, 0x10, 0x12)), BorderBrush = Ui.Track, BorderThickness = new Thickness(1),
            Child = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Children = { call, _time, _mic } },
        };
        _pill = new Window
        {
            WindowStyle = WindowStyle.None, AllowsTransparency = true, Background = Brushes.Transparent, Topmost = true,
            ShowInTaskbar = false, ShowActivated = false, SizeToContent = SizeToContent.WidthAndHeight, Content = body, Title = L.T("Ilha — chamada do Discord"),
        };
        Ui.WithFont(_pill);
        _pill.SourceInitialized += (_, _) =>
        {
            var hwnd = new WindowInteropHelper(_pill).Handle;
            Native.NoActivate(hwnd);          // nunca rouba o foco do jogo ou da conversa
            Native.ExcludeFromCapture(hwnd);  // nem aparece no compartilhamento de tela, como a ilha
        };
        _poll.Tick += (_, _) => Update();
        _poll.Start();
    }

    static T Frozen<T>(T f) where T : Freezable { f.Freeze(); return f; }

    static string Elapsed(TimeSpan t) => t.ToString(t.TotalHours >= 1 ? @"h\:mm\:ss" : @"m\:ss");

    void Update()
    {
        bool inCall = MicCameraModule.InUse("microphone").Contains("Discord", StringComparer.OrdinalIgnoreCase);
        if (!inCall) { _since = null; _pill.Hide(); return; }
        _since ??= DateTime.Now;
        _time.Text = "Discord · " + Elapsed(DateTime.Now - _since.Value);
        ShowMute(CoreAudio.CaptureApp("Discord")?.Muted == true);
        var island = Application.Current.Windows.OfType<IslandWindow>().FirstOrDefault();
        if (island?.CompactRect is not Rect r) { _pill.Hide(); return; }
        if (!_pill.IsVisible) _pill.Show();
        (_pill.Left, _pill.Top) = (r.Right + 8, r.Top);
    }

    void ToggleMute()
    {
        try
        {
            if (CoreAudio.CaptureApp("Discord") is not { } discord) return;
            discord.SetMute(!discord.Muted);
            ShowMute(discord.Muted);
        }
        catch (System.Runtime.InteropServices.COMException) { /* a chamada acabou no meio do clique */ }
    }

    void ShowMute(bool muted)
    {
        _mic.Content = muted ? MicOffGlyph : MicGlyph;
        _mic.Foreground = muted ? MutedRed : Ui.Text;
    }
}
