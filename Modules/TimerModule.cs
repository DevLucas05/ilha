using System.Diagnostics;
using System.Media;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace Ilha;

/// <summary>
/// Timer, Pomodoro (25 de foco / 5 de pausa, alternando sozinho), cronômetro e alarme por horário, como no Atoll.
/// Rodando, a contagem fica na compacta com um anel de progresso; no fim, "Acabou" (ou "Alarme 07:30") em laranja
/// e o som de exclamação do Windows, até ser dispensado (ou 1 min).
/// </summary>
sealed class TimerModule : IIslandModule
{
    enum Mode { Countdown, Pomodoro, Stopwatch, Alarm }
    enum State { Idle, Running, Paused, Done }
    const string TimerGlyph = "", PauseGlyph = "", PlayGlyph = "", CancelGlyph = "";
    static readonly TimeSpan Focus = TimeSpan.FromMinutes(25), Break = TimeSpan.FromMinutes(5);
    static readonly Brush Orange = Freeze(new SolidColorBrush(Color.FromRgb(0xFF, 0x9F, 0x0A)));

    readonly DispatcherTimer _tick = new() { Interval = TimeSpan.FromMilliseconds(250) };
    readonly DispatcherTimer _doneTimeout = new() { Interval = TimeSpan.FromMinutes(1) };
    readonly DispatcherTimer _flash = new() { Interval = TimeSpan.FromSeconds(5) };
    readonly TextBlock _compactText = Ui.Label(13, Ui.Text, FontWeights.SemiBold);
    readonly Path _ring = new() { Stroke = Orange, StrokeThickness = 2, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round };
    readonly TextBlock _label = Ui.Label(15, Ui.Text, FontWeights.SemiBold);
    readonly StackPanel _idleButtons, _runningButtons, _doneButtons, _idleExtras;
    readonly Button _pauseResume, _addMinute;
    readonly TextBox _alarmTime = new();
    Mode _mode;
    State _state;
    DateTime _end;           // contagem regressiva rodando: quando acaba
    TimeSpan _left;          // contagem regressiva pausada: quanto falta
    TimeSpan _length;        // duração total, para o anel
    DateTime _startedAt;     // cronômetro rodando
    TimeSpan _elapsed;       // cronômetro pausado
    bool _focus = true;      // Pomodoro: foco ou pausa
    bool _flashing;

    public FrameworkElement CompactView { get; }
    public FrameworkElement ExpandedView { get; }
    public int Priority => _state switch
    {
        State.Done => 95,
        _ when _flashing => 95,
        State.Running => 60,
        State.Paused => 20,
        _ => 0,
    };
    public event Action? Changed;

    static TimerModule()
    {
        Debug.Assert(Display(TimeSpan.FromSeconds(271.2)) == "4:32");
        var nine = new DateTime(2026, 12, 3, 9, 0, 0);
        Debug.Assert(NextAt("07:30", nine) == new DateTime(2026, 12, 4, 7, 30, 0) && NextAt("9:30", nine) == nine.AddMinutes(30));
    }

