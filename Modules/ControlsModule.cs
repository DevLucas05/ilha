using System.Diagnostics;
using System.IO;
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
    // Caminho inteiro: pelo nome, o Windows procuraria antes na pasta da ilha (que o usuário pode escrever).
    static readonly string Shutdown = System.IO.Path.Combine(Environment.SystemDirectory, "shutdown.exe");

    readonly Dispatcher _ui = Dispatcher.CurrentDispatcher;
    readonly DispatcherTimer _dndEnd = new();
    readonly Button _wifi, _bluetooth, _dndOff, _clean;
    readonly StackPanel _dndChoices;
    readonly TextBlock _dndLabel = Ui.Label(12, Ui.Dim);
    Radio? _wifiRadio, _bluetoothRadio;
    bool _desktopClean;
    uint? _taskbarStateBefore;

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
        Ui.Light(_wifi, _wifiRadio?.State == RadioState.On);
        Ui.Light(_bluetooth, _bluetoothRadio?.State == RadioState.On);
        Changed?.Invoke();
    }

    void HideRadios() => _ui.BeginInvoke(() => { _wifi.Visibility = _bluetooth.Visibility = Visibility.Collapsed; Changed?.Invoke(); });

    async void Flip(Radio? radio)
    {
        if (radio == null) return;
        var button = radio == _wifiRadio ? _wifi : _bluetooth;
        string name = radio == _wifiRadio ? "Wi-Fi" : "Bluetooth";
        string? error = null;
        try
        {
            var result = await radio.SetStateAsync(radio.State == RadioState.On ? RadioState.Off : RadioState.On);
            if (result != RadioAccessStatus.Allowed) error = L.F("O Windows recusou trocar o {0}", name);
        }
        catch (Exception ex) { error = L.F("O Windows recusou trocar o {0}", name) + ": " + ex.Message; }
        ShowRadios();   // estado real, aceito ou não
        if (error != null) Warn(button, error);
    }

    // Aviso curto no próprio botão (tooltip + vermelho por 3 s), sem janela nem som.
    void Warn(Button button, string message)
    {
        button.ToolTip = message;
        var text = button.Content as string;
        if (text == L.T("Não deu")) return;   // já avisando: guardar este texto deixaria o botão preso nele
        button.Content = L.T("Não deu");
        var t = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
        t.Tick += (_, _) => { t.Stop(); if (text != null) button.Content = text; button.ToolTip = null; };
        t.Start();
    }

    // ---- Não perturbe: desliga os avisos do Windows por um tempo; restaura no fim, ou ao abrir se a ilha caiu

    // Grava o valor e avisa o shell (WM_SETTINGCHANGE) para valer na hora; false se o registro recusou.
    bool SetToasts(int value)
    {
        try
        {
            using (var toasts = Registry.CurrentUser.CreateSubKey(ToastsKey)) toasts.SetValue(ToastsValue, value);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException)
        {
            Warn(_dndOff.Visibility == Visibility.Visible ? _dndOff : (Button)_dndChoices.Children[0], L.F("Não deu para mudar os avisos do Windows: {0}", ex.Message));
            return false;
        }
        SendMessageTimeout((IntPtr)0xFFFF /* HWND_BROADCAST */, 0x1A /* WM_SETTINGCHANGE */, IntPtr.Zero, "ImmersiveColorSet", 2 /* SMTO_ABORTIFHUNG */, 200, out _);
        SendMessageTimeout((IntPtr)0xFFFF, 0x1A, IntPtr.Zero, "WindowsThemeElement", 2, 200, out _);
        return true;
    }

    void StartDnd(TimeSpan length)
    {
        if (!SetToasts(0)) return;
        var until = DateTime.Now + length;
        using (var ilha = Registry.CurrentUser.CreateSubKey(Settings.Key)) ilha.SetValue("DndUntil", until.ToBinary(), RegistryValueKind.QWord);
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
        // Se o registro recusar, mantém o estado (DndUntil fica) para o aviso não sumir sem o usuário saber.
        if (!SetToasts(1)) { _dndOff.Visibility = Visibility.Visible; return; }
        using (var ilha = Registry.CurrentUser.CreateSubKey(Settings.Key)) ilha.DeleteValue("DndUntil", throwOnMissingValue: false);
        _dndLabel.Text = L.T("Não perturbe");
        _dndChoices.Visibility = Visibility.Visible;
        _dndOff.Visibility = Visibility.Collapsed;
        Changed?.Invoke();
    }

    // A ilha caiu ou o PC desligou no meio: ainda no prazo, continua; passou, devolve os avisos.
    void RecoverDnd()
    {
        using var ilha = Registry.CurrentUser.OpenSubKey(Settings.Key);
        if (ilha?.GetValue("DndUntil") is not long binary) { _dndOff.Visibility = Visibility.Collapsed; return; }
        var until = DateTime.FromBinary(binary);
        if (until > DateTime.Now) ArmDnd(until);
        else EndDnd();
    }

    // ---- Área de trabalho limpa: esconde os ícones e põe a barra de tarefas em ocultar automaticamente

    void ToggleCleanDesktop()
    {
        var icons = DesktopIcons();
        if (icons == IntPtr.Zero) { Warn(_clean, L.T("Não achei os ícones da área de trabalho")); return; }
        // O estado real manda: outro programa (ou o usuário, pelo menu da área de trabalho) pode ter mudado os ícones.
        _desktopClean = IsWindowVisible(icons);
        ShowWindow(icons, _desktopClean ? 0 /* HIDE */ : 5 /* SHOW */);
        var bar = new AppBarData { Size = Marshal.SizeOf<AppBarData>(), Window = FindWindow("Shell_TrayWnd", null) };
        if (_desktopClean) _taskbarStateBefore = (uint)SHAppBarMessage(4 /* ABM_GETSTATE */, ref bar);
        // Ícones escondidos por fora da ilha: não há estado anterior da barra para devolver, então não mexe nela.
        if (_desktopClean || _taskbarStateBefore != null)
        {
            bar.Param = _desktopClean ? 1 /* ABS_AUTOHIDE */ : (IntPtr)_taskbarStateBefore!.Value;
            SHAppBarMessage(10 /* ABM_SETSTATE */, ref bar);
            if (!_desktopClean) _taskbarStateBefore = null;
        }
        Ui.Light(_clean, _desktopClean);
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
            return found == IntPtr.Zero;   // view sem lista: segue procurando em outro WorkerW
        }, IntPtr.Zero);
        if (found != IntPtr.Zero) return found;
        // Windows 11 24H2: a lista pode ser filha direta do Progman sem passar pela enumeração de topo.
        var progman = FindWindow("Progman", null);
        var direct = FindWindowEx(progman, IntPtr.Zero, "SHELLDLL_DefView", null);
        return direct == IntPtr.Zero ? IntPtr.Zero : FindWindowEx(direct, IntPtr.Zero, "SysListView32", null);
    }

    [StructLayout(LayoutKind.Sequential)]
    struct AppBarData { public int Size; public IntPtr Window; public uint CallbackMessage, Edge; public int L, T, R, B; public IntPtr Param; }

    delegate bool EnumProc(IntPtr hwnd, IntPtr param);
    [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc callback, IntPtr param);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindow(string cls, string? title);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string cls, string? title);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr SendMessageTimeout(IntPtr hwnd, uint msg, IntPtr wParam, string lParam, uint flags, uint timeout, out IntPtr result);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr hwnd, int command);
    [DllImport("shell32.dll")] static extern IntPtr SHAppBarMessage(uint message, ref AppBarData data);
    [DllImport("user32.dll")] static extern bool LockWorkStation();
    [DllImport("powrprof.dll")] static extern bool SetSuspendState(bool hibernate, bool force, bool disableWakeEvent);
}
