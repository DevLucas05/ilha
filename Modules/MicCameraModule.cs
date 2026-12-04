using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using Microsoft.Win32;

namespace Ilha;

/// <summary>
/// Microfone e câmera em uso, como os pontos laranja e verde do iPhone. O Windows registra o uso em
/// HKCU\...\CapabilityAccessManager\ConsentStore\{microphone,webcam}: LastUsedTimeStop = 0 = em uso agora.
/// </summary>
sealed class MicCameraModule : IIslandModule
{
    const string Store = @"Software\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore\";
    static readonly Brush MicColor = Ui.Orange, CameraColor = Ui.Green;

    readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1) };
    // O Windows avisa quando algo muda no ConsentStore: ler ~120 chaves a cada segundo pesava na thread da interface.
    readonly RegistryKey? _store = Registry.CurrentUser.OpenSubKey(Store);
    readonly AutoResetEvent _storeChanged = new(false);
    readonly Ellipse _compactMic = Dot(MicColor), _compactCamera = Dot(CameraColor);
    readonly TextBlock _compactApps = Ui.Label(12, Ui.Text);
    readonly TextBlock _micApps = Ui.Label(12, Ui.Dim), _cameraApps = Ui.Label(12, Ui.Dim);
    readonly FrameworkElement _micRow, _cameraRow;
    string _last = "";

    public FrameworkElement CompactView { get; }
    public FrameworkElement ExpandedView { get; }
    public int Priority { get; private set; }
    public event Action? Changed;

    static MicCameraModule()
    {
        Debug.Assert(AppName("MSTeams_8wekyb3d8bbwe") == "MSTeams");
        Debug.Assert(AppName(@"C:#Program Files#Mozilla Firefox#firefox.exe") == "Firefox");
    }

    public MicCameraModule()
    {
        _compactApps.Margin = new Thickness(6, 0, 0, 0);
        CompactView = new StackPanel
        {
            Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center,
            Children = { _compactMic, _compactCamera, _compactApps },
        };
        _micRow = Row(MicColor, _micApps);
        _cameraRow = Row(CameraColor, _cameraApps);
        ExpandedView = new StackPanel { Children = { _micRow, _cameraRow } };
        _timer.Tick += (_, _) => Update();
        var ui = Dispatcher.CurrentDispatcher;
        if (WatchStore())
            ThreadPool.RegisterWaitForSingleObject(_storeChanged, (_, _) => ui.InvokeAsync(() => { WatchStore(); Update(); }), null, Timeout.Infinite, executeOnlyOnce: false);
        else _timer.Start();   // sem o aviso (chave que não existe): lê a cada segundo, como antes
        Update();
    }

    // Um aviso por chamada (assíncrono, no evento): cada aviso arma o próximo antes de ler.
    bool WatchStore() => _store != null &&
        RegNotifyChangeKeyValue(_store.Handle, true, 0x1 | 0x4 /* NAME | LAST_SET */, _storeChanged.SafeWaitHandle, true) == 0;

    [System.Runtime.InteropServices.DllImport("advapi32.dll")]
    static extern int RegNotifyChangeKeyValue(Microsoft.Win32.SafeHandles.SafeRegistryHandle key, bool subtree, uint filter, Microsoft.Win32.SafeHandles.SafeWaitHandle notify, bool async);

    static Ellipse Dot(Brush color) =>
        new() { Width = 7, Height = 7, Fill = color, Margin = new Thickness(2, 0, 2, 0), VerticalAlignment = VerticalAlignment.Center };

    static FrameworkElement Row(Brush color, TextBlock text)
    {
        text.Margin = new Thickness(8, 0, 0, 0);
        return new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 2, 0, 2), Children = { Dot(color), text } };
    }

    void Update()
    {
        var mic = InUse("microphone");
        var camera = InUse("webcam");
        string now = string.Join(",", mic) + "|" + string.Join(",", camera);
        if (now == _last) return;
        _last = now;

        _compactMic.Visibility = mic.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        _compactCamera.Visibility = camera.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        _compactApps.Text = string.Join(", ", mic.Concat(camera).Distinct());
        _micApps.Text = L.F("Microfone: {0}", string.Join(", ", mic));
        _cameraApps.Text = L.F("Câmera: {0}", string.Join(", ", camera));
        _micRow.Visibility = _compactMic.Visibility;
        _cameraRow.Visibility = _compactCamera.Visibility;
        ExpandedView.Visibility = mic.Count + camera.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        // Abaixo da música tocando (50): um app que deixa o microfone sempre aberto não esconde a música.
        Priority = mic.Count + camera.Count > 0 ? 45 : 0;
        Changed?.Invoke();
    }

    /// <summary>Programas usando "microphone" ou "webcam" agora.</summary>
    static List<string> InUse(string capability)
    {
        var apps = new List<string>();
        using var root = Registry.CurrentUser.OpenSubKey(Store + capability);
        if (root == null) return apps;
        Scan(root);
        using (var nonPackaged = root.OpenSubKey("NonPackaged"))
            if (nonPackaged != null) Scan(nonPackaged);
        return apps.Distinct().ToList();

        void Scan(RegistryKey parent)
        {
            foreach (var name in parent.GetSubKeyNames())
            {
                using var app = parent.OpenSubKey(name);
                if (app?.GetValue("LastUsedTimeStop") is long stop && stop == 0 && app.GetValue("LastUsedTimeStart") is long start && start > 0)
                    apps.Add(AppName(name));
            }
        }
    }

    // "MSTeams_8wekyb3d8bbwe" -> "MSTeams"; "C:#Program Files#Mozilla Firefox#firefox.exe" -> "Firefox".
    static string AppName(string key)
    {
        string name = key.Contains('#')
            ? System.IO.Path.GetFileNameWithoutExtension(key.Replace('#', '\\'))
            : key.Split('_')[0].Split('.')[^1];
        return name.Length > 0 ? char.ToUpper(name[0]) + name[1..] : key;
    }
}
