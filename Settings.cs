using System.Collections.Concurrent;
using System.Diagnostics;
using Microsoft.Win32;

namespace Ilha;

/// <summary>Configurações da tela de Configurações, em HKCU\Software\Ilha. Changed avisa a ilha para aplicar na hora.</summary>
static class Settings
{
    /// <summary>Chave da ilha no registro (HKCU): configurações, posição, clima, Não perturbe, widgets.</summary>
    public const string Key = @"Software\Ilha";

    public static event Action? Changed;

    public static int OpenDelayMs { get => Get("OpenDelayMs", 200); set => Set("OpenDelayMs", value); }
    public static int CloseDelayMs { get => Get("CloseDelayMs", 400); set => Set("CloseDelayMs", value); }
    public static int ScalePercent { get => Math.Clamp(Get("ScalePercent", 100), 80, 130); set => Set("ScalePercent", value); }
    public static bool PerAppPosition { get => Get("PerAppPosition", 0) == 1; set => Set("PerAppPosition", value ? 1 : 0); }
    /// <summary>Com mais de um monitor: a ilha vai para o monitor onde está o cursor.</summary>
    public static bool FollowCursor { get => Get("FollowCursor", 0) == 1; set => Set("FollowCursor", value ? 1 : 0); }

    /// <summary>Programas (nome do processo, sem .exe) em que a ilha some, além da tela cheia.</summary>
    public static string[] HideIn
    {
        get => Get("HideIn", "").Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        set => Set("HideIn", string.Join(", ", value));
    }

    /// <summary>Ordem das abas (nomes); as que faltam vão no fim, na ordem dos módulos.</summary>
    public static string[] PageOrder { get => Get("PageOrder", "").Split('|', StringSplitOptions.RemoveEmptyEntries); set => Set("PageOrder", string.Join("|", value)); }
    /// <summary>Abas escondidas (os módulos delas seguem funcionando na compacta).</summary>
    public static string[] HiddenPages { get => Get("HiddenPages", "").Split('|', StringSplitOptions.RemoveEmptyEntries); set => Set("HiddenPages", string.Join("|", value)); }
    /// <summary>Sem nada acontecendo e sem o mouse por perto, a compacta fica quase transparente.</summary>
    public static bool IdleFade { get => Get("IdleFade", 0) == 1; set => Set("IdleFade", value ? 1 : 0); }

    // ---- aparência (cores em 0xRRGGBB)

    public static string FontName { get => Get("FontName", "Segoe UI Variable Text"); set => Set("FontName", value); }
    public static int TextColor { get => Get("TextColor", 0xF5F5F5); set => Set("TextColor", value); }
    public static int AccentColor { get => Get("AccentColor", 0xF5F5F5); set => Set("AccentColor", value); }
    public static int BackgroundColor { get => Get("BackgroundColor", 0x000000); set => Set("BackgroundColor", value); }
    /// <summary>Fundo de cor sólida em vez do vidro (também não copia a tela, então gasta menos).</summary>
    public static bool SolidBackground { get => Get("SolidBackground", 0) == 1; set => Set("SolidBackground", value ? 1 : 0); }

    /// <summary>
    /// Vidro com desfoque mesmo com o Replay/Overlay da NVIDIA ligado: a ilha sai das capturas e a NVIDIA
    /// pode parar de gravar. Desligado (padrão), ela fica translúcida sem desfoque e aparece nas gravações.
    /// </summary>
    public static bool ForceGlass { get => Get("ForceGlass", 0) == 1; set => Set("ForceGlass", value ? 1 : 0); }

    /// <summary>Animar a ilha mesmo com as animações do Windows desligadas (o padrão segue o Windows).</summary>
    public static bool AlwaysAnimate { get => Get("AlwaysAnimate", 0) == 1; set => Set("AlwaysAnimate", value ? 1 : 0); }

    /// <summary>Forma flutuante (pílula solta do topo, cantos todos redondos) em vez do entalhe.</summary>
    public static bool Floating { get => Get("Floating", 0) == 1; set => Set("Floating", value ? 1 : 0); }

