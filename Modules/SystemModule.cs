using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace Ilha;

/// <summary>% de CPU, GPU e RAM, só com a ilha aberta.</summary>
sealed class SystemModule : IIslandModule
{
    readonly TextBlock _cpu = Ui.Label(12, Ui.Dim), _gpu = Ui.Label(12, Ui.Dim), _ram = Ui.Label(12, Ui.Dim);
    readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(2) };
    GpuCounter? _gpuCounter;   // aberto na primeira vez que os números aparecem: o PDH ocupa ~8 MB
    bool _gpuTried;
    (ulong Idle, ulong Total) _last = Native.CpuTimes();

    public FrameworkElement CompactView { get; } = new Grid();   // nunca vai para a ilha compacta
    public FrameworkElement ExpandedView { get; }
    public int Priority => 0;
    public event Action? Changed { add { } remove { } }   // a altura nunca muda

    static SystemModule() => Debug.Assert(CpuPercent((100, 1000), (150, 2000)) == 95);

    public SystemModule()
    {
        _gpu.HorizontalAlignment = HorizontalAlignment.Center;
        _ram.HorizontalAlignment = HorizontalAlignment.Right;
        ExpandedView = new Grid { Children = { _cpu, _gpu, _ram } };
        _timer.Tick += (_, _) => Update();
        // Lê só com os números na tela: o contador de GPU do Windows soma os motores de todos os processos e pesa.
        ExpandedView.IsVisibleChanged += (_, _) =>
        {
            if (!ExpandedView.IsVisible) { _timer.Stop(); return; }
            Update();   // ao abrir: a média desde a última leitura, e depois a cada 2 s
            _timer.Start();
        };
    }

    void Update()
    {
        var now = Native.CpuTimes();
        _cpu.Text = $"CPU {CpuPercent(_last, now)}%";
        _last = now;
        if (!_gpuTried)
        {
            _gpuTried = true;
            _gpuCounter = GpuCounter.TryOpen();
            _gpu.Visibility = _gpuCounter == null ? Visibility.Collapsed : Visibility.Visible;
        }
        if (_gpuCounter?.Read() is { } gpu) _gpu.Text = $"GPU {gpu}%";
        _ram.Text = $"RAM {Native.MemoryLoad()}%";
    }

    // Parte do tempo em que a CPU não ficou ociosa entre duas leituras.
    internal static int CpuPercent((ulong Idle, ulong Total) a, (ulong Idle, ulong Total) b)
    {
        ulong total = b.Total - a.Total;
        return total == 0 ? 0 : (int)Math.Round(100.0 * (total - (b.Idle - a.Idle)) / total);
    }

    /// <summary>
    /// Uso de GPU pelo contador do Windows (o mesmo do Gerenciador de Tarefas): soma dos motores 3D de todos
    /// os processos, limitada a 100. Sem pacote: API PDH direto.
    /// </summary>
    sealed class GpuCounter
    {
        const uint PDH_FMT_DOUBLE = 0x200;
        const int PDH_MORE_DATA = unchecked((int)0x800007D2);
        readonly IntPtr _counter;

        GpuCounter(IntPtr counter) => _counter = counter;

        public static GpuCounter? TryOpen()
        {
            if (PdhOpenQuery(null, IntPtr.Zero, out var query) != 0) return null;
            if (PdhAddEnglishCounter(query, @"\GPU Engine(*engtype_3D)\Utilization Percentage", IntPtr.Zero, out var counter) != 0) return null;
            PdhCollectQueryData(query);   // a primeira leitura só serve de base
            return new GpuCounter(counter) { _query = query };
        }

        IntPtr _query;

        public int? Read()
        {
            if (PdhCollectQueryData(_query) != 0) return null;
            uint size = 0;
            if (PdhGetFormattedCounterArray(_counter, PDH_FMT_DOUBLE, ref size, out _, IntPtr.Zero) != PDH_MORE_DATA) return null;
            var buffer = Marshal.AllocHGlobal((int)size);
            try
            {
                if (PdhGetFormattedCounterArray(_counter, PDH_FMT_DOUBLE, ref size, out uint count, buffer) != 0) return null;
                double sum = 0;
                // PDH_FMT_COUNTERVALUE_ITEM_W em 64 bits: nome (8) + status (4) + alinhamento (4) + double (8).
                for (int i = 0; i < count; i++)
                    sum += BitConverter.Int64BitsToDouble(Marshal.ReadInt64(buffer, i * 24 + 16));
                return (int)Math.Round(Math.Min(100, sum));
            }
            finally { Marshal.FreeHGlobal(buffer); }
        }

        [DllImport("pdh.dll", CharSet = CharSet.Unicode)] static extern int PdhOpenQuery(string? source, IntPtr userData, out IntPtr query);
        [DllImport("pdh.dll", CharSet = CharSet.Unicode)] static extern int PdhAddEnglishCounter(IntPtr query, string path, IntPtr userData, out IntPtr counter);
        [DllImport("pdh.dll")] static extern int PdhCollectQueryData(IntPtr query);
        [DllImport("pdh.dll", CharSet = CharSet.Unicode)] static extern int PdhGetFormattedCounterArray(IntPtr counter, uint format, ref uint size, out uint count, IntPtr buffer);
    }
}