    public TimerModule()
    {
        var ringTrack = new Ellipse { Width = 16, Height = 16, Stroke = Ui.Track, StrokeThickness = 2 };
        var glyph = new TextBlock { FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = 8, Text = TimerGlyph, Foreground = Orange, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        var ring = new Grid { Width = 16, Height = 16, VerticalAlignment = VerticalAlignment.Center, Children = { ringTrack, _ring, glyph } };
        _compactText.Margin = new Thickness(6, 0, 0, 0);
        CompactView = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Children = { ring, _compactText } };

        _idleButtons = Buttons(
            Text("1 min", () => StartCountdown(TimeSpan.FromMinutes(1))),
            Text("5 min", () => StartCountdown(TimeSpan.FromMinutes(5))),
            Text("15 min", () => StartCountdown(TimeSpan.FromMinutes(15))),
            Text("25 min", () => StartCountdown(TimeSpan.FromMinutes(25))));
        _alarmTime.Width = 52;
        _alarmTime.Text = "07:30";
        _alarmTime.Background = Ui.Track;
        _alarmTime.Foreground = Ui.Text;
        _alarmTime.CaretBrush = Ui.Text;
        _alarmTime.BorderThickness = new Thickness(0);
        _alarmTime.Padding = new Thickness(6, 3, 6, 3);
        _alarmTime.FontFamily = Ui.TextFont;
        _alarmTime.FontSize = 12;
        _alarmTime.VerticalContentAlignment = VerticalAlignment.Center;
        _alarmTime.KeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; StartAlarm(); } };
        _idleExtras = Buttons(Text("Pomodoro", StartPomodoro), Text("Cronômetro", StartStopwatch), _alarmTime, Text("Alarme", StartAlarm));
        _idleExtras.Margin = new Thickness(0, 8, 0, 0);
        _idleExtras.HorizontalAlignment = HorizontalAlignment.Right;
        _pauseResume = Ui.Button(PauseGlyph, 14, PauseResume);
        _addMinute = Text("+1 min", AddMinute);
        _runningButtons = Buttons(_addMinute, _pauseResume, Ui.Button(CancelGlyph, 12, Reset));
        _doneButtons = Buttons(Text("OK", Reset));
        var buttons = new Grid { HorizontalAlignment = HorizontalAlignment.Right, Children = { _idleButtons, _runningButtons, _doneButtons } };
        ExpandedView = new StackPanel { Children = { new Grid { Children = { _label, buttons } }, _idleExtras } };

        _tick.Tick += (_, _) => Refresh();
        _doneTimeout.Tick += (_, _) => Reset();
        _flash.Tick += (_, _) => { _flash.Stop(); _flashing = false; Changed?.Invoke(); };
        Refresh();
    }

    static T Freeze<T>(T f) where T : Freezable { f.Freeze(); return f; }

    static Button Text(string text, Action onClick) => Ui.Button(text, 12, onClick, text: true);

    static StackPanel Buttons(params FrameworkElement[] items)
    {
        var panel = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var item in items) { item.Margin = new Thickness(6, 0, 0, 0); panel.Children.Add(item); }
        return panel;
    }

    // Arredonda para cima, como o iPhone: com 4:31,2 faltando mostra 4:32 e só chega a 0:00 no fim.
    static string Display(TimeSpan left) => Ui.Clock(TimeSpan.FromSeconds(Math.Ceiling(Math.Max(0, left.TotalSeconds))));

    // Próxima vez que o relógio marca "HH:mm" (hoje, ou amanhã se já passou); null se não for um horário.
    static DateTime? NextAt(string text, DateTime now)
    {
        if (!TimeSpan.TryParse(text.Trim(), out var time) || time < TimeSpan.Zero || time >= TimeSpan.FromDays(1)) return null;
        var at = now.Date + time;
        return at > now ? at : at.AddDays(1);
    }

    void StartCountdown(TimeSpan length) { _mode = Mode.Countdown; Run(length); }

    void StartPomodoro() { _mode = Mode.Pomodoro; _focus = true; Run(Focus); }

    void StartAlarm()
    {
        if (NextAt(_alarmTime.Text, DateTime.Now) is not { } at) { _alarmTime.Foreground = Orange; return; }   // horário inválido
        _alarmTime.Foreground = Ui.Text;
        _mode = Mode.Alarm;
        Run(at - DateTime.Now);
    }

    void StartStopwatch()
    {
        _mode = Mode.Stopwatch;
        _elapsed = TimeSpan.Zero;
        _startedAt = DateTime.UtcNow;
        _state = State.Running;
        _tick.Start();
        Refresh();
    }

    void Run(TimeSpan length)
    {
        _length = length;
        _end = DateTime.UtcNow + length;
        _state = State.Running;
        _tick.Start();
        Refresh();
    }

    void AddMinute()
    {
        if (_state == State.Running) _end += TimeSpan.FromMinutes(1);
        else _left += TimeSpan.FromMinutes(1);
        _length += TimeSpan.FromMinutes(1);
        Refresh();
    }

    void PauseResume()
    {
        bool stopwatch = _mode == Mode.Stopwatch;
        if (_state == State.Running)
        {
            if (stopwatch) _elapsed += DateTime.UtcNow - _startedAt; else _left = _end - DateTime.UtcNow;
            _state = State.Paused;
            _tick.Stop();
        }
        else
        {
            if (stopwatch) _startedAt = DateTime.UtcNow; else _end = DateTime.UtcNow + _left;
            _state = State.Running;
            _tick.Start();
        }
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
        if (_state == State.Running && _mode != Mode.Stopwatch && DateTime.UtcNow >= _end) PhaseEnded();

        var left = _state == State.Running ? _end - DateTime.UtcNow : _left;
        var counted = _mode == Mode.Stopwatch ? _elapsed + (_state == State.Running ? DateTime.UtcNow - _startedAt : TimeSpan.Zero) : TimeSpan.Zero;
        string time = _mode == Mode.Stopwatch ? Ui.Clock(TimeSpan.FromSeconds(Math.Floor(counted.TotalSeconds))) : Display(left);
        string doneText = _mode == Mode.Alarm ? $"Alarme {_alarmTime.Text.Trim()}" : "Acabou";
        _label.Text = _state switch
        {
            State.Idle => "Timer",
            State.Done => doneText,
            _ when _mode == Mode.Pomodoro => $"{(_focus ? "Foco" : "Pausa")} {time}",
            _ when _mode == Mode.Alarm => $"Alarme {_alarmTime.Text.Trim()} · {time}",
            _ => time,
        };
        _compactText.Text = _state == State.Done ? doneText
            : _flashing && _mode == Mode.Pomodoro ? (_focus ? "Hora do foco" : "Hora da pausa")
            : _mode == Mode.Pomodoro ? $"{(_focus ? "Foco" : "Pausa")} {time}" : time;
        _compactText.Foreground = _state == State.Done || _flashing ? Orange : Ui.Text;
        // Anel: quanto falta (contagem) ou os segundos do minuto (cronômetro).
        double fraction = _mode == Mode.Stopwatch ? counted.TotalSeconds % 60 / 60
            : _length > TimeSpan.Zero ? Math.Clamp(left / _length, 0, 1) : 0;
        _ring.Data = Arc(_state == State.Done ? 1 : fraction);
        _pauseResume.Content = _state == State.Paused ? PlayGlyph : PauseGlyph;
        _addMinute.Visibility = _mode == Mode.Stopwatch ? Visibility.Collapsed : Visibility.Visible;
        _idleButtons.Visibility = _idleExtras.Visibility = _state == State.Idle ? Visibility.Visible : Visibility.Collapsed;
        _runningButtons.Visibility = _state is State.Running or State.Paused ? Visibility.Visible : Visibility.Collapsed;
        _doneButtons.Visibility = _state == State.Done ? Visibility.Visible : Visibility.Collapsed;
        if (Priority != before) Changed?.Invoke();
    }

    // Fim de uma fase: Pomodoro troca foco/pausa sozinho e avisa por 5 s; os outros modos acabam.
    void PhaseEnded()
    {
        SystemSounds.Exclamation.Play();
        if (_mode == Mode.Pomodoro)
        {
            _focus = !_focus;
            Run(_focus ? Focus : Break);
            _flashing = true;
            _flash.Stop();
            _flash.Start();
            return;
        }
        _state = State.Done;
        _tick.Stop();
        _doneTimeout.Start();
    }

    // Arco de 16×16 a partir do topo, no sentido horário; fração de 0 a 1.
    static Geometry Arc(double fraction)
    {
        if (fraction >= 0.999) return new EllipseGeometry(new Point(8, 8), 7, 7);
        if (fraction <= 0.001) return Geometry.Empty;
        double a = fraction * 2 * Math.PI;
        var end = new Point(8 + 7 * Math.Sin(a), 8 - 7 * Math.Cos(a));
        var figure = new PathFigure { StartPoint = new Point(8, 1), Segments = { new ArcSegment(end, new Size(7, 7), 0, fraction > 0.5, SweepDirection.Clockwise, true) } };
        return new PathGeometry { Figures = { figure } };
    }
}
