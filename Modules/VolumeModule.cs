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
    const string VolumeGlyph = "", MuteGlyph = "";

    readonly Dispatcher _ui = Dispatcher.CurrentDispatcher;
    readonly DispatcherTimer _hide = new() { Interval = TimeSpan.FromMilliseconds(1500) };
    readonly TextBlock _glyph = new() { FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = 14, Foreground = Ui.Text, VerticalAlignment = VerticalAlignment.Center };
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
                new Border { Background = Ui.Text, CornerRadius = new CornerRadius(2), RenderTransform = _level },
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
        try { _endpoint?.UnregisterControlChangeNotify(this); } catch (COMException) { }
        _endpoint = null;
        if (_devices.GetDefaultAudioEndpoint(0, 1, out var device) != 0) return;   // sem saída de áudio
        var iid = typeof(CoreAudio.IAudioEndpointVolume).GUID;
        if (device.Activate(ref iid, 1 /* CLSCTX_INPROC_SERVER */, IntPtr.Zero, out var endpoint) != 0) return;
        _endpoint = (CoreAudio.IAudioEndpointVolume)endpoint;
        _endpoint.RegisterControlChangeNotify(this);
    }

    void Show(float level, bool muted)
    {
        _glyph.Text = muted ? MuteGlyph : VolumeGlyph;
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
        [PreserveSig] int EnumAudioEndpoints(int flow, int stateMask, out IntPtr devices);
        [PreserveSig] int GetDefaultAudioEndpoint(int flow, int role, out IMMDevice device);
        [PreserveSig] int GetDevice([MarshalAs(UnmanagedType.LPWStr)] string id, out IMMDevice device);
        [PreserveSig] int RegisterEndpointNotificationCallback(IMMNotificationClient client);
        [PreserveSig] int UnregisterEndpointNotificationCallback(IMMNotificationClient client);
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

    /// <summary>AUDIO_VOLUME_NOTIFICATION_DATA sem o array de canais do fim.</summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct VolumeNotification { public Guid EventContext; public int Muted; public float MasterVolume; public uint Channels; }
}
