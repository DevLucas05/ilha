using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Forms = System.Windows.Forms;

namespace Ilha;

/// <summary>
/// Hora na ilha compacta quando nenhum outro módulo tem algo a mostrar (prioridade 1), com a data ou,
/// em notebook, a bateria do lado direito. Como no Atoll.
/// </summary>
sealed class ClockModule : IIslandModule
{
    static readonly CultureInfo PtBr = CultureInfo.GetCultureInfo("pt-BR");

    readonly DispatcherTimer _tick = new() { Interval = TimeSpan.FromSeconds(1) };
    readonly TextBlock _time = Ui.Label(13, Ui.Text, FontWeights.SemiBold), _side = Ui.Label(12, Ui.Dim);

    public FrameworkElement CompactView { get; }
    public FrameworkElement ExpandedView { get; } = new Grid { Visibility = Visibility.Collapsed };
    public int Priority => 1;
    public event Action? Changed { add { } remove { } }

    public ClockModule()
    {
        _time.Margin = new Thickness(6, 0, 0, 0);
        _side.Margin = new Thickness(0, 0, 6, 0);
        _side.HorizontalAlignment = HorizontalAlignment.Right;
        CompactView = new Grid { Children = { _time, _side } };
        _tick.Tick += (_, _) => Update();
        _tick.Start();
        Update();
    }

    // Só troca o texto quando ele muda: cada troca redesenha a janela transparente.
    void Update()
    {
        var now = DateTime.Now;
        Set(_time, now.ToString("HH:mm", PtBr));
        var power = Forms.SystemInformation.PowerStatus;
        Set(_side, power.BatteryChargeStatus.HasFlag(Forms.BatteryChargeStatus.NoSystemBattery)
            ? now.ToString("ddd d MMM", PtBr)
            : $"{(power.PowerLineStatus == Forms.PowerLineStatus.Online ? "carregando " : "")}{Math.Round(power.BatteryLifePercent * 100)}%");
    }

    static void Set(TextBlock block, string text) { if (block.Text != text) block.Text = text; }
}
