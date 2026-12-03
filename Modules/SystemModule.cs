using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace Ilha;

/// <summary>% de CPU e de RAM, só com a ilha aberta.</summary>
sealed class SystemModule : IIslandModule
{
    readonly TextBlock _cpu = Ui.Label(12, Ui.Dim), _ram = Ui.Label(12, Ui.Dim);
    readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(2) };
    (ulong Idle, ulong Total) _last = Native.CpuTimes();

    public FrameworkElement CompactView { get; } = new Grid();   // nunca vai para a ilha compacta
    public FrameworkElement ExpandedView { get; }
    public int Priority => 0;
    public event Action? Changed { add { } remove { } }   // a altura nunca muda

    static SystemModule() => Debug.Assert(CpuPercent((100, 1000), (150, 2000)) == 95);

    public SystemModule()
    {
        _ram.HorizontalAlignment = HorizontalAlignment.Right;
        ExpandedView = new Grid { Children = { _cpu, _ram } };
        _timer.Tick += (_, _) => Update();
        _timer.Start();
        Update();
    }

    void Update()
    {
        var now = Native.CpuTimes();
        _cpu.Text = $"CPU {CpuPercent(_last, now)}%";
        _last = now;
        _ram.Text = $"RAM {Native.MemoryLoad()}%";
    }

    // Parte do tempo em que a CPU não ficou ociosa entre duas leituras.
    static int CpuPercent((ulong Idle, ulong Total) a, (ulong Idle, ulong Total) b)
    {
        ulong total = b.Total - a.Total;
        return total == 0 ? 0 : (int)Math.Round(100.0 * (total - (b.Idle - a.Idle)) / total);
    }
}
