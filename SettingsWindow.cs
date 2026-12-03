using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;

namespace Ilha;

/// <summary>
/// Tela de Configurações: uma janela comum (pega o foco, aparece na barra de tarefas), aberta pelo menu.
/// Cada controle grava na hora; a ilha aplica pelo Settings.Changed.
/// </summary>
sealed class SettingsWindow : Window
{
    static SettingsWindow? _open;

    // Cores próprias, fora da personalização: uma cor de texto ruim na ilha não pode deixar esta tela ilegível.
    static readonly Brush Fg = Ui.Gray(0xF5), Muted = Ui.Gray(0xB4);

    // Cores prontas, também usadas pela aba Aparência da ilha (AppearanceModule).
    internal static readonly (string Name, int Rgb)[] TextColors =
        [("Branco", 0xF5F5F5), ("Gelo", 0xDCE8FF), ("Creme", 0xFFF0D6), ("Menta", 0xD6FFE9), ("Rosa", 0xFFDDE7), ("Lavanda", 0xE6DDFF), ("Grafite", 0x1C1C1E)];
    internal static readonly (string Name, int Rgb)[] AccentColors =
        [("Branco", 0xF5F5F5), ("Laranja", 0xFF9F0A), ("Amarelo", 0xFFD60A), ("Verde", 0x30D158), ("Ciano", 0x64D2FF), ("Azul", 0x0A84FF), ("Roxo", 0xBF5AF2), ("Rosa", 0xFF375F)];
    internal static readonly (string Name, int Rgb)[] BackgroundColors =
        [("Preto", 0x000000), ("Grafite", 0x1C1C1E), ("Azul-noite", 0x0A1A33), ("Floresta", 0x0B2A1E), ("Vinho", 0x330A16), ("Ameixa", 0x24103A), ("Café", 0x2A1C10), ("Névoa", 0xF2F2F7)];
    // Galeria de temas (aba Aparência): texto, destaque e fundo que combinam; "Claro" é o tema claro.
    internal static readonly (string Name, int Text, int Accent, int Back)[] Themes =
        [("Escuro", 0xF5F5F5, 0xF5F5F5, 0x000000), ("Claro", 0x1C1C1E, 0x0A84FF, 0xF2F2F7), ("Meia-noite", 0xDCE8FF, 0x64D2FF, 0x0A1A33),
         ("Floresta", 0xD6FFE9, 0x30D158, 0x0B2A1E), ("Vinho", 0xFFDDE7, 0xFF375F, 0x330A16), ("Ameixa", 0xE6DDFF, 0xBF5AF2, 0x24103A), ("Café", 0xFFF0D6, 0xFF9F0A, 0x2A1C10)];

    // Bolinha de cor: o Button dá teclado (Tab + Espaço) e leitor de tela; o modelo desenha a cor com um contorno fino
    // (o preto aparece sobre fundo escuro) e, separado por uma folga, o anel de escolhida (BorderBrush), visível até no branco.
    static readonly ControlTemplate SwatchTemplate = (ControlTemplate)XamlReader.Parse(
        "<ControlTemplate TargetType='Button' xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'>" +
        "<Grid Background='Transparent'><Ellipse StrokeThickness='2' Stroke='{TemplateBinding BorderBrush}'/>" +
        "<Ellipse Margin='4' StrokeThickness='1' Stroke='#40FFFFFF' Fill='{TemplateBinding Background}'/></Grid>" +
        "</ControlTemplate>");

