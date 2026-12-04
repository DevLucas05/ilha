#if DEBUG
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Text;
using System.Windows.Threading;

namespace Ilha;

/// <summary>
/// Teste de desempenho: Ilha.exe --profile saida.txt roda a ilha normal e, a cada 60 s, grava quanto da thread da
/// interface foi para cada timer, continuação async e desenho (tempo exclusivo), mais a memória do .NET.
/// Rode no lugar da ilha instalada (pega a trava de instância única), num build com -p:Optimize=true.
/// </summary>
static class Profiler
{
    const BindingFlags Private = BindingFlags.NonPublic | BindingFlags.Instance;
    static readonly FieldInfo? MethodField = typeof(DispatcherOperation).GetField("_method", Private);
    static readonly FieldInfo? ArgsField = typeof(DispatcherOperation).GetField("_args", Private);
    static readonly FieldInfo? TickField = typeof(DispatcherTimer).GetField("Tick", Private);

    static readonly Dictionary<string, (long Ticks, int Count)> Totals = [];
    static readonly Stack<(DispatcherOperation Op, long Start, long Children)> Running = new();
    static readonly Stopwatch Clock = Stopwatch.StartNew();
    static long _allocated;
    static TimeSpan _cpu;
    static int _round;

    public static void Start(string path)
    {
        var hooks = Dispatcher.CurrentDispatcher.Hooks;
        hooks.OperationStarted += (_, e) => Running.Push((e.Operation, Stopwatch.GetTimestamp(), 0));
        hooks.OperationCompleted += (_, e) => Finish(e.Operation);
        hooks.OperationAborted += (_, e) => Finish(e.Operation);
        var dump = new DispatcherTimer { Interval = TimeSpan.FromSeconds(60) };
        dump.Tick += (_, _) => Dump(path);
        dump.Start();
        _allocated = GC.GetTotalAllocatedBytes();
        _cpu = Process.GetCurrentProcess().TotalProcessorTime;
    }

    static void Finish(DispatcherOperation op)
    {
        if (Running.Count == 0 || Running.Peek().Op != op) return;
        var (_, start, children) = Running.Pop();
        long elapsed = Stopwatch.GetTimestamp() - start;
        if (Running.TryPop(out var parent)) Running.Push((parent.Op, parent.Start, parent.Children + elapsed));
        string name = Name(op);
        var (ticks, count) = Totals.GetValueOrDefault(name);
        Totals[name] = (ticks + elapsed - children, count + 1);
    }

    static string Name(DispatcherOperation op)
    {
        var method = MethodField?.GetValue(op) as Delegate;
        // O tick vem de um lambda estático do DispatcherTimer.Restart, com o timer no argumento.
        if (ArgsField?.GetValue(op) is DispatcherTimer timer)
            return $"timer {timer.Interval.TotalMilliseconds:0} ms: " +
                string.Join(" + ", (TickField?.GetValue(timer) as Delegate)?.GetInvocationList().Select(Describe) ?? ["?"]);
        if (method is SendOrPostCallback && ArgsField?.GetValue(op) is Delegate posted) return "post: " + Describe(posted);
        return method == null ? $"? ({op.Priority})" : Describe(method);
    }

    static string Describe(Delegate d)
    {
        // Continuação async: o alvo é a caixa da máquina de estados, e o tipo dela tem o nome do método.
        if (d.Target?.GetType() is { IsGenericType: true } box && box.GetGenericArguments().LastOrDefault(a => a.Name.StartsWith('<')) is { } machine)
            return $"{TypeName(machine.DeclaringType)}.{machine.Name}";
        return $"{TypeName(d.Method.DeclaringType)}.{d.Method.Name}";
    }

    static string TypeName(Type? t) => t == null ? "?" : t.DeclaringType != null && t.Name.StartsWith('<') ? TypeName(t.DeclaringType) : t.Name;

    static void Dump(string path)
    {
        double seconds = 60;
        var process = Process.GetCurrentProcess();
        var cpu = process.TotalProcessorTime;
        long allocated = GC.GetTotalAllocatedBytes();
        var gc = GC.GetGCMemoryInfo();
        var text = new StringBuilder();
        text.AppendLine($"== minuto {++_round} ({DateTime.Now:HH:mm:ss})");
        text.AppendLine($"CPU do processo: {(cpu - _cpu).TotalMilliseconds / seconds / 10 / Environment.ProcessorCount:0.000}% da máquina ({(cpu - _cpu).TotalMilliseconds:0} ms)");
        text.AppendLine($"Thread da interface ocupada: {Totals.Values.Sum(v => v.Ticks) * 1000.0 / Stopwatch.Frequency:0} ms");
        text.AppendLine($"Memória: privada {process.PrivateMemorySize64 >> 20} MB, heap do .NET {gc.HeapSizeBytes >> 20} MB (comprometido {gc.TotalCommittedBytes >> 20} MB), " +
            $"alocado {(allocated - _allocated) / seconds / 1024:0} KB/s, coletas {GC.CollectionCount(0)}/{GC.CollectionCount(1)}/{GC.CollectionCount(2)}");
        foreach (var (name, (ticks, count)) in Totals.OrderByDescending(t => t.Value.Ticks).Take(30))
            text.AppendLine($"{ticks * 1000.0 / Stopwatch.Frequency,8:0.0} ms {count,6}x {ticks * 1000.0 / Stopwatch.Frequency / count,7:0.000} ms  {name}");
        File.AppendAllText(path, text.AppendLine().ToString());
        Totals.Clear();
        (_cpu, _allocated) = (cpu, allocated);
    }
}
#endif
