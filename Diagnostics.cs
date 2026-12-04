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
    public static readonly string CrashFile = Path.Combine(App.DataFolder, "ultimo-erro.txt");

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
            list.Add((island.BackgroundState == "vidro" ? true : null, L.F("Fundo: {0}", L.T(island.BackgroundState))));
            list.Add((island.HotkeyRegistered, island.HotkeyRegistered ? L.T("Atalho Ctrl+Alt+O registrado") : L.T("Ctrl+Alt+O está com outro programa")));
        }
        try
        {
            var media = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
            list.Add((true, L.F("Música (SMTC): {0} player(s) com mídia agora", media.GetSessions().Count)));
        }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or UnauthorizedAccessException) { list.Add((false, L.F("Música (SMTC) indisponível: {0}", ex.Message))); }
        list.Add(CoreAudio.DefaultMeter() != null ? (true, L.T("Saída de áudio padrão encontrada")) : (false, L.T("Sem saída de áudio padrão")));
        var ocr = OcrEngine.AvailableRecognizerLanguages.Select(l => l.LanguageTag).ToList();
        list.Add(ocr.Count > 0 ? (true, "OCR: " + string.Join(", ", ocr)) : (false, L.T("OCR: nenhum idioma instalado no Windows")));
        list.Add(UserNotificationListener.Current.GetAccessStatus() == UserNotificationListenerAccessStatus.Allowed
            ? (true, L.T("Notificações: acesso permitido")) : (false, L.T("Notificações: sem acesso (Privacidade e segurança › Notificações)")));
        list.Add(Nvidia.Available ? (true, L.T("NVIDIA App: atalhos de gravação lidos")) : (null, L.T("NVIDIA App não encontrada (a gravação fica de fora)")));
        int hooks = ClaudeHooks();
        list.Add(hooks >= 6 ? (true, L.F("Claude Code: {0} hooks da Ilha no settings.json", hooks)) : (hooks > 0 ? false : null, hooks > 0 ? L.F("Claude Code: só {0} de 6 hooks da Ilha", hooks) : L.T("Claude Code: hooks da Ilha não instalados")));
        list.Add(DictationOn ? (true, L.T("Ditado do Windows ligado")) : (null, L.T("Ditado do Windows desligado (Privacidade e segurança › Fala)")));
        list.Add(File.Exists(CrashFile)
            ? (false, L.F(SafeMode ? "Último erro: {0} (modo leve agora)" : "Último erro: {0}", string.Join(" — ", File.ReadLines(CrashFile).Take(2))))
            : (true, L.T("Nenhum erro registrado")));
        return list;
    }

    /// <summary>Ditado do Windows (Win+H) ligado: depende do "Reconhecimento de fala online" (privacidade do usuário).</summary>
    public static bool DictationOn
    {
        get
        {
            using var speech = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Speech_OneCore\Settings\OnlineSpeechPrivacy");
            return speech?.GetValue("HasAccepted") is 1;
        }
    }

    static int ClaudeHooks()
    {
        string settings = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".claude", "settings.json");
        try { return File.Exists(settings) ? File.ReadAllText(settings).Split("--claude-hook").Length - 1 : 0; }
        catch (IOException) { return 0; }
    }
}