    /// <summary>
    /// Fileira de bolinhas de cor; a escolhida ganha o anel <paramref name="selected"/>. Acompanha o Settings.Changed
    /// enquanto está na tela, então a ilha e esta janela mostram sempre a mesma escolha.
    /// </summary>
    internal static WrapPanel SwatchRow(string label, (string Name, int Rgb)[] presets, Func<int> get, Action<int> set,
        double size, Brush selected)
    {
        var row = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };
        foreach (var (name, rgb) in presets)
        {
            var swatch = new Button
            {
                Template = SwatchTemplate, Width = size, Height = size, Background = new SolidColorBrush(Ui.Rgb(rgb)), Tag = rgb,
                ToolTip = name, Cursor = Cursors.Hand, Margin = new Thickness(0, 0, size / 8, 2),
            };
            AutomationProperties.SetName(swatch, $"{label}: {name}");
            swatch.Click += (_, _) => set(rgb);
            row.Children.Add(swatch);
        }
        void Mark() { foreach (var b in row.Children.OfType<Button>().Where(b => b.Tag is int)) b.BorderBrush = (int)b.Tag == get() ? selected : Brushes.Transparent; }
        row.Loaded += (_, _) => { Mark(); Settings.Changed += Mark; };
        row.Unloaded += (_, _) => Settings.Changed -= Mark;
        return row;
    }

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
        MaxHeight = SystemParameters.WorkArea.Height - 40;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Background = new SolidColorBrush(Color.FromRgb(0x1C, 0x1C, 0x1E));
        Foreground = Fg;
        FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI");   // janela comum: não segue a fonte da ilha

        var panel = new StackPanel { Margin = new Thickness(20) };

        panel.Children.Add(Header("Aparência", first: true));
        panel.Children.Add(Caption("Fonte"));
        var preview = new TextBlock { Text = "PROTAGONISTAS · 12:34 · Ação e coração", FontSize = 15, Foreground = Fg, Margin = new Thickness(0, 2, 0, 0) };
        var fonts = new ComboBox
        {
            ItemsSource = Fonts.SystemFontFamilies.Select(f => f.Source).Distinct().Order().ToList(),
            SelectedItem = Settings.FontName, Margin = new Thickness(0, 4, 0, 0),
        };
        AutomationProperties.SetName(fonts, "Fonte");
        void ShowFont(string name) => preview.FontFamily = new FontFamily(name + ", Segoe UI");
        ShowFont(Settings.FontName);
        fonts.SelectionChanged += (_, _) => { if (fonts.SelectedItem is string f) { Settings.FontName = f; ShowFont(f); } };
        panel.Children.Add(fonts);
        panel.Children.Add(preview);

        panel.Children.Add(Swatches("Cor do texto", TextColors, () => Settings.TextColor, v => Settings.TextColor = v));
        panel.Children.Add(Swatches("Cor de destaque (barras de volume, botão Permitir)", AccentColors, () => Settings.AccentColor, v => Settings.AccentColor = v));
        panel.Children.Add(Swatches("Cor do fundo", BackgroundColors, () => Settings.BackgroundColor, v => Settings.BackgroundColor = v));
        var solid = new CheckBox { Content = "Fundo sólido em vez de vidro", Foreground = Fg, IsChecked = Settings.SolidBackground, Margin = new Thickness(0, 8, 0, 4) };
        OnToggle(solid, v => Settings.SolidBackground = v);
        panel.Children.Add(solid);
        panel.Children.Add(Hint("No vidro, a cor do fundo tinge a película. Sólido também gasta menos, porque a ilha para de copiar a tela."));
        var animate = new CheckBox { Content = "Animações sempre, mesmo com as do Windows desligadas", Foreground = Fg, IsChecked = Settings.AlwaysAnimate, Margin = new Thickness(0, 8, 0, 4) };
        OnToggle(animate, v => Settings.AlwaysAnimate = v);
        panel.Children.Add(animate);
        panel.Children.Add(Hint(SystemParameters.ClientAreaAnimation
            ? "As animações do Windows estão ligadas: a ilha já se mexe."
            : "As animações do Windows estão desligadas (Mostrar animações no Windows). Sem esta opção, a ilha fica parada."));
        var reset = new Button { Content = "Restaurar a aparência padrão", HorizontalAlignment = HorizontalAlignment.Left, Padding = new Thickness(10, 4, 10, 4), Margin = new Thickness(0, 10, 0, 0) };
        reset.Click += (_, _) => { Settings.ResetAppearance(); Close(); ShowOrFocus(); };   // reabre para os controles mostrarem o padrão
        panel.Children.Add(reset);

        panel.Children.Add(Header("Comportamento"));
        panel.Children.Add(Slider("Abrir ao passar o mouse depois de", "ms", 0, 800, Settings.OpenDelayMs, v => Settings.OpenDelayMs = v));
        panel.Children.Add(Slider("Fechar depois que o cursor sai", "ms", 100, 1500, Settings.CloseDelayMs, v => Settings.CloseDelayMs = v));
        panel.Children.Add(Slider("Tamanho da ilha", "%", 80, 130, Settings.ScalePercent, v => Settings.ScalePercent = v));

        var perApp = new CheckBox
        {
            Content = "Lembrar uma posição para cada programa em primeiro plano", Foreground = Fg, IsChecked = Settings.PerAppPosition,
            Margin = new Thickness(0, 8, 0, 4),
        };
        OnToggle(perApp, v => Settings.PerAppPosition = v);
        panel.Children.Add(perApp);
        panel.Children.Add(Hint("Ligado: arrastar a ilha com um programa na frente guarda o lugar só para ele."));
        var follow = new CheckBox { Content = "Ir para o monitor onde está o cursor", Foreground = Fg, IsChecked = Settings.FollowCursor, Margin = new Thickness(0, 8, 0, 4) };
        OnToggle(follow, v => Settings.FollowCursor = v);
        panel.Children.Add(follow);
        panel.Children.Add(Hint("Com mais de um monitor: a ilha muda de tela junto com o mouse, no mesmo lugar relativo."));

        panel.Children.Add(Caption("Esconder a ilha nestes programas (nome do processo, separados por vírgula)"));
        var hideIn = new TextBox { Text = string.Join(", ", Settings.HideIn), Margin = new Thickness(0, 4, 0, 4), Padding = new Thickness(4) };
        hideIn.LostFocus += (_, _) => Settings.HideIn = hideIn.Text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        panel.Children.Add(hideIn);
        panel.Children.Add(Hint("Ex.: Teams, obs64. Em tela cheia (jogo, vídeo) ela já some sozinha."));

        var idle = new CheckBox { Content = "Ficar transparente quando não há nada acontecendo", Foreground = Fg, IsChecked = Settings.IdleFade, Margin = new Thickness(0, 8, 0, 4) };
        OnToggle(idle, v => Settings.IdleFade = v);
        panel.Children.Add(idle);
        panel.Children.Add(Hint("Sem atividade e com o mouse longe, depois de 5 s a ilha compacta fica a 35%; volta ao passar o mouse."));

        // Abas: esconder (o módulo continua funcionando na compacta) e mudar a ordem.
        panel.Children.Add(Caption("Abas da ilha (desmarque para esconder; ↑ ↓ mudam a ordem)"));
        var tabs = new StackPanel { Margin = new Thickness(0, 4, 0, 0) };
        panel.Children.Add(tabs);
        void FillTabs()
        {
            tabs.Children.Clear();
            var pages = Application.Current.Windows.OfType<IslandWindow>().FirstOrDefault()?.Pages.ToList() ?? [];
            var order = pages.Select(p => p.Page).ToList();
            for (int i = 0; i < pages.Count; i++)
            {
                var (page, visible) = pages[i];
                int at = i;
                var check = new CheckBox { Content = page, Foreground = Fg, IsChecked = visible, Width = 250, VerticalAlignment = VerticalAlignment.Center };
                OnToggle(check, show =>
                {
                    var hidden = Settings.HiddenPages.ToList();
                    if (show) hidden.Remove(page); else hidden.Add(page);
                    Settings.HiddenPages = hidden.Distinct().ToArray();
                });
                var up = new Button { Content = "↑", Width = 28, Margin = new Thickness(4, 0, 0, 0), IsEnabled = i > 0 };
                var down = new Button { Content = "↓", Width = 28, Margin = new Thickness(4, 0, 0, 0), IsEnabled = i < pages.Count - 1 };
                AutomationProperties.SetName(up, "Subir " + page);
                AutomationProperties.SetName(down, "Descer " + page);
                up.Click += (_, _) => Move(at, -1);
                down.Click += (_, _) => Move(at, +1);
                tabs.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 1, 0, 1), Children = { check, up, down } });
            }
            void Move(int i, int step)
            {
                (order[i], order[i + step]) = (order[i + step], order[i]);
                Settings.PageOrder = order.ToArray();
                FillTabs();
            }
        }
        FillTabs();

        // Widgets de área de trabalho: cada botão abre um novo (arrastar move; botão direito: tamanho ou fechar).
        panel.Children.Add(Header("Widgets da área de trabalho"));
        panel.Children.Add(Hint("Ficam atrás das janelas. Arraste para mover; botão direito troca o tamanho ou fecha."));
        var add = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) };
        foreach (var kind in Widgets.Kinds)
        {
            var b = new Button { Content = "+ " + kind, Padding = new Thickness(10, 3, 10, 3), Margin = new Thickness(0, 0, 6, 4) };
            b.Click += (_, _) => Widgets.Add(kind);
            add.Children.Add(b);
        }
        var closeAll = new Button { Content = "Fechar todos", Padding = new Thickness(10, 3, 10, 3), Margin = new Thickness(0, 0, 6, 4) };
        closeAll.Click += (_, _) => Widgets.RemoveAll();
        add.Children.Add(closeAll);
        panel.Children.Add(add);

        // Conjuntos: os widgets de agora guardados com um nome; clicar no nome troca os abertos pelos do conjunto.
        panel.Children.Add(Hint("Conjuntos: guarde os widgets de agora com um nome e troque entre eles depois."));
        var setName = new TextBox { Width = 170, Margin = new Thickness(0, 0, 6, 4), VerticalContentAlignment = VerticalAlignment.Center };
        System.Windows.Automation.AutomationProperties.SetName(setName, "Nome do conjunto");
        var saveSet = new Button { Content = "Salvar conjunto", Padding = new Thickness(10, 3, 10, 3), Margin = new Thickness(0, 0, 6, 4) };
        var sets = new WrapPanel();
        void FillSets()
        {
            sets.Children.Clear();
            foreach (var name in Widgets.Sets())
            {
                var open = new Button { Content = name, Padding = new Thickness(10, 3, 10, 3), ToolTip = "Abrir este conjunto (troca os widgets abertos)" };
                System.Windows.Automation.AutomationProperties.SetName(open, "Abrir conjunto " + name);
                open.Click += (_, _) => Widgets.OpenSet(name);
                var delete = new Button { Content = "×", Padding = new Thickness(6, 3, 6, 3), ToolTip = "Apagar o conjunto (os widgets abertos ficam)" };
                System.Windows.Automation.AutomationProperties.SetName(delete, "Apagar conjunto " + name);
                delete.Click += (_, _) => { Widgets.DeleteSet(name); FillSets(); };
                sets.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 8, 4), Children = { open, delete } });
            }
        }
        saveSet.Click += (_, _) =>
        {
            string name = setName.Text.Trim().Replace('\\', '/');   // "\" separa chaves no registro
            if (name.Length == 0) return;
            Widgets.SaveSet(name);
            setName.Clear();
            FillSets();
        };
        FillSets();
        panel.Children.Add(new WrapPanel { Margin = new Thickness(0, 4, 0, 0), Children = { setName, saveSet } });
        panel.Children.Add(sets);

        // Diagnóstico: o que funciona nesta máquina, item a item; o relatório copia para mandar a alguém.
        panel.Children.Add(Header("Diagnóstico"));
        var results = new StackPanel { Margin = new Thickness(0, 6, 0, 0) };
        string report = "";
        var check = new Button { Content = "Conferir agora", HorizontalAlignment = HorizontalAlignment.Left, Padding = new Thickness(10, 4, 10, 4), Margin = new Thickness(0, 8, 0, 0) };
        var copy = new Button { Content = "Copiar relatório", HorizontalAlignment = HorizontalAlignment.Left, Padding = new Thickness(10, 4, 10, 4), Margin = new Thickness(8, 8, 0, 0), IsEnabled = false };
        check.Click += async (_, _) =>
        {
            check.IsEnabled = false;
            results.Children.Clear();
            var items = await Diagnostics.CheckAsync();
            foreach (var (ok, text) in items)
                results.Children.Add(new TextBlock
                {
                    Text = (ok switch { true => "✓  ", false => "✗  ", null => "•  " }) + text, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 2),
                    Foreground = ok == false ? new SolidColorBrush(Color.FromRgb(0xFF, 0x6B, 0x6B)) : Fg,
                });
            report = string.Join(Environment.NewLine, items.Select(i => (i.Ok switch { true => "[ok] ", false => "[falha] ", null => "[info] " }) + i.Text));
            check.IsEnabled = copy.IsEnabled = true;
        };
        copy.Click += (_, _) => { try { Clipboard.SetText(report); copy.Content = "Copiado"; } catch (System.Runtime.InteropServices.ExternalException) { } };
        panel.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Children = { check, copy } });
        panel.Children.Add(results);
        Content = new ScrollViewer { Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    }

    // Checked/Unchecked, não Click: marcar pela UI Automation (leitor de tela) não dispara Click e a opção não valia.
    static void OnToggle(CheckBox box, Action<bool> set)
    {
        box.Checked += (_, _) => set(true);
        box.Unchecked += (_, _) => set(false);
    }

    static TextBlock Header(string text, bool first = false) =>
        new() { Text = text, Foreground = Fg, FontSize = 15, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, first ? 0 : 22, 0, 0) };

    static TextBlock Caption(string text) => new() { Text = text, Foreground = Fg, Margin = new Thickness(0, 10, 0, 0), TextWrapping = TextWrapping.Wrap };

    static TextBlock Hint(string text) => new() { Text = text, Foreground = Muted, FontSize = 11, TextWrapping = TextWrapping.Wrap };

    static FrameworkElement Slider(string label, string unit, int min, int max, int value, Action<int> save)
    {
        var caption = Caption($"{label}: {value} {unit}");
        var slider = new Slider { Minimum = min, Maximum = max, Value = value, TickFrequency = 10, IsSnapToTickEnabled = true, Margin = new Thickness(0, 4, 0, 0) };
        slider.ValueChanged += (_, e) => { caption.Text = $"{label}: {(int)e.NewValue} {unit}"; save((int)e.NewValue); };
        return new StackPanel { Children = { caption, slider } };
    }

    // Cores prontas e "Outra…" (o seletor de cores do Windows).
    static FrameworkElement Swatches(string label, (string Name, int Rgb)[] presets, Func<int> get, Action<int> set)
    {
        var row = SwatchRow(label, presets, get, set, 32, Fg);
        row.Margin = new Thickness(0, 6, 0, 0);
        var other = new Button { Content = "Outra…", Padding = new Thickness(8, 2, 8, 2), Margin = new Thickness(2, 0, 0, 4), VerticalAlignment = VerticalAlignment.Center };
        other.Click += (_, _) =>
        {
            using var dialog = new System.Windows.Forms.ColorDialog { FullOpen = true, Color = System.Drawing.Color.FromArgb(unchecked((int)0xFF000000) | get()) };
            if (dialog.ShowDialog() == System.Windows.Forms.DialogResult.OK) set(dialog.Color.ToArgb() & 0xFFFFFF);
        };
        row.Children.Add(other);
        return new StackPanel { Children = { Caption(label), row } };
    }
}
