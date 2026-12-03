using System.Diagnostics;
using System.Media;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace Ilha;

/// <summary>
/// Timer rápido, só por botões (a ilha nunca tem teclado). Rodando, a contagem fica na ilha compacta;
/// no fim ela mostra "Acabou" e toca o som de exclamação do Windows até ser dispensada (ou 1 min).
/// </summary>
sealed class TimerModule : IIslandModule
{
    enum State { Idle, Running, Paused, Done }
    const string TimerGlyph = "", PauseGlyph = "", PlayGlyph = "", CancelGlyph = "";
    static readonly Brush Orange = Freeze(new SolidColorBrush(Color.FromRgb(0xFF, 0x9F, 0x0A)));

    readonly DispatcherTimer _tick = new() { Interval = TimeSpan.FromMilliseconds(250) };
    readonly DispatcherTimer _doneTimeout = new() { Interval = TimeSpan.FromMinutes(1) };
    readonly TextBlock _compactGlyph = Glyph(13), _compactText = Ui.Label(13, Ui.Text, FontWeights.SemiBold);
    readonly TextBlock _label = Ui.Label(15, Ui.Text, FontWeights.SemiBold);
    readonly StackPanel _idleButtons, _runningButtons, _doneButtons;
    readonly Button _pauseResume;
    State _state;
    DateTime _end;        // Running: quando acaba
    TimeSpan _left;       // Paused: quanto falta

    public FrameworkElement CompactView { get; }
    public FrameworkElement ExpandedView { get; }
    public int Priority => _state switch { State.Done => 95, State.Running => 60, State.Paused => 20, _ => 0 };
    public event Action? Changed;

    static TimerModule() => Debug.Assert(Display(TimeSpan.FromSeconds(271.2)) == "4:32");

    public TimerModule()
    {
        _compactText.Margin = new Thickness(6, 0, 0, 0);
        CompactView = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Children = { _compactGlyph, _compactText } };

        _idleButtons = Buttons(
            Ui.Button("1 min", 12, () => Start(TimeSpan.FromMinutes(1)), text: true),
            Ui.Button("5 min", 12, () => Start(TimeSpan.FromMinutes(5)), text: true),
            Ui.Button("15 min", 12, () => Start(TimeSpan.FromMinutes(15)), text: true),
            Ui.Button("25 min", 12, () => Start(TimeSpan.FromMinutes(25)), text: true));
        _pauseResume = Ui.Button(PauseGlyph, 14, PauseResume);
        _runningButtons = Buttons(Ui.Button("+1 min", 12, AddMinute, text: true), _pauseResume, Ui.Button(CancelGlyph, 12, Reset));
        _doneButtons = Buttons(Ui.Button("OK", 12, Reset, text: true));
        var buttons = new Grid { HorizontalAlignment = HorizontalAlignment.Right, Children = { _idleButtons, _runningButtons, _doneButtons } };
        ExpandedView = new Grid { Children = { _label, buttons } };

        _tick.Tick += (_, _) => Refresh();
        _doneTimeout.Tick += (_, _) => Reset();
        Refresh();
    }

    static T Freeze<T>(T f) where T : Freezable { f.Freeze(); return f; }

    static TextBlock Glyph(double size) =>
        new() { FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = size, Text = TimerGlyph, Foreground = Orange, VerticalAlignment = VerticalAlignment.Center };

    static StackPanel Buttons(params Button[] buttons)
    {
        var panel = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var b in buttons) { b.Margin = new Thickness(6, 0, 0, 0); panel.Children.Add(b); }
        return panel;
    }

    // Arredonda para cima, como o iPhone: com 4:31,2 faltando mostra 4:32 e só chega a 0:00 no fim.
    static string Display(TimeSpan left) => Ui.Clock(TimeSpan.FromSeconds(Math.Ceiling(Math.Max(0, left.TotalSeconds))));

    void Start(TimeSpan length)
    {
        _end = DateTime.UtcNow + length;
        _state = State.Running;
        _tick.Start();
        Refresh();
    }

    void AddMinute()
    {
        if (_state == State.Running) _end += TimeSpan.FromMinutes(1);
        else _left += TimeSpan.FromMinutes(1);
        Refresh();
    }

    void PauseResume()
    {
        if (_state == State.Running) { _left = _end - DateTime.UtcNow; _state = State.Paused; _tick.Stop(); }
        else { _end = DateTime.UtcNow + _left; _state = State.Running; _tick.Start(); }
        Refresh();
    }

    void Reset()
    {
        _state = State.Idle;
        _tick.Stop();
        _doneTimeout.Stop();
        Refresh();
    }

    void Refresh()
    {
        var before = Priority;
        if (_state == State.Running && DateTime.UtcNow >= _end)
        {
            _state = State.Done;
            _tick.Stop();
            _doneTimeout.Start();
            SystemSounds.Exclamation.Play();
        }

        var left = _state == State.Running ? _end - DateTime.UtcNow : _left;
        _label.Text = _state switch
        {
            State.Idle => "Timer",
            State.Done => "Acabou",
            _ => Display(left),
        };
        _compactText.Text = _state == State.Done ? "Acabou" : Display(left);
        _compactText.Foreground = _state == State.Done ? Orange : Ui.Text;
        _pauseResume.Content = _state == State.Paused ? PlayGlyph : PauseGlyph;
        _idleButtons.Visibility = _state == State.Idle ? Visibility.Visible : Visibility.Collapsed;
        _runningButtons.Visibility = _state is State.Running or State.Paused ? Visibility.Visible : Visibility.Collapsed;
        _doneButtons.Visibility = _state == State.Done ? Visibility.Visible : Visibility.Collapsed;
        if (Priority != before) Changed?.Invoke();
    }
}
