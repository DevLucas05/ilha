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

    /// <summary>
    /// Fora de prints e do compartilhamento de tela (WDA_EXCLUDEFROMCAPTURE, Windows 10 2004+): sem isso o
    /// vidro copiaria a própria ilha. false se o Windows não aceitou.
    /// </summary>
    public static bool ExcludeFromCapture(IntPtr hwnd) => SetWindowDisplayAffinity(hwnd, 0x11);

    [StructLayout(LayoutKind.Sequential)] struct LastInputInfo { public uint Size, Time; }
    [DllImport("user32.dll")] static extern bool GetLastInputInfo(ref LastInputInfo info);

    /// <summary>Milissegundos desde a última tecla ou movimento de mouse, em qualquer programa.</summary>
    public static long IdleMilliseconds()
    {
        var info = new LastInputInfo { Size = (uint)Marshal.SizeOf<LastInputInfo>() };
        return GetLastInputInfo(ref info) ? (uint)Environment.TickCount - info.Time : long.MaxValue;
    }

    [DllImport("shell32.dll")] static extern int SHGetKnownFolderPath(ref Guid id, uint flags, IntPtr token, out IntPtr path);

    /// <summary>Pasta conhecida do Windows (FOLDERID_*), onde o usuário a pôs; null se não houver.</summary>
    public static string? KnownFolder(string folderId)
    {
        var id = new Guid(folderId);
        if (SHGetKnownFolderPath(ref id, 0, IntPtr.Zero, out var path) != 0) return null;
        try { return Marshal.PtrToStringUni(path); }
        finally { Marshal.FreeCoTaskMem(path); }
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
}
