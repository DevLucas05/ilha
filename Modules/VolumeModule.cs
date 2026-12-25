using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace Ilha;

/// <summary>
/// Volume na ilha compacta por 1,5 s a cada mudança (teclas, mixer, qualquer app). Core Audio por
/// COM direto, sem NAudio. O indicador de volume do próprio Windows continua aparecendo.
/// </summary>
sealed class VolumeModule : IIslandModule, CoreAudio.IAudioEndpointVolumeCallback, CoreAudio.IMMNotificationClient
{
    readonly Dispatcher _ui = Dispatcher.CurrentDispatcher;
    readonly DispatcherTimer _hide = new() { Interval = TimeSpan.FromMilliseconds(1500) };
    readonly VolumeIcon _glyph = new(22, Ui.Text);   // ondas somem e o X entra no mudo
    readonly TextBlock _percent = Ui.Label(12, Ui.Text);
    readonly ScaleTransform _level = new(0, 1);
    readonly CoreAudio.IMMDeviceEnumerator _devices = (CoreAudio.IMMDeviceEnumerator)new CoreAudio.MMDeviceEnumerator();
    CoreAudio.IAudioEndpointVolume? _endpoint;
    bool _showing;

    public FrameworkElement CompactView { get; }
    public FrameworkElement ExpandedView { get; } = new Grid { Visibility = Visibility.Collapsed };
    public int Priority => _showing ? 100 : 0;
    public event Action? Changed;

