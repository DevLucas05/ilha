using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Ilha;

/// <summary>
/// Aba Aparência da ilha: cores do texto, de destaque e do fundo, vidro ou sólido e a fonte, com efeito na hora.
/// A lista completa de fontes e "outra cor" ficam na tela de Configurações ("Mais opções…").
/// </summary>
sealed class AppearanceModule : IIslandModule
{
    static readonly (string Name, string Family)[] Fonts =
        [("Padrão", "Segoe UI Variable Text"), ("Bahnschrift", "Bahnschrift"), ("Cascadia", "Cascadia Code"), ("Georgia", "Georgia"), ("Trebuchet", "Trebuchet MS")];

    readonly Button _glass, _solid, _followWindows, _always, _notch, _floating, _aura, _seasons, _liquid;
    readonly List<(Button Button, string Family)> _fonts = [];
    readonly List<(Button Button, string Kind)> _pets = [];

    public FrameworkElement CompactView { get; } = new Grid();
    public FrameworkElement ExpandedView { get; }
    public int Priority => 0;
    public string Page => "Aparência";
    public string PageGlyph => "";   // paleta
    public event Action? Changed { add { } remove { } }   // nunca vira atividade da compacta

    public AppearanceModule()
    {
        var grid = new Grid { ColumnDefinitions = { new ColumnDefinition { Width = new GridLength(78) }, new ColumnDefinition() } };
        void AddRow(string label, FrameworkElement content)
        {
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var text = Ui.Label(12, Ui.Dim);
            text.Text = label;
            text.VerticalAlignment = VerticalAlignment.Top;
            text.Margin = new Thickness(0, 2, 0, 0);
            content.Margin = new Thickness(0, 0, 0, 8);
            Grid.SetRow(text, grid.RowDefinitions.Count - 1);
            Grid.SetRow(content, grid.RowDefinitions.Count - 1);
            Grid.SetColumn(content, 1);
            grid.Children.Add(text);
            grid.Children.Add(content);
        }

        AddRow("Texto", SettingsWindow.SwatchRow("Cor do texto", SettingsWindow.TextColors, () => Settings.TextColor, v => Settings.TextColor = v, 24, Ui.Text));
        AddRow("Destaque", SettingsWindow.SwatchRow("Cor de destaque", SettingsWindow.AccentColors, () => Settings.AccentColor, v => Settings.AccentColor = v, 24, Ui.Text));
        AddRow("Fundo", SettingsWindow.SwatchRow("Cor do fundo", SettingsWindow.BackgroundColors, () => Settings.BackgroundColor, v => Settings.BackgroundColor = v, 24, Ui.Text));

        _notch = Chip("Entalhe", () => Settings.Floating = false);
        _floating = Chip("Flutuante", () => Settings.Floating = true);
        AddRow("Forma", new WrapPanel { Children = { _notch, _floating } });

        _glass = Chip("Vidro", () => Settings.SolidBackground = false);
        _solid = Chip("Sólido", () => Settings.SolidBackground = true);
        AddRow("Estilo", new WrapPanel { Children = { _glass, _solid } });

        var fonts = new WrapPanel();
        foreach (var (name, family) in Fonts)
        {
            var chip = Chip(name, () => Settings.FontName = family);
            chip.FontFamily = new FontFamily(family + ", Segoe UI");   // cada opção aparece na própria fonte
            fonts.Children.Add(chip);
            _fonts.Add((chip, family));
        }
        AddRow("Fonte", fonts);

        // As animações do Windows desligadas ("melhor desempenho") paravam a ilha inteira; aqui dá para mantê-la animada.
        _followWindows = Chip("Seguir o Windows", () => Settings.AlwaysAnimate = false);
        _always = Chip("Sempre", () => Settings.AlwaysAnimate = true);
        AddRow("Animações", new WrapPanel { Children = { _followWindows, _always } });

        // Liga e desliga cada um com um clique (aceso = ligado).
        _aura = Chip("Aura", () => Settings.Aura = !Settings.Aura);
        _aura.ToolTip = "A borda da ilha acende com o som que está tocando";
        _seasons = Chip("Estações", () => Settings.Seasons = !Settings.Seasons);
        _seasons.ToolTip = "Partículas da estação do ano dentro da ilha compacta";
        _liquid = Chip("Física líquida", () => Settings.Liquid = !Settings.Liquid);
        _liquid.ToolTip = "A ilha estica ao ser arrastada e balança ao parar";
        AddRow("Efeitos", new WrapPanel { Children = { _aura, _seasons, _liquid } });

        var pets = new WrapPanel();
        foreach (var (name, value) in new[] { ("Nenhum", ""), ("Bolinha", "Bolinha"), ("Gato", "Gato") })
        {
            var chip = Chip(name, () => Settings.Pet = value);
            pets.Children.Add(chip);
            _pets.Add((chip, value));
        }
        AddRow("Personagem", pets);

        var more = Chip("Mais opções…", SettingsWindow.ShowOrFocus);
        var reset = Chip("Restaurar padrão", Settings.ResetAppearance);
        AddRow("", new WrapPanel { Children = { more, reset } });

        ExpandedView = grid;
        grid.Loaded += (_, _) => { Mark(); Settings.Changed += Mark; };
        grid.Unloaded += (_, _) => Settings.Changed -= Mark;
    }

    static Button Chip(string text, Action onClick)
    {
        var b = Ui.Button(text, 12, onClick, text: true);
        b.Margin = new Thickness(0, 0, 6, 4);
        return b;
    }

    // Escolhido = claro com texto preto, como os botões ligados da aba Controles.
    void Mark()
    {
        bool solid = Settings.SolidBackground;
        string font = Settings.FontName;
        Light(_glass, !solid);
        Light(_solid, solid);
        Light(_notch, !Settings.Floating);
        Light(_floating, Settings.Floating);
        Light(_aura, Settings.Aura);
        Light(_seasons, Settings.Seasons);
        Light(_liquid, Settings.Liquid);
        Light(_followWindows, !Settings.AlwaysAnimate);
        Light(_always, Settings.AlwaysAnimate);
        foreach (var (button, family) in _fonts) Light(button, family == font);
        foreach (var (button, kind) in _pets) Light(button, kind == Settings.Pet);
    }

    static void Light(Button b, bool on)
    {
        b.Background = on ? Ui.Text : Ui.Track;
        b.Foreground = on ? Brushes.Black : Ui.Text;
    }
}
