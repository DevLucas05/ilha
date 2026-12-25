using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Threading;
using Microsoft.Win32;

namespace Ilha;

/// <summary>
/// Gravação pela NVIDIA App (ShadowPlay): a ilha aperta os atalhos que o usuário configurou lá, lidos do registro
/// (por padrão Alt+F10 salva o Replay instantâneo, Alt+F9 grava/para, Alt+Shift+F10 liga/desliga o Replay),
/// e acha os vídeos na pasta de saída dele. Peculiaridade: a NVIDIA ignora tecla simulada sem scan code.
/// </summary>
static class Nvidia
{
    const string Key = @"Software\NVIDIA Corporation\Global\ShadowPlay\NVSPCAPS";
    public const string SaveReplay = "DVRHKey", Record = "ManualHKey", ToggleReplay = "IRToggleHKey";

    static Nvidia()
    {
        Debug.Assert(Describe([0x12, 0x10, 0x79]) == "Alt+Shift+F10");
        Debug.Assert(IsShadowPlayActive(true, true, true, true, true));
        Debug.Assert(IsShadowPlayActive(true, true, false, false, true));
        Debug.Assert(IsShadowPlayActive(true, false, false, false, false));
        Debug.Assert(!IsShadowPlayActive(false, false, true, true, true));
        Debug.Assert(!IsShadowPlayActive(null, null, null, null, null));
        Debug.Assert(IsShadowPlayActive(null, null, false, false, true));
    }

    /// <summary>NVIDIA App instalada e com o atalho de salvar o Replay.</summary>
    public static bool Available => Hotkey(SaveReplay) != null;

    /// <summary>Pasta de saída dos vídeos (cada jogo/app numa subpasta).</summary>
    public static string? Folder => Binary("DefaultPathW") is { } b ? Encoding.Unicode.GetString(b).TrimEnd('\0') : null;

    /// <summary>Duração do Replay instantâneo, em segundos.</summary>
    public static int ReplaySeconds => Binary("DVRBufferLen") is { Length: >= 4 } b ? BitConverter.ToInt32(b) : 0;

    /// <summary>Teclas do atalho (códigos virtuais, modificadores primeiro), ou null se não houver.</summary>
    public static int[]? Hotkey(string name)
    {
        if (Binary(name + "Count") is not { Length: >= 4 } count) return null;
        var keys = new List<int>();
        for (int i = 0; i < BitConverter.ToInt32(count); i++)
            if (Binary(name + i) is { Length: >= 4 } k) keys.Add(BitConverter.ToInt32(k));
        return keys.Count > 0 ? keys.ToArray() : null;
    }

    public static string Describe(int[] keys) => string.Join("+", keys.Select(k => k switch
    {
        0x10 => "Shift", 0x11 => "Ctrl", 0x12 => "Alt",
        >= 0x70 and <= 0x87 => "F" + (k - 0x6F),
        _ => ((char)k).ToString(),
    }));

    /// <summary>
    /// Overlay/ShadowPlay da NVIDIA ligado (Replay instantâneo, gravação ou captura da área de trabalho).
    /// Com uma janela fora das capturas (WDA_EXCLUDEFROMCAPTURE) na tela, a NVIDIA recusa a imagem inteira
    /// (NVFBC_ERROR_PROTECTED_CONTENT no CaptureCore.log) e desliga o Replay — inclusive em jogos em janela
    /// sem borda ou no Alt+Tab, mesmo com a captura da área de trabalho desligada.
    /// </summary>
    public static bool ShadowPlayActive => IsShadowPlayActive(
        Flag("IsShadowPlayEnabledUser"),
        Flag("IsShadowPlayEnabled"),
        Flag("DwmEnabled"),
        Flag("DwmEnabledUser"),
        Flag("DwmDvrEnabledV1"));

    internal static bool IsShadowPlayActive(bool? userEnabled, bool? enabled, bool? dwmEnabled, bool? dwmEnabledUser, bool? dwmDvrEnabled)
    {
        if (userEnabled != null || enabled != null) return userEnabled == true || enabled == true;
        return dwmEnabled == true || dwmEnabledUser == true || dwmDvrEnabled == true;
    }

    static bool? Flag(string name) => Binary(name) is { Length: >= 4 } b ? BitConverter.ToInt32(b) != 0 : null;

    static RegistryKey? _watched;   // aberta enquanto a ilha roda (fechar a chave dispararia o aviso)
    static readonly AutoResetEvent _changed = new(false);

    /// <summary>Chama <paramref name="changed"/> na thread da interface a cada mudança nas opções da NVIDIA.</summary>
    public static void Watch(Action changed)
    {
        var key = _watched = Registry.CurrentUser.OpenSubKey(Key);
        if (key == null) return;   // sem NVIDIA App
        var ui = Dispatcher.CurrentDispatcher;
        // Rearma na thread da interface: o aviso é da thread que armou, e uma thread do pool pode terminar.
        bool Arm() => Native.RegNotifyChangeKeyValue(key.Handle, false, 0x4 /* LAST_SET */, _changed.SafeWaitHandle, true) == 0;
        if (Arm())
            ThreadPool.RegisterWaitForSingleObject(_changed, (_, _) => ui.InvokeAsync(() => { Arm(); changed(); }), null, Timeout.Infinite, executeOnlyOnce: false);
    }

    /// <summary>Aperta o atalho da NVIDIA; false se ele não existe ou o Windows recusou as teclas.</summary>
    public static bool Press(string name) => Hotkey(name) is { } keys && Native.SendChord(keys);

    static byte[]? Binary(string name)
    {
        using var key = Registry.CurrentUser.OpenSubKey(Key);
        return key?.GetValue(name) as byte[];
    }
}
