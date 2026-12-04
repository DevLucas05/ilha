using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace Ilha;

/// <summary>
/// Caps Lock ligado/desligado e troca de layout do teclado na ilha compacta por 1,5 s, como no Atoll.
/// A troca de layout só conta quando acontece na mesma janela: trocar de app com outro layout não avisa.
/// </summary>
sealed class KeyboardModule : IIslandModule
{
    readonly DispatcherTimer _poll = new() { Interval = TimeSpan.FromMilliseconds(150) };
    readonly DispatcherTimer _hide = new() { Interval = TimeSpan.FromMilliseconds(1500) };
    readonly TextBlock _text = Ui.Label(13, Ui.Text, FontWeights.SemiBold);
    bool _caps = CapsLockOn(), _showing;
    (IntPtr Window, IntPtr Layout) _last = Foreground();

    public FrameworkElement CompactView => _text;
    public FrameworkElement ExpandedView { get; } = new Grid { Visibility = Visibility.Collapsed };
    public int Priority => _showing ? 100 : 0;
    public event Action? Changed;

    public KeyboardModule()
    {
        _text.HorizontalAlignment = HorizontalAlignment.Center;
        _poll.Tick += (_, _) => Check();
        _poll.Start();
        _hide.Tick += (_, _) => { _hide.Stop(); _showing = false; Changed?.Invoke(); };
    }

    void Check()
    {
        bool caps = CapsLockOn();
        if (caps != _caps) { _caps = caps; Show(caps ? L.T("Caps Lock ligado") : L.T("Caps Lock desligado")); }
        var now = Foreground();
        if (now.Window == _last.Window && now.Layout != _last.Layout && now.Layout != IntPtr.Zero) Show(LayoutName(now.Layout));
        _last = now;
    }

    void Show(string text)
    {
        _text.Text = text;
        _hide.Stop();
        _hide.Start();
        if (_showing) return;
        _showing = true;
        Changed?.Invoke();
    }

    // HKL: a palavra baixa é o idioma; o nome do idioma basta (ex.: "Português (Brasil)").
    static string LayoutName(IntPtr layout)
    {
        try { return CultureInfo.GetCultureInfo((int)((long)layout & 0xFFFF)).DisplayName; }
        catch (CultureNotFoundException) { return L.T("Layout do teclado trocado"); }
    }

    static bool CapsLockOn() => (GetKeyState(0x14) & 1) != 0;

    static (IntPtr Window, IntPtr Layout) Foreground()
    {
        var window = Native.GetForegroundWindow();
        return (window, GetKeyboardLayout(GetWindowThreadProcessId(window, IntPtr.Zero)));
    }

    [DllImport("user32.dll")] static extern short GetKeyState(int vk);
    [DllImport("user32.dll")] static extern IntPtr GetKeyboardLayout(uint threadId);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hwnd, IntPtr processId);
}