    /// <summary>Aura: a borda da ilha acende com o som que está tocando (ligada por padrão).</summary>
    public static bool Aura { get => Get("Aura", 1) == 1; set => Set("Aura", value ? 1 : 0); }

    /// <summary>Brilho: um núcleo de luz na cor de destaque respira dentro da ilha (ligado por padrão).</summary>
    public static bool Glow { get => Get("Glow", 1) == 1; set => Set("Glow", value ? 1 : 0); }

    /// <summary>Estações animadas dentro da ilha compacta (ligadas por padrão).</summary>
    public static bool Seasons { get => Get("Seasons", 1) == 1; set => Set("Seasons", value ? 1 : 0); }

    /// <summary>Foto de fundo da ilha (caminho do arquivo; "" = vidro ou sólido), com uma película da cor de fundo por cima.</summary>
    public static string BackgroundImage { get => Get("BackgroundImage", ""); set => Set("BackgroundImage", value); }

    /// <summary>Física líquida: a compacta estica na direção do arraste e balança ao parar (ligada por padrão).</summary>
    public static bool Liquid { get => Get("Liquid", 1) == 1; set => Set("Liquid", value ? 1 : 0); }

    /// <summary>Personagem ao lado da ilha compacta: "" (nenhum, o padrão), "Bolinha" ou "Gato".</summary>
    public static string Pet { get => Get("Pet", ""); set => Set("Pet", value); }

    /// <summary>Idioma dos textos (L.Available): "pt" (padrão) ou "en"; vale ao reabrir a ilha.</summary>
    public static string Language { get => Get("Language", "pt"); set => Set("Language", value); }

    /// <summary>Cidade do clima: "latitude|longitude|nome" (latitude e longitude com ponto).</summary>
    public static string WeatherPlace { get => Get("WeatherPlace", ""); set => Set("WeatherPlace", value); }

    /// <summary>Hemisfério sul? Pela latitude da cidade do clima; sem cidade, sul (português do Brasil).</summary>
    public static bool Southern => WeatherPlace.Split('|') is [var lat, ..] && double.TryParse(lat, System.Globalization.CultureInfo.InvariantCulture, out var l) ? l < 0 : true;

    static readonly string[] Appearance = ["FontName", "TextColor", "AccentColor", "BackgroundColor", "SolidBackground", "ForceGlass", "AlwaysAnimate", "Floating", "Aura", "Glow", "Seasons", "Pet", "Liquid", "BackgroundImage"];

    public static void ResetAppearance()
    {
        using (var key = Registry.CurrentUser.CreateSubKey(Key))
            foreach (var name in Appearance) key.DeleteValue(name, throwOnMissingValue: false);
        Cache.Clear();
        Changed?.Invoke();
    }

    /// <summary>Nome do processo da janela em primeiro plano (sem .exe), ou "" se não der para saber.</summary>
    public static string ForegroundProcess()
    {
        Native.GetWindowThreadProcessId(Native.GetForegroundWindow(), out uint pid);
        // Guardado pelo PID: a ilha pergunta a cada segundo, e GetProcessById percorre a lista de processos do sistema.
        if (pid == _foregroundPid) return _foregroundName;
        try { _foregroundName = pid == 0 ? "" : Process.GetProcessById((int)pid).ProcessName; }
        catch (ArgumentException) { _foregroundName = ""; }
        _foregroundPid = pid;
        return _foregroundName;
    }

    static uint _foregroundPid = uint.MaxValue;
    static string _foregroundName = "";

    // Lidas do registro uma vez e guardadas: algumas são pedidas a cada segundo (esconder em apps, hemisfério,
    // ocioso, seguir o cursor). Toda escrita passa por Set ou ResetAppearance, que esquecem o valor guardado.
    static readonly ConcurrentDictionary<string, object?> Cache = new();

    static T Get<T>(string name, T fallback) =>
        Cache.GetOrAdd(name, static n => { using var key = Registry.CurrentUser.OpenSubKey(Key); return key?.GetValue(n); }) is T v ? v : fallback;

    static void Set(string name, object value)
    {
        using (var key = Registry.CurrentUser.CreateSubKey(Key)) key.SetValue(name, value);
        Cache.TryRemove(name, out _);
        Changed?.Invoke();
    }
}
