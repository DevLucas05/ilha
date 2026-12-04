using System.Runtime.InteropServices;

namespace Ilha;

static class Native
{
    const int GWL_EXSTYLE = -20, WS_EX_TOOLWINDOW = 0x80, WS_EX_NOACTIVATE = 0x08000000;
    public const int VK_ESCAPE = 0x1B;

    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")] static extern int GetWindowLong(IntPtr hwnd, int index);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongW")] static extern int SetWindowLong(IntPtr hwnd, int index, int value);
    [DllImport("user32.dll")] static extern short GetAsyncKeyState(int vk);
    [DllImport("shell32.dll")] static extern int SHQueryUserNotificationState(out int state);
    [DllImport("user32.dll")] static extern bool SetWindowDisplayAffinity(IntPtr hwnd, uint affinity);
    [DllImport("user32.dll")] static extern bool GetWindowDisplayAffinity(IntPtr hwnd, out uint affinity);

    /// <summary>
    /// Fora (true) ou dentro (false) de prints, compartilhamento de tela e gravações (WDA_EXCLUDEFROMCAPTURE, Windows 10
    /// 2004+): fora, o vidro não copia a própria ilha. false se o Windows não aceitou.
    /// </summary>
    public static bool ExcludeFromCapture(IntPtr hwnd, bool exclude) => SetWindowDisplayAffinity(hwnd, exclude ? 0x11u : 0);

    public static bool ExcludedFromCapture(IntPtr hwnd) => GetWindowDisplayAffinity(hwnd, out uint affinity) && affinity == 0x11;

    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);
    [DllImport("dwmapi.dll")] static extern int DwmFlush();

    /// <summary>Tira a janela da tela (true) sem escondê-la para o WPF (DWMWA_CLOAK); sumindo, espera a tela recompor.</summary>
    public static void Cloak(IntPtr hwnd, bool cloak)
    {
        int value = cloak ? 1 : 0;
        DwmSetWindowAttribute(hwnd, 13 /* DWMWA_CLOAK */, ref value, sizeof(int));
        if (cloak) DwmFlush();
    }

    /// <summary>Avisa no evento quando a chave muda (assíncrono: um aviso por chamada, então cada aviso arma o próximo).</summary>
    [DllImport("advapi32.dll")]
    public static extern int RegNotifyChangeKeyValue(Microsoft.Win32.SafeHandles.SafeRegistryHandle key, bool subtree, uint filter, Microsoft.Win32.SafeHandles.SafeWaitHandle notify, bool async);

    [StructLayout(LayoutKind.Sequential)] struct LastInputInfo { public uint Size, Time; }
    [DllImport("user32.dll")] static extern bool GetLastInputInfo(ref LastInputInfo info);

    /// <summary>Milissegundos desde a última tecla ou movimento de mouse, em qualquer programa.</summary>
    public static long IdleMilliseconds()
    {
        var info = new LastInputInfo { Size = (uint)Marshal.SizeOf<LastInputInfo>() };
        return GetLastInputInfo(ref info) ? (uint)Environment.TickCount - info.Time : long.MaxValue;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct ShFileInfo
    {
        public IntPtr Icon; public int IconIndex; public uint Attributes;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string DisplayName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)] public string TypeName;
    }
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern IntPtr SHGetFileInfo(string path, uint attributes, ref ShFileInfo info, uint size, uint flags);
    [DllImport("user32.dll")] static extern bool DestroyIcon(IntPtr icon);

    /// <summary>
    /// Ícone do Windows (32 px) de um arquivo, atalho ou pasta, como no Explorador e sem a setinha de atalho
    /// (o Icon.ExtractAssociatedIcon põe a seta). null se o Shell não deu ícone.
    /// </summary>
    public static System.Windows.Media.ImageSource? FileIcon(string path)
    {
        // Atalho: o Windows embute a seta no ícone do .lnk. Usa o ícone para onde ele aponta (IconLocation) ou o do
        // programa de destino. O destino sozinho engana (Discord aponta para o Update.exe), por isso o IconLocation vem antes.
        if (path.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase) && LinkIcon(path) is { } link && System.IO.File.Exists(link.File))
        {
            var large = new IntPtr[1];
            if (ExtractIconEx(link.File, link.Index, large, IntPtr.Zero, 1) > 0 && large[0] != IntPtr.Zero) return IconImage(large[0]);
        }
        var info = new ShFileInfo();
        if (SHGetFileInfo(path, 0, ref info, (uint)Marshal.SizeOf<ShFileInfo>(), 0x100 /* SHGFI_ICON, grande */) == IntPtr.Zero || info.Icon == IntPtr.Zero) return null;
        return IconImage(info.Icon);
    }

    static System.Windows.Media.ImageSource IconImage(IntPtr icon)
    {
        try
        {
            var image = System.Windows.Interop.Imaging.CreateBitmapSourceFromHIcon(icon, System.Windows.Int32Rect.Empty, System.Windows.Media.Imaging.BitmapSizeOptions.FromEmptyOptions());
            image.Freeze();
            return image;
        }
        finally { DestroyIcon(icon); }
    }

    // Lê o atalho pelo WScript.Shell (COM do próprio Windows): IconLocation "arquivo,índice", senão o destino.
    static (string File, int Index)? LinkIcon(string link)
    {
        try
        {
            dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell")!)!;
            dynamic shortcut = shell.CreateShortcut(link);
            string location = Environment.ExpandEnvironmentVariables((string)shortcut.IconLocation ?? "");
            int comma = location.LastIndexOf(',');
            string iconFile = comma > 0 ? location[..comma] : location;
            if (iconFile.Length > 0 && System.IO.File.Exists(iconFile))
                return (iconFile, comma > 0 && int.TryParse(location[(comma + 1)..], out int i) ? i : 0);
            string target = Environment.ExpandEnvironmentVariables((string)shortcut.TargetPath ?? "");
            return target.Length > 0 ? (target, 0) : null;
        }
        catch (COMException) { return null; }
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern uint ExtractIconEx(string file, int index, IntPtr[] large, IntPtr small, uint count);

    [StructLayout(LayoutKind.Sequential)] struct KeybdInput { public ushort Vk, Scan; public uint Flags, Time; public IntPtr Extra; }
    // INPUT do Windows: a união tem o tamanho do MOUSEINPUT (32 bytes no x64); Pad completa.
    [StructLayout(LayoutKind.Sequential)] struct Input { public uint Type; public KeybdInput Key; public long Pad; }
    [DllImport("user32.dll")] static extern uint SendInput(uint count, Input[] inputs, int size);
    [DllImport("user32.dll")] static extern uint MapVirtualKey(uint code, uint mapType);

    /// <summary>
    /// Aperta um atalho (modificadores primeiro, ex.: Alt+F10, Win+H) como se fosse o teclado. Com scan code: a NVIDIA
    /// ignora tecla simulada sem ele. false se o Windows recusou (programa de administrador na frente).
    /// </summary>
    public static bool SendChord(params int[] keys)
    {
        var inputs = new List<Input>();
        foreach (var k in keys) inputs.Add(KeyInput(k, up: false));
        for (int i = keys.Length - 1; i >= 0; i--) inputs.Add(KeyInput(keys[i], up: true));
        return SendInput((uint)inputs.Count, inputs.ToArray(), Marshal.SizeOf<Input>()) == inputs.Count;
    }

    // Teclas Windows (0x5B/0x5C) são "estendidas": sem a marca, o Windows não as reconhece como Win.
    static Input KeyInput(int vk, bool up) => new()
    {
        Type = 1,
        Key = new KeybdInput { Vk = (ushort)vk, Scan = (ushort)MapVirtualKey((uint)vk, 0), Flags = (up ? 2u : 0) | (vk is 0x5B or 0x5C ? 1u : 0) },
    };

    [DllImport("shell32.dll")] static extern int SHGetKnownFolderPath(ref Guid id, uint flags, IntPtr token, out IntPtr path);

    /// <summary>Pasta conhecida do Windows (FOLDERID_*), onde o usuário a pôs; null se não houver.</summary>
    public static string? KnownFolder(string folderId)
    {
        var id = new Guid(folderId);
        if (SHGetKnownFolderPath(ref id, 0, IntPtr.Zero, out var path) != 0) return null;
        try { return Marshal.PtrToStringUni(path); }
        finally { Marshal.FreeCoTaskMem(path); }
    }

    /// <summary>Pasta Downloads do usuário (FOLDERID_Downloads); null se não houver.</summary>
    public static string? DownloadsFolder() => KnownFolder("374DE290-123F-4565-9164-39C4925E467B");

    // ---- capa embutida numa música, pelo leitor de propriedades do Windows (MP3, M4A, FLAC, WMA). Não pela miniatura:
    // com "Sempre mostrar ícones, nunca miniaturas" ligado no Explorador, a miniatura vem sempre como ícone.

    [StructLayout(LayoutKind.Sequential)] struct PropKey { public Guid Fmt; public int Pid; }
    [StructLayout(LayoutKind.Sequential)] struct PropVariant { public ushort Vt, R1, R2, R3; public IntPtr P, P2; }

    [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IPropertyStore
    {
        void GetCount(out uint count);
        void GetAt(uint index, out PropKey key);
        void GetValue(ref PropKey key, out PropVariant value);
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = false)]
    static extern void SHGetPropertyStoreFromParsingName(string path, IntPtr bc, int flags, ref Guid iid, out IPropertyStore store);
    [DllImport("ole32.dll")] static extern int PropVariantClear(ref PropVariant value);

    /// <summary>Os bytes da capa (JPEG ou PNG) guardada nas tags da música; null se não tiver ou não der para ler.</summary>
    public static byte[]? EmbeddedCover(string path)
    {
        IPropertyStore store;
        var iid = typeof(IPropertyStore).GUID;
        try { SHGetPropertyStoreFromParsingName(path, IntPtr.Zero, 0 /* GPS_DEFAULT */, ref iid, out store); }
        catch (COMException) { return null; }   // tipo de arquivo sem leitor de propriedades
        var key = new PropKey { Fmt = new Guid("F29F85E0-4FF9-1068-AB91-08002B27B3D9"), Pid = 27 };   // PKEY_ThumbnailStream
        var value = default(PropVariant);
        try
        {
            store.GetValue(ref key, out value);
            if (value.Vt != 0x42 /* VT_STREAM */) return null;
            var stream = (System.Runtime.InteropServices.ComTypes.IStream)Marshal.GetObjectForIUnknown(value.P);
            using var all = new System.IO.MemoryStream();
            var buffer = new byte[65536];
            var read = Marshal.AllocHGlobal(4);
            try
            {
                for (int n; ; all.Write(buffer, 0, n))
                {
                    stream.Read(buffer, buffer.Length, read);
                    if ((n = Marshal.ReadInt32(read)) == 0) break;
                }
            }
            finally { Marshal.FreeHGlobal(read); }
            return all.ToArray();
        }
        catch (COMException) { return null; }
        finally { PropVariantClear(ref value); Marshal.ReleaseComObject(store); }
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct WinRect { public int Left, Top, Right, Bottom; }

    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr hwnd, out WinRect rect);

    /// <summary>Retângulo da janela em pixels físicos da tela.</summary>
    public static WinRect WindowRect(IntPtr hwnd) { GetWindowRect(hwnd, out var r); return r; }

    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int cx, int cy, uint flags);

    /// <summary>Move a janela num passo só (pixels físicos), sem mudar tamanho, ordem nem foco.</summary>
    public static void Move(IntPtr hwnd, int x, int y) =>
        SetWindowPos(hwnd, IntPtr.Zero, x, y, 0, 0, 0x0001 /* NOSIZE */ | 0x0004 /* NOZORDER */ | 0x0010 /* NOACTIVATE */);

    /// <summary>
    /// Jogo, vídeo ou apresentação em tela cheia na frente: QUNS_BUSY (2), QUNS_RUNNING_D3D_FULL_SCREEN (3)
    /// ou QUNS_PRESENTATION_MODE (4).
    /// </summary>
    public static bool FullscreenInFront() => SHQueryUserNotificationState(out int s) == 0 && s is 2 or 3 or 4;

    /// <summary>Atrás de todas as outras janelas (os widgets de área de trabalho).</summary>
    public static void SendToBack(IntPtr hwnd) =>
        SetWindowPos(hwnd, new IntPtr(1) /* HWND_BOTTOM */, 0, 0, 0, 0, 0x0001 /* NOSIZE */ | 0x0002 /* NOMOVE */ | 0x0010 /* NOACTIVATE */);

    /// <summary>Fora do Alt+Tab e da barra de tarefas, mas pegando o foco normalmente (widgets).</summary>
    public static void SetToolWindow(IntPtr hwnd) =>
        SetWindowLong(hwnd, GWL_EXSTYLE, GetWindowLong(hwnd, GWL_EXSTYLE) | WS_EX_TOOLWINDOW);

    /// <summary>Clicar na janela não tira o foco do app em uso, e ela fica fora do Alt+Tab.</summary>
    public static void NoActivate(IntPtr hwnd) =>
        SetWindowLong(hwnd, GWL_EXSTYLE, GetWindowLong(hwnd, GWL_EXSTYLE) | WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW);

    /// <summary>Liga ou desliga só o WS_EX_NOACTIVATE: desligado enquanto um campo de texto da ilha precisa do teclado.</summary>
    public static void SetNoActivate(IntPtr hwnd, bool on)
    {
        int ex = GetWindowLong(hwnd, GWL_EXSTYLE);
        SetWindowLong(hwnd, GWL_EXSTYLE, on ? ex | WS_EX_NOACTIVATE : ex & ~WS_EX_NOACTIVATE);
    }

    [DllImport("user32.dll")] static extern bool RegisterHotKey(IntPtr hwnd, int id, uint modifiers, uint vk);

    /// <summary>Atalho global Ctrl+Alt+tecla (sem repetir ao segurar). false se outro programa já o tem.</summary>
    public static bool RegisterCtrlAltHotKey(IntPtr hwnd, int id, char key) =>
        RegisterHotKey(hwnd, id, 0x0001 /* ALT */ | 0x0002 /* CONTROL */ | 0x4000 /* NOREPEAT */, key);

    public const int WM_HOTKEY = 0x0312;

    /// <summary>WS_EX_TRANSPARENT: todo clique e movimento do mouse atravessa a janela (ilha cedendo ao cursor).</summary>
    public static void SetClickThrough(IntPtr hwnd, bool on)
    {
        int ex = GetWindowLong(hwnd, GWL_EXSTYLE);
        SetWindowLong(hwnd, GWL_EXSTYLE, on ? ex | 0x20 : ex & ~0x20);
    }

    [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint processId);
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr hwnd);

    /// <summary>A tecla está pressionada agora, em qualquer app (a ilha nunca tem foco).</summary>
    public static bool KeyDown(int vk) => (GetAsyncKeyState(vk) & 0x8000) != 0;

    public static bool MouseDown() => KeyDown(0x01) || KeyDown(0x02);

    [DllImport("kernel32.dll")] static extern bool GetSystemTimes(out long idle, out long kernel, out long user);

    /// <summary>Tempo ocioso e total de CPU desde o boot (o tempo de kernel já inclui o ocioso).</summary>
    public static (ulong Idle, ulong Total) CpuTimes()
    {
        GetSystemTimes(out long idle, out long kernel, out long user);
        return ((ulong)idle, (ulong)(kernel + user));
    }

    [StructLayout(LayoutKind.Sequential)]
    struct MemoryStatusEx
    {
        public uint Length, MemoryLoad;
        public ulong TotalPhys, AvailPhys, TotalPageFile, AvailPageFile, TotalVirtual, AvailVirtual, AvailExtendedVirtual;
    }

    [DllImport("kernel32.dll")] static extern bool GlobalMemoryStatusEx(ref MemoryStatusEx status);

    /// <summary>% da memória física em uso.</summary>
    public static int MemoryLoad()
    {
        var s = new MemoryStatusEx { Length = (uint)Marshal.SizeOf<MemoryStatusEx>() };
        return GlobalMemoryStatusEx(ref s) ? (int)s.MemoryLoad : 0;
    }

    // ---- GDI da cópia de tela (Capture e o vidro, ScreenBackdrop)

    internal const uint SRCCOPY = 0x00CC0020;
    [DllImport("user32.dll")] internal static extern IntPtr GetDC(IntPtr hwnd);
    [DllImport("user32.dll")] internal static extern int ReleaseDC(IntPtr hwnd, IntPtr dc);
    [DllImport("gdi32.dll")] internal static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [DllImport("gdi32.dll")] internal static extern IntPtr SelectObject(IntPtr dc, IntPtr obj);
    [DllImport("gdi32.dll")] internal static extern bool DeleteObject(IntPtr obj);
    [DllImport("gdi32.dll")] internal static extern bool DeleteDC(IntPtr dc);

    // ---- janela da frente trocou (vidro)

    public delegate void WinEventProc(IntPtr hook, uint e, IntPtr hwnd, int objectId, int childId, uint thread, uint time);
    [DllImport("user32.dll")] static extern IntPtr SetWinEventHook(uint min, uint max, IntPtr module, WinEventProc proc, uint process, uint thread, uint flags);

    /// <summary>
    /// Chama proc quando outra janela vem para a frente (EVENT_SYSTEM_FOREGROUND, fora do processo dela), na thread
    /// que chamou, que precisa ter fila de mensagens. Quem chama guarda o delegate enquanto o gancho existir.
    /// </summary>
    public static void OnForegroundChange(WinEventProc proc) => SetWinEventHook(0x0003, 0x0003, IntPtr.Zero, proc, 0, 0, 0 /* WINEVENT_OUTOFCONTEXT */);

    // ---- nome de um programa como o Windows mostra (mixer por app)

    [DllImport("kernel32.dll")] static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr handle);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern int GetApplicationUserModelId(IntPtr process, ref uint length, System.Text.StringBuilder id);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, EntryPoint = "QueryFullProcessImageNameW")] static extern bool QueryFullProcessImageName(IntPtr process, uint flags, System.Text.StringBuilder path, ref uint size);

    /// <summary>
    /// Nome do app como no mixer do Windows: o do pacote ("WhatsApp") ou a descrição do exe ("Google Chrome").
    /// null se não der para abrir o processo (de administrador, ou já fechou) ou se o exe não tem descrição.
    /// </summary>
    public static string? AppName(uint pid)
    {
        var process = OpenProcess(0x1000 /* PROCESS_QUERY_LIMITED_INFORMATION */, false, pid);
        if (process == IntPtr.Zero) return null;
        try
        {
            // App de pacote: os processos do WebView2 dele têm o mesmo AUMID (o WhatsApp toca som por um msedgewebview2).
            uint length = 256;
            var text = new System.Text.StringBuilder((int)length);
            if (GetApplicationUserModelId(process, ref length, text) == 0)
                try { return Windows.ApplicationModel.AppInfo.GetFromAppUserModelId(text.ToString()).DisplayInfo.DisplayName; }
                catch (Exception) { /* pacote sem app registrado para este usuário: segue pela descrição do exe */ }
            length = 1024;
            text = new System.Text.StringBuilder((int)length);
            if (!QueryFullProcessImageName(process, 0, text, ref length)) return null;
            string? description = System.Diagnostics.FileVersionInfo.GetVersionInfo(text.ToString()).FileDescription?.Trim();
            return string.IsNullOrEmpty(description) ? null : description;
        }
        finally { CloseHandle(process); }
    }
}
