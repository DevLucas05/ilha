using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace Ilha;

/// <summary>
/// Mixer por app na aba Controles, como no Atoll: uma linha por programa com som (nome, volume arrastável,
/// mudo). Core Audio direto, sem NAudio. A lista é refeita só quando programas entram ou saem.
/// </summary>
sealed class MixerModule : IIslandModule
{
    const string SpeakerGlyph = "", MuteGlyph = "";

    readonly DispatcherTimer _poll = new() { Interval = TimeSpan.FromSeconds(2) };
    readonly StackPanel _rows = new();
    readonly TextBlock _title = Ui.Label(12, Ui.Dim);
    List<(CoreAudio.AppAudio App, ScrubBar Bar, Button Mute)> _shown = [];

    public FrameworkElement CompactView { get; } = new Grid();
    public FrameworkElement ExpandedView { get; }
    public int Priority => 0;
    public string Page => "Controles";
    public string PageGlyph => "";
    public event Action? Changed;

    public MixerModule()
    {
        _title.Text = L.T("Volume por app");
        _title.Margin = new Thickness(2, 0, 0, 4);
        ExpandedView = new StackPanel { Children = { _title, _rows } };
        _poll.Tick += (_, _) => Refresh();
        // Só com a aba Controles na tela: cada leitura pergunta ao serviço de áudio por todas as sessões.
        ExpandedView.IsVisibleChanged += (_, _) =>
        {
            if (!ExpandedView.IsVisible) { _poll.Stop(); return; }
            Refresh();
            _poll.Start();
        };
        Refresh();   // as linhas já existem na primeira abertura: a altura da ilha não pula
    }

    void Refresh()
    {
        List<CoreAudio.AppAudio> apps;
        try { apps = CoreAudio.Apps(); }
        catch (Exception) { apps = []; }   // sem saída de áudio ou serviço de áudio reiniciando
        if (!apps.Select(a => a.Name).SequenceEqual(_shown.Select(s => s.App.Name))) Rebuild(apps);
        else for (int i = 0; i < apps.Count; i++) _shown[i] = (apps[i], _shown[i].Bar, _shown[i].Mute);
        foreach (var (app, bar, mute) in _shown)
        {
            try
            {
                bar.Value = app.Volume;
                mute.Content = app.Muted ? MuteGlyph : SpeakerGlyph;
            }
            catch (Exception) { /* o programa fechou no meio */ }
        }
    }

    void Rebuild(List<CoreAudio.AppAudio> apps)
    {
        _rows.Children.Clear();
        _shown = [];
        foreach (var app in apps)
        {
            int index = _shown.Count;
            var name = Ui.Label(12, Ui.Text);
            name.Text = app.Name;
            name.ToolTip = app.Name;   // "Microsoft Edge WebView2" não cabe nos 120 px
            name.Width = 120;
            var bar = new ScrubBar(Ui.Accent) { Margin = new Thickness(8, 0, 4, 0) };
            // Arrastando, cada MouseMove virava um SetMasterVolume por sessão (o Chrome tem várias), cada um uma ida ao
            // serviço de áudio: só passos de 1% ou mais; ao soltar, o valor exato.
            double sent = -1;
            bar.Changed += v => { if (Math.Abs(v - sent) < 0.01) return; sent = v; Safe(() => _shown[index].App.SetVolume((float)v)); };
            bar.Committed += v => { if (v == sent) return; sent = v; Safe(() => _shown[index].App.SetVolume((float)v)); };
            var mute = Ui.Button(SpeakerGlyph, 12, () => Safe(() => _shown[index].App.SetMute(!_shown[index].App.Muted)));
            DockPanel.SetDock(name, Dock.Left);
            DockPanel.SetDock(mute, Dock.Right);
            _rows.Children.Add(new DockPanel { Children = { name, mute, bar } });
            _shown.Add((app, bar, mute));
        }
        _title.Visibility = apps.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        Changed?.Invoke();
    }

    static void Safe(Action action)
    {
        try { action(); }
        catch (Exception) { /* o programa fechou no meio */ }
    }
}
