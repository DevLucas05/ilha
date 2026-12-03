using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Ilha;

/// <summary>
/// Tela de Configurações: uma janela comum (pega o foco, aparece na barra de tarefas), aberta pelo menu.
/// Cada controle grava na hora; a ilha aplica pelo Settings.Changed.
/// </summary>
sealed class SettingsWindow : Window
{
    static SettingsWindow? _open;

    public static void ShowOrFocus()
    {
        if (_open != null) { _open.Activate(); return; }
        _open = new SettingsWindow();
        _open.Closed += (_, _) => _open = null;
        _open.Show();
        _open.Activate();
    }

    SettingsWindow()
    {
        Title = "Ilha — Configurações";
        Width = 420;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Background = new SolidColorBrush(Color.FromRgb(0x1C, 0x1C, 0x1E));
        Foreground = Ui.Text;
        FontFamily = Ui.TextFont;

        var panel = new StackPanel { Margin = new Thickness(20) };
        panel.Children.Add(Slider("Abrir ao passar o mouse depois de", "ms", 0, 800, Settings.OpenDelayMs, v => Settings.OpenDelayMs = v));
        panel.Children.Add(Slider("Fechar depois que o cursor sai", "ms", 100, 1500, Settings.CloseDelayMs, v => Settings.CloseDelayMs = v));
        panel.Children.Add(Slider("Tamanho da ilha", "%", 80, 130, Settings.ScalePercent, v => Settings.ScalePercent = v));

        var perApp = new CheckBox
        {
            Content = "Lembrar uma posição para cada programa em primeiro plano", Foreground = Ui.Text, IsChecked = Settings.PerAppPosition,
            Margin = new Thickness(0, 8, 0, 4),
        };
        perApp.Click += (_, _) => Settings.PerAppPosition = perApp.IsChecked == true;
        panel.Children.Add(perApp);
        panel.Children.Add(Hint("Ligado: arrastar a ilha com um programa na frente guarda o lugar só para ele."));

        panel.Children.Add(Caption("Esconder a ilha nestes programas (nome do processo, separados por vírgula)"));
        var hideIn = new TextBox { Text = string.Join(", ", Settings.HideIn), Margin = new Thickness(0, 4, 0, 4), Padding = new Thickness(4) };
        hideIn.LostFocus += (_, _) => Settings.HideIn = hideIn.Text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        panel.Children.Add(hideIn);
        panel.Children.Add(Hint("Ex.: Teams, obs64. Em tela cheia (jogo, vídeo) ela já some sozinha."));
        Content = panel;
    }

    static TextBlock Caption(string text) => new() { Text = text, Foreground = Ui.Text, Margin = new Thickness(0, 10, 0, 0), TextWrapping = TextWrapping.Wrap };

    static TextBlock Hint(string text) => new() { Text = text, Foreground = Ui.Dim, FontSize = 11, TextWrapping = TextWrapping.Wrap };

    static FrameworkElement Slider(string label, string unit, int min, int max, int value, Action<int> save)
    {
        var caption = Caption($"{label}: {value} {unit}");
        var slider = new Slider { Minimum = min, Maximum = max, Value = value, TickFrequency = 10, IsSnapToTickEnabled = true, Margin = new Thickness(0, 4, 0, 0) };
        slider.ValueChanged += (_, e) => { caption.Text = $"{label}: {(int)e.NewValue} {unit}"; save((int)e.NewValue); };
        return new StackPanel { Children = { caption, slider } };
    }
}
