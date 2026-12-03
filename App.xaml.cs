using System.Windows;
using Microsoft.Win32;
using Forms = System.Windows.Forms;

namespace Ilha;

public partial class App : Application
{
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    Forms.NotifyIcon? _tray;
    Mutex? _single;   // campo: se for coletado pelo GC, outra instância passa a poder abrir

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        // Hook do Claude Code: processo curto, sem janela, antes da trava de instância única.
        // ponytail: ~200 ms por evento porque o WPF já subiu; Main próprio que pula o WPF se pesar (hooks são async)
        if (e.Args is ["--claude-hook"]) { ClaudeModule.HandleHook(Console.In); Shutdown(); return; }
        // Uma ilha só: o atalho clicado com a ilha já aberta (pelo início do Windows) não abre outra.
        _single = new Mutex(true, @"Local\Ilha", out bool first);
        if (!first) { Shutdown(); return; }
        new IslandWindow([new MusicModule(), new ClaudeModule(), new TimerModule(), new MicCameraModule(), new BluetoothModule(), new SystemModule(), new VolumeModule(), new AgentModule()]).Show();
        _tray = new Forms.NotifyIcon
        {
            Icon = System.Drawing.Icon.ExtractAssociatedIcon(Environment.ProcessPath!),
            Text = "Ilha",
            ContextMenuStrip = TrayMenu(),
            Visible = true,
        };
    }

    Forms.ContextMenuStrip TrayMenu()
    {
        var startup = new Forms.ToolStripMenuItem("Iniciar com o Windows") { Checked = StartsWithWindows, CheckOnClick = true };
        startup.CheckedChanged += (_, _) => StartsWithWindows = startup.Checked;
        var menu = new Forms.ContextMenuStrip();
        menu.Items.Add(startup);
        menu.Items.Add("Sair", null, (_, _) => Shutdown());
        return menu;
    }

    // Grava o caminho do exe que está rodando: ligue pela cópia publicada, não pela do `dotnet run`.
    static bool StartsWithWindows
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey);
            return key?.GetValue("Ilha") != null;
        }
        set
        {
            using var key = Registry.CurrentUser.CreateSubKey(RunKey);
            if (value) key.SetValue("Ilha", $"\"{Environment.ProcessPath}\"");
            else key.DeleteValue("Ilha", throwOnMissingValue: false);
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _tray?.Dispose();   // sem isso o ícone fica na bandeja até o mouse passar por cima
        base.OnExit(e);
    }
}
