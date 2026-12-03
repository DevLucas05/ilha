using System.IO;
using System.Windows;
using Microsoft.Win32;
using Windows.Media.Control;
using Windows.Media.Ocr;
using Windows.UI.Notifications.Management;

namespace Ilha;

/// <summary>
/// Diagnóstico e modo seguro, como no Atoll. Erro que derruba a ilha fica em %LOCALAPPDATA%\Ilha\ultimo-erro.txt; se ela
/// abrir de novo até 10 min depois, começa em modo leve (sem o vidro, a parte mais pesada) e avisa na bandeja.
/// A tela de Configurações confere, item a item, o que funciona nesta máquina.
/// </summary>
static class Diagnostics
{
    public static readonly string CrashFile = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Ilha", "ultimo-erro.txt");

    /// <summary>A última abertura caiu com erro há pouco: ilha sem vidro desta vez.</summary>
    public static bool SafeMode { get; } = File.Exists(CrashFile) && DateTime.Now - File.GetLastWriteTime(CrashFile) < TimeSpan.FromMinutes(10);

    public static void LogCrash(Exception ex)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(CrashFile)!);
            File.WriteAllText(CrashFile, $"{DateTime.Now:dd/MM/yyyy HH:mm:ss}\n{ex}");
        }
        catch (IOException) { /* sem disco: não há o que fazer */ }
    }

    /// <summary>Uma linha por item: ok = true (funciona), false (não funciona), null (só informação).</summary>
    public static async Task<List<(bool? Ok, string Text)>> CheckAsync()
    {
        var island = Application.Current.Windows.OfType<IslandWindow>().FirstOrDefault();
        var list = new List<(bool?, string)> { (null, $"Windows {Environment.OSVersion.Version}, .NET {Environment.Version}") };
        if (island != null)
        {
            list.Add((island.BackgroundState == "vidro" ? true : null, "Fundo: " + island.BackgroundState));
            list.Add((island.HotkeyRegistered, island.HotkeyRegistered ? "Atalho Ctrl+Alt+O registrado" : "Ctrl+Alt+O está com outro programa"));
        }
        try
        {
            var media = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
            list.Add((true, $"Música (SMTC): {media.GetSessions().Count} player(s) com mídia agora"));
        }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or UnauthorizedAccessException) { list.Add((false, "Música (SMTC) indisponível: " + ex.Message)); }
        list.Add(CoreAudio.DefaultMeter() != null ? (true, "Saída de áudio padrão encontrada") : (false, "Sem saída de áudio padrão"));
        var ocr = OcrEngine.AvailableRecognizerLanguages.Select(l => l.LanguageTag).ToList();
        list.Add(ocr.Count > 0 ? (true, "OCR: " + string.Join(", ", ocr)) : (false, "OCR: nenhum idioma instalado no Windows"));
        list.Add(UserNotificationListener.Current.GetAccessStatus() == UserNotificationListenerAccessStatus.Allowed
            ? (true, "Notificações: acesso permitido") : (false, "Notificações: sem acesso (Privacidade e segurança › Notificações)"));
        list.Add(Nvidia.Available ? (true, "NVIDIA App: atalhos de gravação lidos") : (null, "NVIDIA App não encontrada (a gravação fica de fora)"));
        int hooks = ClaudeHooks();
        list.Add(hooks >= 6 ? (true, $"Claude Code: {hooks} hooks da Ilha no settings.json") : (hooks > 0 ? false : null, hooks > 0 ? $"Claude Code: só {hooks} de 6 hooks da Ilha" : "Claude Code: hooks da Ilha não instalados"));
        using (var speech = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Speech_OneCore\Settings\OnlineSpeechPrivacy"))
            list.Add(speech?.GetValue("HasAccepted") is 1 ? (true, "Ditado do Windows ligado") : (null, "Ditado do Windows desligado (Privacidade e segurança › Fala)"));
        list.Add(File.Exists(CrashFile)
            ? (false, "Último erro: " + string.Join(" — ", File.ReadLines(CrashFile).Take(2)) + (SafeMode ? " (modo leve agora)" : ""))
            : (true, "Nenhum erro registrado"));
        return list;
    }

    static int ClaudeHooks()
    {
        string settings = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".claude", "settings.json");
        try { return File.Exists(settings) ? File.ReadAllText(settings).Split("--claude-hook").Length - 1 : 0; }
        catch (IOException) { return 0; }
    }
}
