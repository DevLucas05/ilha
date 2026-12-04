using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Microsoft.Win32;
using Windows.Devices.Radios;

namespace Ilha;

/// <summary>
/// Aba "Controles", como a central de controle do Atoll: Wi-Fi e Bluetooth, Não perturbe por um tempo, área de
/// trabalho limpa, e bloquear/suspender/reiniciar/desligar. Ações drásticas pedem um segundo clique em até 3 s.
/// </summary>
sealed class ControlsModule : IIslandModule
{
    const string ToastsKey = @"Software\Microsoft\Windows\CurrentVersion\Notifications\Settings";
    const string ToastsValue = "NOC_GLOBAL_SETTING_TOASTS_ENABLED";
    const string IlhaKey = @"Software\Ilha";
    // Caminho inteiro: pelo nome, o Windows procuraria antes na pasta da ilha (que o usuário pode escrever).
    static readonly string Shutdown = System.IO.Path.Combine(Environment.SystemDirectory, "shutdown.exe");

    readonly Dispatcher _ui = Dispatcher.CurrentDispatcher;
    readonly DispatcherTimer _dndEnd = new();
    readonly Button _wifi, _bluetooth, _dndOff, _clean;
    readonly StackPanel _dndChoices;
    readonly TextBlock _dndLabel = Ui.Label(12, Ui.Dim);
    Radio? _wifiRadio, _bluetoothRadio;
    bool _desktopClean;
    uint _taskbarStateBefore;

    public FrameworkElement CompactView { get; } = new Grid();
    public FrameworkElement ExpandedView { get; }
    public int Priority => 0;
    public string Page => "Controles";
    public string PageGlyph => "";
    public event Action? Changed;

    public ControlsModule()
    {
        _wifi = Toggle("Wi-Fi", () => Flip(_wifiRadio));
        _bluetooth = Toggle("Bluetooth", () => Flip(_bluetoothRadio));
        _clean = Toggle(L.T("Área de trabalho limpa"), ToggleCleanDesktop);
        _dndChoices = Row(
            Toggle("30 min", () => StartDnd(TimeSpan.FromMinutes(30))),
            Toggle("1 h", () => StartDnd(TimeSpan.FromHours(1))),
            Toggle("2 h", () => StartDnd(TimeSpan.FromHours(2))));
        _dndOff = Toggle(L.T("Desligar"), EndDnd);
        _dndLabel.Text = L.T("Não perturbe");
        _dndLabel.Margin = new Thickness(2, 0, 10, 0);
        ExpandedView = new StackPanel
        {
            Children =
            {
                Row(_wifi, _bluetooth),
                Row(_dndLabel, _dndChoices, _dndOff),
                Row(_clean),
                Row(Confirmed(L.T("Bloquear"), () => LockWorkStation(), confirm: false),
                    Confirmed(L.T("Suspender"), () => SetSuspendState(false, false, false), confirm: true),
                    Confirmed(L.T("Reiniciar"), () => Process.Start(Shutdown, "/r /t 0"), confirm: true),
                    Confirmed(L.T("Desligar"), () => Process.Start(Shutdown, "/s /t 0"), confirm: true)),
            },
        };
        _dndEnd.Tick += (_, _) => EndDnd();
        RecoverDnd();
        _ = WatchRadiosAsync();
    }

    static Button Toggle(string text, Action onClick)
    {
        var b = Ui.Button(text, 12, onClick, text: true);
        b.Margin = new Thickness(0, 0, 6, 0);
        return b;
    }