    public VolumeModule()
    {
        var bar = new Grid
        {
            Height = 4, Margin = new Thickness(10, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center,
            Children =
            {
                new Border { Background = Ui.Track, CornerRadius = new CornerRadius(2) },
                new Border { Background = Ui.Accent, CornerRadius = new CornerRadius(2), RenderTransform = _level },
            },
        };
        _percent.Width = 34;
        _percent.TextAlignment = TextAlignment.Right;
        var row = new DockPanel { Margin = new Thickness(6, 0, 6, 0), Children = { _glyph, _percent, bar } };
        DockPanel.SetDock(_percent, Dock.Right);
        CompactView = row;

        _hide.Tick += (_, _) => { _hide.Stop(); _showing = false; Changed?.Invoke(); };
        _devices.RegisterEndpointNotificationCallback(this);
        BindDefaultDevice();
    }

    // Saída de áudio padrão (eRender, eMultimedia); refeito quando ela muda (fone conectado etc.).
    void BindDefaultDevice()
    {
        CoreAudio.DefaultChanged();   // o pico (aura, brilho, onda) passa a ler a saída nova
        if (_endpoint != null)
        {
            // Objeto próprio deste Activate, guardado só aqui: soltar já em vez de deixar para o finalizador.
            try { _endpoint.UnregisterControlChangeNotify(this); Marshal.FinalReleaseComObject(_endpoint); } catch (Exception) { }
            _endpoint = null;
        }
        if (_devices.GetDefaultAudioEndpoint(0, 1, out var device) != 0) return;   // sem saída de áudio
        var iid = typeof(CoreAudio.IAudioEndpointVolume).GUID;
        if (device.Activate(ref iid, 1 /* CLSCTX_INPROC_SERVER */, IntPtr.Zero, out var endpoint) != 0) return;
        _endpoint = (CoreAudio.IAudioEndpointVolume)endpoint;
        _endpoint.RegisterControlChangeNotify(this);
    }

    void Show(float level, bool muted)
    {
        _glyph.Show(level, muted);
        _level.ScaleX = muted ? 0 : level;
        _percent.Text = muted ? "" : $"{Math.Round(level * 100)}%";
        _hide.Stop();
        _hide.Start();
        if (_showing) return;
        _showing = true;
        Changed?.Invoke();
    }

    // Callbacks do Windows chegam numa thread do COM: só repassam para a thread da UI, sem bloquear.
    int CoreAudio.IAudioEndpointVolumeCallback.OnNotify(IntPtr data)
    {
        var n = Marshal.PtrToStructure<CoreAudio.VolumeNotification>(data);
        _ui.BeginInvoke(() => Show(n.MasterVolume, n.Muted != 0));
        return 0;
    }

    int CoreAudio.IMMNotificationClient.OnDefaultDeviceChanged(int flow, int role, string? id)
    {
        if (flow == 0 && role == 1) _ui.BeginInvoke(BindDefaultDevice);   // não chamar a API de dentro do callback
        return 0;
    }

    int CoreAudio.IMMNotificationClient.OnDeviceStateChanged(string? id, int state) => 0;
    int CoreAudio.IMMNotificationClient.OnDeviceAdded(string? id) => 0;
    int CoreAudio.IMMNotificationClient.OnDeviceRemoved(string? id) => 0;
    int CoreAudio.IMMNotificationClient.OnPropertyValueChanged(string? id, CoreAudio.PropertyKey key) => 0;
}

/// <summary>Só o pedaço da Core Audio (mmdeviceapi.h / endpointvolume.h) que a ilha usa, na ordem da vtable.</summary>
static class CoreAudio
{
    [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
    public class MMDeviceEnumerator { }

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IMMDeviceEnumerator
    {
        [PreserveSig] int EnumAudioEndpoints(int flow, int stateMask, out IMMDeviceCollection devices);
        [PreserveSig] int GetDefaultAudioEndpoint(int flow, int role, out IMMDevice device);
        [PreserveSig] int GetDevice([MarshalAs(UnmanagedType.LPWStr)] string id, out IMMDevice device);
        [PreserveSig] int RegisterEndpointNotificationCallback(IMMNotificationClient client);
        [PreserveSig] int UnregisterEndpointNotificationCallback(IMMNotificationClient client);
    }

    [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IMMDeviceCollection
    {
        [PreserveSig] int GetCount(out uint count);
        [PreserveSig] int Item(uint index, out IMMDevice device);
    }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IMMDevice
    {
        [PreserveSig] int Activate(ref Guid iid, int clsCtx, IntPtr activationParams, [MarshalAs(UnmanagedType.IUnknown)] out object iface);
    }

    [ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IAudioEndpointVolume
    {
        [PreserveSig] int RegisterControlChangeNotify(IAudioEndpointVolumeCallback notify);
        [PreserveSig] int UnregisterControlChangeNotify(IAudioEndpointVolumeCallback notify);
    }

    [ComImport, Guid("657804FA-D6AD-4496-8A60-352752AF4F89"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IAudioEndpointVolumeCallback
    {
        [PreserveSig] int OnNotify(IntPtr data);
    }

    [ComImport, Guid("7991EEC9-7E89-4D85-8390-6C703CEC60C0"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IMMNotificationClient
    {
        [PreserveSig] int OnDeviceStateChanged([MarshalAs(UnmanagedType.LPWStr)] string? id, int state);
        [PreserveSig] int OnDeviceAdded([MarshalAs(UnmanagedType.LPWStr)] string? id);
        [PreserveSig] int OnDeviceRemoved([MarshalAs(UnmanagedType.LPWStr)] string? id);
        [PreserveSig] int OnDefaultDeviceChanged(int flow, int role, [MarshalAs(UnmanagedType.LPWStr)] string? id);
        [PreserveSig] int OnPropertyValueChanged([MarshalAs(UnmanagedType.LPWStr)] string? id, PropertyKey key);
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct PropertyKey { public Guid FormatId; public int PropertyId; }

    // ---- pico de áudio da saída padrão (endpointvolume.h): a ondinha da música segue o som de verdade

    [ComImport, Guid("C02216F6-8C67-4B5B-9D00-D008E73E0064"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IAudioMeterInformation
    {
        [PreserveSig] int GetPeakValue(out float peak);
    }

    // Um enumerador só para DefaultMeter e Apps (o mixer chama a cada 2 s, o player a cada 1 s), criado e usado na thread da UI.
    static IMMDeviceEnumerator? _devices;

    // Saída padrão (eRender, eMultimedia). Falhou (sem saída, serviço de áudio reiniciando): a próxima chamada cria outro enumerador.
    static bool DefaultDevice(out IMMDevice device)
    {
        System.Diagnostics.Debug.Assert(Application.Current?.Dispatcher.CheckAccess() ?? true, "CoreAudio fora da thread da UI");
        _devices ??= (IMMDeviceEnumerator)new MMDeviceEnumerator();
        if (_devices.GetDefaultAudioEndpoint(0, 1, out device) == 0) return true;
        _devices = null;
        return false;
    }

    /// <summary>Medidor de pico da saída padrão; null sem saída de áudio.</summary>
    public static IAudioMeterInformation? DefaultMeter()
    {
        if (!DefaultDevice(out var device)) return null;
        var iid = typeof(IAudioMeterInformation).GUID;
        return device.Activate(ref iid, 1, IntPtr.Zero, out var meter) == 0 ? (IAudioMeterInformation)meter : null;
    }

    // Um leitor só do pico para a aura, o brilho, o personagem e a ondinha da música (cada um pede até 30 vezes por
    // segundo). A leitura COM (GetPeakValue, e pegar o medidor de novo) roda numa thread própria: Peak() só devolve a
    // última leitura e, passados 25 ms, pede outra, sem esperar. Assim o Audiosrv lento ou reiniciando não trava a
    // thread da interface. A thread só acorda a pedido: ninguém pedindo (aura desligada, música parada), zero leituras.
    // Silêncio há mais de 1 s: uma leitura a cada 100 ms em vez de 25 (o som voltando aparece em até ~130 ms).
    // O medidor é pego de novo quando a saída padrão muda (DefaultChanged, pelo aviso que o VolumeModule recebe do
    // Windows) ou falha; sem saída, tenta a cada 3 s.
    static readonly AutoResetEvent _peakWanted = new(false);
    static Thread? _peakThread;
    static volatile float _peak;
    static volatile bool _meterStale;
    static long _readAt;            // última leitura da thread (Volatile)
    static long _peakAt, _loudAt;   // só de quem chama Peak (a thread da UI)

    /// <summary>Pico da saída padrão agora (0 a 1); 0 sem saída de áudio. Não bloqueia: devolve a última leitura.</summary>
    public static float Peak()
    {
        long now = Environment.TickCount64;
        // Leitura parada há mais de 0,5 s (ninguém pedia, ou o serviço de áudio travou a thread): 0, para a aura não
        // ficar acesa no último pico.
        float peak = now - Volatile.Read(ref _readAt) > 500 ? 0 : _peak;
        if (peak > 0.001f) _loudAt = now;
        if (now - _peakAt >= (now - _loudAt > 1000 ? 90 : 25))   // 90, não 100: a aura parada pede a cada ~100 ms
        {
            _peakAt = now;
            if (_peakThread == null)
            {
                _peakThread = new Thread(PeakLoop) { IsBackground = true, Name = "Ilha pico de áudio" };
                _peakThread.SetApartmentState(ApartmentState.MTA);   // objetos da Core Audio são livres de thread: sem marshaling
                _peakThread.Start();
            }
            _peakWanted.Set();
        }
        return peak;
    }

    // Dona do enumerador e do medidor dela (nenhum dos dois sai desta thread). Vive o processo todo, parada no evento.
    static void PeakLoop()
    {
        IMMDeviceEnumerator? devices = null;
        IAudioMeterInformation? meter = null;
        long meterAt = 0;
        while (true)
        {
            _peakWanted.WaitOne();
            float peak = 0;
            try
            {
                long now = Environment.TickCount64;
                if (_meterStale) { _meterStale = false; ReleaseMeter(ref meter); meterAt = 0; }
                if (meter == null && now - meterAt > 3000)
                {
                    meterAt = now;
                    devices ??= (IMMDeviceEnumerator)new MMDeviceEnumerator();
                    if (devices.GetDefaultAudioEndpoint(0, 1, out var device) == 0)
                    {
                        var iid = typeof(IAudioMeterInformation).GUID;
                        if (device.Activate(ref iid, 1, IntPtr.Zero, out var m) == 0) meter = (IAudioMeterInformation)m;
                    }
                    else devices = null;   // sem saída ou serviço de áudio reiniciando: a próxima tentativa cria outro
                }
                if (meter != null && meter.GetPeakValue(out peak) != 0) { peak = 0; ReleaseMeter(ref meter); }
            }
            catch (Exception) { peak = 0; ReleaseMeter(ref meter); devices = null; }   // tenta de novo em 3 s; a thread não morre
            _peak = peak;
            Volatile.Write(ref _readAt, Environment.TickCount64);
        }
    }

    // O medidor vem de um Activate só desta thread (objeto próprio, RCW só aqui): soltar já, sem esperar o GC.
    static void ReleaseMeter(ref IAudioMeterInformation? meter)
    {
        if (meter != null) try { Marshal.FinalReleaseComObject(meter); } catch (Exception) { }
        meter = null;
    }

    /// <summary>A saída padrão mudou (fone conectado): o próximo Peak pega o medidor dela, e Apps o mixer dela.</summary>
    public static void DefaultChanged()
    {
        _meterStale = true;
        _manager = null;
    }

    // ---- sessões de áudio por programa (audiopolicy.h): mixer por app e volume do player

    [ComImport, Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IAudioSessionManager2
    {
        [PreserveSig] int GetAudioSessionControl(IntPtr group, uint flags, out IntPtr control);
        [PreserveSig] int GetSimpleAudioVolume(IntPtr group, uint flags, out IntPtr volume);
        [PreserveSig] int GetSessionEnumerator(out IAudioSessionEnumerator sessions);
    }

    [ComImport, Guid("E2F5BB11-0570-40CA-ACDD-3AA01277DEE8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IAudioSessionEnumerator
    {
        [PreserveSig] int GetCount(out int count);
        [PreserveSig] int GetSession(int index, out IAudioSessionControl2 session);
    }

    [ComImport, Guid("bfb7ff88-7239-4fc9-8fa2-07c950be9c6d"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IAudioSessionControl2
    {
        [PreserveSig] int GetState(out int state);   // 0 inativa, 1 ativa, 2 expirada
        [PreserveSig] int GetDisplayName([MarshalAs(UnmanagedType.LPWStr)] out string name);
        [PreserveSig] int SetDisplayName([MarshalAs(UnmanagedType.LPWStr)] string name, ref Guid context);
        [PreserveSig] int GetIconPath([MarshalAs(UnmanagedType.LPWStr)] out string path);
        [PreserveSig] int SetIconPath([MarshalAs(UnmanagedType.LPWStr)] string path, ref Guid context);
        [PreserveSig] int GetGroupingParam(out Guid group);
        [PreserveSig] int SetGroupingParam(ref Guid group, ref Guid context);
        [PreserveSig] int RegisterAudioSessionNotification(IntPtr client);
        [PreserveSig] int UnregisterAudioSessionNotification(IntPtr client);
        [PreserveSig] int GetSessionIdentifier([MarshalAs(UnmanagedType.LPWStr)] out string id);
        [PreserveSig] int GetSessionInstanceIdentifier([MarshalAs(UnmanagedType.LPWStr)] out string id);
        [PreserveSig] int GetProcessId(out uint pid);
        [PreserveSig] int IsSystemSoundsSession();   // S_OK (0) = sons do sistema
    }

    [ComImport, Guid("87CE5498-68D6-44E5-9215-6DA47EF883D8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface ISimpleAudioVolume
    {
        [PreserveSig] int SetMasterVolume(float level, ref Guid context);
        [PreserveSig] int GetMasterVolume(out float level);
        [PreserveSig] int SetMute([MarshalAs(UnmanagedType.Bool)] bool mute, ref Guid context);
        [PreserveSig] int GetMute([MarshalAs(UnmanagedType.Bool)] out bool mute);
    }

    /// <summary>
    /// Um programa que toca som: todas as sessões dele na saída padrão (o Chrome abre várias). Name aparece na tela;
    /// Process é o nome do exe, que a música compara com o AUMID do player.
    /// </summary>
    public sealed record AppAudio(string Name, string Process, IReadOnlyList<ISimpleAudioVolume> Sessions)
    {
        public float Volume { get { Sessions[0].GetMasterVolume(out float v); return v; } }
        public bool Muted { get { Sessions[0].GetMute(out bool m); return m; } }

        public void SetVolume(float level) { var ctx = Guid.Empty; foreach (var s in Sessions) s.SetMasterVolume(level, ref ctx); }
        public void SetMute(bool mute) { var ctx = Guid.Empty; foreach (var s in Sessions) s.SetMute(mute, ref ctx); }
    }

    /// <summary>Programas com som na saída padrão, agrupados por processo; sessões expiradas ficam de fora.</summary>
    public static List<AppAudio> Apps()
    {
        var manager = SessionManager();
        if (manager == null) return [];
        List<(uint Pid, string Name, string Process, ISimpleAudioVolume Volume)> sessions;
        try { sessions = Sessions(manager).ToList(); }
        catch (Exception) { _manager = null; throw; }   // proxy desconectado (Audiosrv reiniciou): o próximo Apps ativa outro
        // Só os nomes dos PIDs de agora ficam guardados: o Windows reaproveita o PID de quem fechou.
        foreach (var gone in Names.Keys.Where(pid => !sessions.Any(s => s.Pid == pid)).ToList()) Names.Remove(gone);
        return sessions.GroupBy(s => s.Name).Select(g => new AppAudio(g.Key, g.First().Process, g.Select(s => s.Volume).ToList())).OrderBy(a => a.Name).ToList();
    }

    // Gerenciador de sessões da saída padrão, guardado: o mixer (2 s) e o player (1 s) pegavam a saída e ativavam um
    // novo a cada leitura, duas idas ao serviço de áudio. Refeito quando a saída muda (DefaultChanged) ou falha.
    // Só na thread da UI, como Apps.
    static IAudioSessionManager2? _manager;

    static IAudioSessionManager2? SessionManager()
    {
        if (_manager != null) return _manager;
        if (!DefaultDevice(out var device)) return null;
        var iid = typeof(IAudioSessionManager2).GUID;
        return _manager = device.Activate(ref iid, 1, IntPtr.Zero, out var manager) == 0 ? (IAudioSessionManager2)manager : null;
    }

    // Sessões vivas da saída padrão, com o nome do programa (expiradas ficam de fora). A lista é sempre pedida de novo:
    // o enumerador é uma foto das sessões daquele momento.
    static IEnumerable<(uint Pid, string Name, string Process, ISimpleAudioVolume Volume)> Sessions(IAudioSessionManager2 manager)
    {
        if (manager.GetSessionEnumerator(out var sessions) != 0) { _manager = null; yield break; }   // serviço de áudio reiniciou
        sessions.GetCount(out int count);
        for (int i = 0; i < count; i++)
        {
            if (sessions.GetSession(i, out var session) != 0) continue;
            session.GetState(out int state);
            if (state == 2) continue;
            if (session.IsSystemSoundsSession() == 0) { yield return (0, L.T("Sons do sistema"), "", (ISimpleAudioVolume)session); continue; }
            session.GetProcessId(out uint pid);
            var (name, process) = Describe(pid);
            yield return (pid, name, process, (ISimpleAudioVolume)session);
        }
    }

    // Nome por PID, guardado: abrir o processo e ler o exe a cada 1 s (player) e 2 s (mixer) pesaria.
    static readonly Dictionary<uint, (string Name, string Process)> Names = [];

    static CoreAudio() => System.Diagnostics.Debug.Assert(Native.AppName((uint)Environment.ProcessId) == "Ilha");   // descrição do próprio exe

    // O nome que o Windows mostra no mixer ("WhatsApp", não "Msedgewebview2"); sem ele, o do processo com maiúscula.
    static (string Name, string Process) Describe(uint pid)
    {
        if (Names.TryGetValue(pid, out var known)) return known;
        string process;
        try { process = System.Diagnostics.Process.GetProcessById((int)pid).ProcessName; }
        catch (ArgumentException) { return (L.T("Programa encerrado"), ""); }
        string name = Native.AppName(pid) ?? (process.Length > 0 ? char.ToUpper(process[0]) + process[1..] : process);
        return Names[pid] = (name, process);
    }

    /// <summary>AUDIO_VOLUME_NOTIFICATION_DATA sem o array de canais do fim.</summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct VolumeNotification { public Guid EventContext; public int Muted; public float MasterVolume; public uint Channels; }
}
