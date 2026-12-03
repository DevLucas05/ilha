using System.Diagnostics;
using Microsoft.Win32;

namespace Ilha;

/// <summary>Configurações da tela de Configurações, em HKCU\Software\Ilha. Changed avisa a ilha para aplicar na hora.</summary>
static class Settings
{
    const string Key = @"Software\Ilha";

    public static event Action? Changed;

    public static int OpenDelayMs { get => Get("OpenDelayMs", 200); set => Set("OpenDelayMs", value); }
    public static int CloseDelayMs { get => Get("CloseDelayMs", 400); set => Set("CloseDelayMs", value); }
    public static int ScalePercent { get => Math.Clamp(Get("ScalePercent", 100), 80, 130); set => Set("ScalePercent", value); }
    public static bool PerAppPosition { get => Get("PerAppPosition", 0) == 1; set => Set("PerAppPosition", value ? 1 : 0); }

    /// <summary>Programas (nome do processo, sem .exe) em que a ilha some, além da tela cheia.</summary>
    public static string[] HideIn
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(Key);
            return (key?.GetValue("HideIn") as string ?? "").Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        }
        set
        {
            using (var key = Registry.CurrentUser.CreateSubKey(Key)) key.SetValue("HideIn", string.Join(", ", value));
            Changed?.Invoke();
        }
    }

    /// <summary>Nome do processo da janela em primeiro plano (sem .exe), ou "" se não der para saber.</summary>
    public static string ForegroundProcess()
    {
        Native.GetWindowThreadProcessId(Native.GetForegroundWindow(), out uint pid);
        try { return pid == 0 ? "" : Process.GetProcessById((int)pid).ProcessName; }
        catch (ArgumentException) { return ""; }
    }

    static int Get(string name, int fallback)
    {
        using var key = Registry.CurrentUser.OpenSubKey(Key);
        return key?.GetValue(name) is int v ? v : fallback;
    }

    static void Set(string name, int value)
    {
        using (var key = Registry.CurrentUser.CreateSubKey(Key)) key.SetValue(name, value);
        Changed?.Invoke();
    }
}