    static StackPanel Row(params FrameworkElement[] items)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 8) };
        foreach (var item in items) row.Children.Add(item);
        return row;
    }

    static void Mark(Button b, bool on)
    {
        b.Background = on ? Ui.Text : Ui.Track;
        b.Foreground = on ? Ui.Back : Ui.Text;
    }

    // Primeiro clique arma ("Confirmar?"), o segundo em até 3 s executa; sem o segundo, volta ao normal.
    static Button Confirmed(string text, Action action, bool confirm)
    {
        Button? b = null;
        var disarm = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
        b = Toggle(text, () =>
        {
            if (!confirm || disarm.IsEnabled) { disarm.Stop(); b!.Content = text; action(); return; }
            b!.Content = L.T("Confirmar?");
            disarm.Start();
        });
        disarm.Tick += (_, _) => { disarm.Stop(); b.Content = text; };
        return b;
    }

    // ---- Wi-Fi e Bluetooth (Windows.Devices.Radios, sem admin)

    async Task WatchRadiosAsync()
    {
        try
        {
            if (await Radio.RequestAccessAsync() != RadioAccessStatus.Allowed) { HideRadios(); return; }
            foreach (var radio in await Radio.GetRadiosAsync())
            {
                if (radio.Kind == RadioKind.WiFi) _wifiRadio = radio;
                else if (radio.Kind == RadioKind.Bluetooth) _bluetoothRadio = radio;
                else continue;
                radio.StateChanged += (_, _) => _ui.BeginInvoke(ShowRadios);
            }
            ShowRadios();
        }
        catch (Exception) { HideRadios(); }
    }

    void ShowRadios()
    {
        _wifi.Visibility = _wifiRadio == null ? Visibility.Collapsed : Visibility.Visible;
        _bluetooth.Visibility = _bluetoothRadio == null ? Visibility.Collapsed : Visibility.Visible;
        Mark(_wifi, _wifiRadio?.State == RadioState.On);
        Mark(_bluetooth, _bluetoothRadio?.State == RadioState.On);
        Changed?.Invoke();
    }

    void HideRadios() => _ui.BeginInvoke(() => { _wifi.Visibility = _bluetooth.Visibility = Visibility.Collapsed; Changed?.Invoke(); });

    static async void Flip(Radio? radio)
    {
        if (radio == null) return;
        try { await radio.SetStateAsync(radio.State == RadioState.On ? RadioState.Off : RadioState.On); }
        catch (Exception) { /* o Windows recusou (política da empresa, por exemplo) */ }
    }

    // ---- Não perturbe: desliga os avisos do Windows por um tempo; restaura no fim, ou ao abrir se a ilha caiu

    void StartDnd(TimeSpan length)
    {
        using (var toasts = Registry.CurrentUser.CreateSubKey(ToastsKey)) toasts.SetValue(ToastsValue, 0);
        var until = DateTime.Now + length;
        using (var ilha = Registry.CurrentUser.CreateSubKey(IlhaKey)) ilha.SetValue("DndUntil", until.ToBinary(), RegistryValueKind.QWord);
        ArmDnd(until);
    }

    void ArmDnd(DateTime until)
    {
        _dndEnd.Stop();
        _dndEnd.Interval = until - DateTime.Now;
        _dndEnd.Start();
        _dndLabel.Text = L.F("Não perturbe até {0:HH:mm}", until);
        _dndChoices.Visibility = Visibility.Collapsed;
        _dndOff.Visibility = Visibility.Visible;
        Changed?.Invoke();
    }

    void EndDnd()
    {
        _dndEnd.Stop();
        using (var toasts = Registry.CurrentUser.CreateSubKey(ToastsKey)) toasts.SetValue(ToastsValue, 1);
        using (var ilha = Registry.CurrentUser.CreateSubKey(IlhaKey)) ilha.DeleteValue("DndUntil", throwOnMissingValue: false);
        _dndLabel.Text = L.T("Não perturbe");
        _dndChoices.Visibility = Visibility.Visible;
        _dndOff.Visibility = Visibility.Collapsed;
        Changed?.Invoke();
    }

    // A ilha caiu ou o PC desligou no meio: ainda no prazo, continua; passou, devolve os avisos.
    void RecoverDnd()
    {
        using var ilha = Registry.CurrentUser.OpenSubKey(IlhaKey);
        if (ilha?.GetValue("DndUntil") is not long binary) { _dndOff.Visibility = Visibility.Collapsed; return; }
        var until = DateTime.FromBinary(binary);
        if (until > DateTime.Now) ArmDnd(until);
        else EndDnd();
    }

    // ---- Área de trabalho limpa: esconde os ícones e põe a barra de tarefas em ocultar automaticamente

    void ToggleCleanDesktop()
    {
        _desktopClean = !_desktopClean;
        var icons = DesktopIcons();
        if (icons != IntPtr.Zero) ShowWindow(icons, _desktopClean ? 0 /* HIDE */ : 5 /* SHOW */);
        var bar = new AppBarData { Size = Marshal.SizeOf<AppBarData>(), Window = FindWindow("Shell_TrayWnd", null) };
        if (_desktopClean) _taskbarStateBefore = (uint)SHAppBarMessage(4 /* ABM_GETSTATE */, ref bar);
        bar.Param = _desktopClean ? 1 /* ABS_AUTOHIDE */ : (IntPtr)_taskbarStateBefore;
        SHAppBarMessage(10 /* ABM_SETSTATE */, ref bar);
        Mark(_clean, _desktopClean);
    }

    // A lista de ícones da área de trabalho fica sob o Progman ou, com papel de parede animado, sob um WorkerW.
    static IntPtr DesktopIcons()
    {
        IntPtr found = IntPtr.Zero;
        EnumWindows((top, _) =>
        {
            var view = FindWindowEx(top, IntPtr.Zero, "SHELLDLL_DefView", null);
            if (view == IntPtr.Zero) return true;
            found = FindWindowEx(view, IntPtr.Zero, "SysListView32", null);
            return false;
        }, IntPtr.Zero);
        return found;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct AppBarData { public int Size; public IntPtr Window; public uint CallbackMessage, Edge; public int L, T, R, B; public IntPtr Param; }

    delegate bool EnumProc(IntPtr hwnd, IntPtr param);
    [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc callback, IntPtr param);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindow(string cls, string? title);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string cls, string? title);
    [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr hwnd, int command);
    [DllImport("shell32.dll")] static extern IntPtr SHAppBarMessage(uint message, ref AppBarData data);
    [DllImport("user32.dll")] static extern bool LockWorkStation();
    [DllImport("powrprof.dll")] static extern bool SetSuspendState(bool hibernate, bool force, bool disableWakeEvent);
}
