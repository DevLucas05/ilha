using System.Windows;
using Microsoft.Win32;
using Forms = System.Windows.Forms;

namespace Ilha;

public partial class App : Application
{
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

    /// <summary>%LOCALAPPDATA%\Ilha: notas, favoritas, prateleira, dock, sessões do Claude, login do player, último erro.</summary>
    public static readonly string DataFolder = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Ilha");

    /// <summary>Fecha e abre a ilha de novo (trocar o idioma); a nova espera esta soltar a trava de instância única.</summary>
    public static void Restart()
    {
        System.Diagnostics.Process.Start(Environment.ProcessPath!, "--restart");
        Current.Shutdown();
    }
    Forms.NotifyIcon? _tray;
    Mutex? _single;   // campo: se for coletado pelo GC, outra instância passa a poder abrir

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        // Hook do Claude Code: processo curto, sem janela, antes da trava de instância única.
        // ponytail: ~200 ms por evento porque o WPF já subiu; Main próprio que pula o WPF se pesar (só o PermissionRequest é síncrono)
        // O Claude Code fala UTF-8; Console.In/Out usariam a página OEM do console e os acentos virariam lixo.
        if (e.Args is ["--claude-hook"])
        {
            using var stdin = new System.IO.StreamReader(Console.OpenStandardInput(), new System.Text.UTF8Encoding(false));
            using var stdout = new System.IO.StreamWriter(Console.OpenStandardOutput(), new System.Text.UTF8Encoding(false));
            ClaudeModule.HandleHook(stdin, stdout);
            Shutdown();
            return;
        }
        if (e.Args is ["--codex-notify", var payload]) { ClaudeModule.HandleCodexNotify(payload); Shutdown(); return; }
        if (e.Args is ["--uninstall", ..] ) { Uninstaller.Run(dryRun: e.Args.Contains("--dry-run")); Shutdown(); return; }
        // Fonte e cores da personalização, antes de qualquer módulo criar texto.
        Ui.ApplyTheme();
        Settings.Changed += Ui.ApplyTheme;
#if DEBUG
        // Editor de print com uma imagem qualquer, sem passar pelo recorte: Ilha.exe --editor print.png
        if (e.Args is ["--editor", var shotFile])
        {
            // OnLoad: lê tudo e solta o arquivo (senão o Salvar não consegue regravar por cima).
            var image = new System.Windows.Media.Imaging.BitmapImage();
            image.BeginInit();
            image.UriSource = new Uri(System.IO.Path.GetFullPath(shotFile));
            image.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;
            image.EndInit();
            new ScreenshotEditor(image, shotFile).Show();
            return;
        }
        // Folha dos personagens (cada um em cada emoção), em PNG: Ilha.exe --pets folha.png
        if (e.Args is ["--pets", var sheet])
        {
            PetLayer.RenderSheet(sheet);
            Shutdown();
            return;
        }
        // Personagem próprio importado numa pasta de teste (não mexe no seu) e a folha com ele; quadros e quadros com
        // olhos vão para folha.png.txt. Ilha.exe --pet-import pasta folha.png parado.gif [clique.gif]
        if (e.Args is ["--pet-import", var petFolder, var petSheet, var still, .. var petClick])
        {
            PetImage.Folder = petFolder;
            var watch = System.Diagnostics.Stopwatch.StartNew();
            var (frames, withEyes) = PetImage.Import(still, petClick.FirstOrDefault());
            System.IO.File.WriteAllText(petSheet + ".txt", $"{frames} quadros, {withEyes} com olhos, {watch.ElapsedMilliseconds} ms");
            PetLayer.RenderSheet(petSheet);
            Shutdown();
            return;
        }
        // Janela de Configurações inteira num PNG (com a ilha aberta, para a lista de abas). Ilha.exe --render-settings saida.png
        if (e.Args is ["--render-settings", var settingsOut])
        {
            new IslandWindow(Modules()).Show();
            SettingsWindow.RenderToFile(settingsOut);
            return;
        }
        // Fila do Permitir/Negar com cliques simulados (sem hook nem pipe). Ilha.exe --permission-probe saida.txt
        if (e.Args is ["--permission-probe", var permissionOut])
        {
            var modules = Modules();
            new IslandWindow(modules).Show();   // o pedido só entra com uma ilha visível
            Dispatcher.InvokeAsync(async () =>
            {
                System.IO.File.WriteAllLines(permissionOut, await modules.OfType<ClaudePermissionModule>().Single().Probe());
                Shutdown();
            });
            return;
        }
        // Site no player (aba Player), no mudo: título, DRM e sessão no controle de mídia. Ilha.exe --web-probe saida.txt url [args do Edge]
        if (e.Args is ["--web-probe", var probeOut, var probeUrl, .. var edgeArgs])
        {
            PlayerWindow.Probe(probeOut, probeUrl, string.Join(" ", edgeArgs));
            return;
        }
        // Teste visual: a ilha fica fora das capturas de tela (vidro), então desenha a si mesma num PNG e fecha.
        // Ilha.exe --render saida.png [--page Claude] [--play a.mp3 b.mp3 (no mudo, até o fim)]; ignora a trava de instância única.
        if (Array.IndexOf(e.Args, "--render") is var r and >= 0)
        {
            int p = Array.IndexOf(e.Args, "--page"), play = Array.IndexOf(e.Args, "--play");
            var modules = Modules();
            if (play >= 0) _ = modules.OfType<PlayerModule>().Single().Play(e.Args[(play + 1)..], muted: true);
            var test = new IslandWindow(modules);
            test.Show();
            test.RenderToFile(e.Args[r + 1], p >= 0 ? e.Args[p + 1] : null);
            return;
        }
        // Desempenho da ilha normal, uma tabela por minuto (Profiler.cs). Ilha.exe --profile saida.txt
        if (e.Args is ["--profile", var profileOut]) Profiler.Start(profileOut);
#endif
        // Erro que derruba a ilha fica anotado: diagnóstico e modo leve na próxima abertura.
        DispatcherUnhandledException += (_, ex) => Diagnostics.LogCrash(ex.Exception);
        AppDomain.CurrentDomain.UnhandledException += (_, ex) => { if (ex.ExceptionObject is Exception crash) Diagnostics.LogCrash(crash); };
        // Uma ilha só: o atalho clicado com a ilha já aberta (pelo início do Windows) não abre outra.
        // --restart (trocar o idioma): espera até 10 s a instância anterior fechar e soltar a trava.
        bool first = false;
        for (int i = 0, tries = e.Args is ["--restart"] ? 50 : 1; i < tries && !first; i++)
        {
            _single?.Dispose();   // o identificador aberto manteria a trava viva para sempre
            _single = new Mutex(true, @"Local\Ilha", out first);
            if (!first && i + 1 < tries) Thread.Sleep(200);
        }
        if (!first) { Shutdown(); return; }
        Uninstaller.Register();   // a cópia instalada aparece em "Aplicativos instalados", com o desinstalar
        var island = new IslandWindow(Modules());
        island.Show();
        Widgets.Start();   // os widgets de área de trabalho salvos
        // Pincel da personalização num ResourceDictionary ou Style é congelado pelo WPF: a troca de cor derrubaria a ilha.
        System.Diagnostics.Debug.Assert(!Ui.Text.IsFrozen && !Ui.Dim.IsFrozen && !Ui.Accent.IsFrozen);
        _tray = new Forms.NotifyIcon
        {
            Icon = System.Drawing.Icon.ExtractAssociatedIcon(Environment.ProcessPath!),
            Text = "Ilha",
            ContextMenuStrip = TrayMenu(island),
            Visible = true,
        };
        if (Diagnostics.SafeMode)
            _tray.ShowBalloonTip(8000, L.T("Ilha em modo leve"), L.T("A última abertura caiu com erro; desta vez sem o vidro. Detalhes em Configurações › Diagnóstico."), Forms.ToolTipIcon.Warning);
    }

    // A ordem define a ordem das abas e, dentro de cada aba, a ordem das views.
    static IIslandModule[] Modules() =>
    [
        new ClaudePermissionModule(), new MusicModule(), new ClaudeModule(), new TimerModule(), new DownloadsModule(), new MicCameraModule(), new BluetoothModule(),
        new SystemModule(), new VolumeModule(), new KeyboardModule(), new AgentModule(), new ControlsModule(), new MixerModule(), new QuickActionsModule(), new ClipboardModule(), new ShelfModule(), new DockModule(), new NotificationsModule(), new PlayerModule(), new WeatherModule(), new NotesModule(), new AppearanceModule(), new ClockModule(),
    ];

    Forms.ContextMenuStrip TrayMenu(IslandWindow island)
    {
        var startup = new Forms.ToolStripMenuItem(L.T("Iniciar com o Windows")) { Checked = StartsWithWindows, CheckOnClick = true };
        startup.CheckedChanged += (_, _) => StartsWithWindows = startup.Checked;
        var locked = new Forms.ToolStripMenuItem(L.T("Travar posição")) { Checked = island.PositionLocked, CheckOnClick = true };
        locked.CheckedChanged += (_, _) => island.PositionLocked = locked.Checked;
        var hidden = new Forms.ToolStripMenuItem(L.T("Esconder a ilha")) { CheckOnClick = true };
        hidden.CheckedChanged += (_, _) => island.UserHidden = hidden.Checked;
        island.HiddenChanged += () => hidden.Checked = island.UserHidden;
        var menu = new Forms.ContextMenuStrip();
        // As mesmas opções abrem pelo botão direito dentro da própria ilha.
        island.MenuItems = () => menu.Items.Cast<Forms.ToolStripItem>().Select(i => i is Forms.ToolStripMenuItem m
            ? (m.Text ?? "", m.CheckOnClick ? m.Checked : (bool?)null, (Action?)m.PerformClick)
            : ("", null, null));
        menu.Items.Add(hidden);
        menu.Items.Add(L.T("Centralizar no topo"), null, (_, _) => island.CenterOnTop());
        menu.Items.Add(locked);
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add(L.T("Configurações…"), null, (_, _) => SettingsWindow.ShowOrFocus());
        menu.Items.Add(startup);
        menu.Items.Add(L.T("Sair"), null, (_, _) => Shutdown());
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
