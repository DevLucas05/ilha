using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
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

    static Nvidia() => Debug.Assert(Describe([0x12, 0x10, 0x79]) == "Alt+Shift+F10");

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

    /// <summary>Aperta o atalho da NVIDIA; false se ele não existe ou o Windows recusou as teclas.</summary>
    public static bool Press(string name)
    {
        if (Hotkey(name) is not { } keys) return false;
        var inputs = new List<Input>();
        foreach (var k in keys) inputs.Add(KeyInput(k, up: false));
        for (int i = keys.Length - 1; i >= 0; i--) inputs.Add(KeyInput(keys[i], up: true));
        // SendInput devolve quantas entraram; 0 com o tamanho do INPUT errado ou com outra janela de admin na frente.
        return SendInput((uint)inputs.Count, inputs.ToArray(), Marshal.SizeOf<Input>()) == inputs.Count;
    }

    static Input KeyInput(int vk, bool up) =>
        new() { Type = 1, Key = new KeybdInput { Vk = (ushort)vk, Scan = (ushort)MapVirtualKey((uint)vk, 0), Flags = up ? 2u : 0 } };

    static byte[]? Binary(string name)
    {
        using var key = Registry.CurrentUser.OpenSubKey(Key);
        return key?.GetValue(name) as byte[];
    }

    [StructLayout(LayoutKind.Sequential)] struct KeybdInput { public ushort Vk, Scan; public uint Flags, Time; public IntPtr Extra; }
    // INPUT do Windows: a união tem o tamanho do MOUSEINPUT (32 bytes no x64); Pad completa.
    [StructLayout(LayoutKind.Sequential)] struct Input { public uint Type; public KeybdInput Key; public long Pad; }

    [DllImport("user32.dll")] static extern uint SendInput(uint count, Input[] inputs, int size);
    [DllImport("user32.dll")] static extern uint MapVirtualKey(uint code, uint mapType);
}
