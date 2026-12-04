using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows;
using Microsoft.Win32;

namespace Ilha;

/// <summary>
/// Desinstalador, como no Atoll: <c>Ilha.exe --uninstall</c> (também por "Aplicativos instalados" do Windows, onde a cópia
/// instalada se cadastra). Pergunta antes; tira o início com o Windows, só os hooks da Ilha no ~/.claude/settings.json
/// (com cópia de segurança), o cadastro e a pasta do programa. Notas, favoritas e configurações ficam: são do usuário.
/// <c>--uninstall --dry-run</c> só lista o que faria, em %TEMP%\ilha-desinstalar.txt.
/// </summary>
static class Uninstaller
{
    const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\Ilha";
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    static readonly string InstallDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "Ilha");
    static readonly string ClaudeSettings = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".claude", "settings.json");

    static Uninstaller()
    {
        const string sample = """{"hooks":{"PreToolUse":[{"matcher":"Bash","hooks":[{"type":"command","command":"rtk hook claude"}]}],"Stop":[{"hooks":[{"type":"command","command":"\"C:/x/Ilha.exe\" --claude-hook","async":true}]}]},"model":"opus"}""";
        var cleaned = JsonNode.Parse(WithoutIslandHooks(sample)!)!;
        Debug.Assert(cleaned["hooks"]!["Stop"] == null && cleaned["hooks"]!["PreToolUse"] != null && (string?)cleaned["model"] == "opus");
        Debug.Assert(WithoutIslandHooks("""{"hooks":{}}""") == null);
    }

    static bool Installed => string.Equals(Path.GetDirectoryName(Environment.ProcessPath), InstallDir, StringComparison.OrdinalIgnoreCase);

    /// <summary>A cópia instalada se cadastra em "Aplicativos instalados", com o desinstalar apontando para ela.</summary>
    public static void Register()
    {
        if (!Installed) return;
        using var key = Registry.CurrentUser.CreateSubKey(UninstallKey);
        string exe = Environment.ProcessPath!;
        key.SetValue("DisplayName", "Ilha");
        key.SetValue("DisplayIcon", exe);
        key.SetValue("Publisher", Environment.UserName);
        key.SetValue("InstallLocation", InstallDir);
        key.SetValue("UninstallString", $"\"{exe}\" --uninstall");
        key.SetValue("NoModify", 1);
        key.SetValue("NoRepair", 1);
    }

    /// <summary>JSON do settings.json sem os hooks que chamam a Ilha (eventos que ficam vazios saem); null se não há nada da Ilha.</summary>
    internal static string? WithoutIslandHooks(string json)
    {
        if (JsonNode.Parse(json) is not JsonObject root || root["hooks"] is not JsonObject hooks) return null;
        bool changed = false;
        foreach (var (eventName, groups) in hooks.ToList())
        {
            if (groups is not JsonArray list) continue;
            foreach (var group in list.OfType<JsonObject>().ToList())
            {
                if (group["hooks"] is not JsonArray commands) continue;
                foreach (var command in commands.OfType<JsonObject>().Where(IsIsland).ToList()) { commands.Remove(command); changed = true; }
                if (commands.Count == 0) list.Remove(group);
            }
            if (list.Count == 0) hooks.Remove(eventName);
        }
        return changed ? root.ToJsonString(new JsonSerializerOptions { WriteIndented = true }) : null;

        static bool IsIsland(JsonObject hook) =>
            ((string?)hook["command"] ?? "").Contains("Ilha.exe", StringComparison.OrdinalIgnoreCase) &&
            ((string?)hook["command"] ?? "").Contains("--claude-hook", StringComparison.Ordinal);
    }

    public static void Run(bool dryRun)
    {
        var plan = new List<string>();
        using (var run = Registry.CurrentUser.OpenSubKey(RunKey))
            if (run?.GetValue("Ilha") != null) plan.Add(L.T("tirar o início com o Windows"));
        string? cleanedHooks = null;
        try { if (File.Exists(ClaudeSettings)) cleanedHooks = WithoutIslandHooks(File.ReadAllText(ClaudeSettings)); }
        catch (JsonException) { plan.Add(L.T("settings.json do Claude Code não é JSON válido: os hooks ficam (tire à mão)")); }
        if (cleanedHooks != null) plan.Add(L.T("tirar os hooks da Ilha do settings.json do Claude Code (cópia em settings.json.bak-ilha)"));
        using (var cadastro = Registry.CurrentUser.OpenSubKey(UninstallKey))
            if (cadastro != null) plan.Add(L.T("tirar a Ilha de Aplicativos instalados"));
        string shortcut = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "Ilha.lnk");
        if (File.Exists(shortcut)) plan.Add(L.T("apagar o atalho da área de trabalho"));
        if (Installed) plan.Add(L.F("apagar a pasta {0}", InstallDir));
        plan.Add(L.T("ficam: notas, favoritas e configurações (%LOCALAPPDATA%\\Ilha e HKCU\\Software\\Ilha)"));

        if (dryRun)
        {
            File.WriteAllLines(Path.Combine(Path.GetTempPath(), "ilha-desinstalar.txt"), plan);
            return;
        }
        if (MessageBox.Show(L.T("Desinstalar a Ilha?") + "\n\n• " + string.Join("\n• ", plan), "Ilha", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
            return;

        // A ilha aberta segura o exe e a pasta: fecha antes.
        foreach (var other in Process.GetProcessesByName("Ilha").Where(p => p.Id != Environment.ProcessId))
            try { other.Kill(); other.WaitForExit(3000); } catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception) { }
        using (var run = Registry.CurrentUser.OpenSubKey(RunKey, writable: true)) run?.DeleteValue("Ilha", throwOnMissingValue: false);
        if (cleanedHooks != null)
        {
            // Lê de novo depois da confirmação: o que o Claude Code gravou com a pergunta aberta não se perde. Grava num
            // temporário e troca, para uma queda no meio não deixar o settings.json pela metade.
            try
            {
                if (WithoutIslandHooks(File.ReadAllText(ClaudeSettings)) is { } now)
                {
                    File.Copy(ClaudeSettings, ClaudeSettings + ".bak-ilha", overwrite: true);
                    File.WriteAllText(ClaudeSettings + ".tmp-ilha", now);
                    File.Move(ClaudeSettings + ".tmp-ilha", ClaudeSettings, overwrite: true);
                }
            }
            catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException) { /* fica como está: os hooks só não saem */ }
        }
        Registry.CurrentUser.DeleteSubKeyTree(UninstallKey, throwOnMissingSubKey: false);
        if (File.Exists(shortcut)) File.Delete(shortcut);
        // O exe em uso não se apaga: um cmd espera este processo sair e apaga a pasta. Só a pasta da cópia instalada.
        if (Installed)
            Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "cmd.exe"), $"/c ping 127.0.0.1 -n 3 > nul & rmdir /s /q \"{InstallDir}\"") { CreateNoWindow = true, UseShellExecute = false });
        MessageBox.Show(L.T("A Ilha foi desinstalada. Suas notas e configurações ficaram em %LOCALAPPDATA%\\Ilha."), "Ilha");
    }
}
