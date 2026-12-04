using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Ilha;

/// <summary>
/// Aba Aparência da ilha: tema pronto (claro ou escuro), cores do texto, de destaque e do fundo, vidro, sólido ou foto,
/// fonte, efeitos e personagem, com efeito na hora. A lista completa de fontes e "outra cor" ficam na tela de
/// Configurações ("Mais opções…").
/// </summary>
sealed class AppearanceModule : IIslandModule
{
    static readonly (string Name, string Family)[] Fonts =
        [(L.T("Padrão"), "Segoe UI Variable Text"), ("Bahnschrift", "Bahnschrift"), ("Cascadia", "Cascadia Code"), ("Georgia", "Georgia"), ("Trebuchet", "Trebuchet MS")];

    readonly Button _glass, _solid, _photo, _followWindows, _always, _notch, _floating, _aura, _glow, _seasons, _liquid;
    readonly List<(Button Button, string Family)> _fonts = [];
    readonly Button _noPet, _pet;
    readonly List<(Border Frame, int Text, int Accent, int Back)> _themes = [];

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

        // Galeria: uma amostra "Aa" por tema, nas cores dele (fundo, texto e destaque); o nome fica na dica.
        var themes = new WrapPanel();
        foreach (var (name, text, accent, back) in SettingsWindow.Themes)
        {
            var sample = Ui.WithFont(new TextBlock
            {
                FontSize = 12, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                Inlines = { new System.Windows.Documents.Run("A") { Foreground = Fixed(text) }, new System.Windows.Documents.Run("a") { Foreground = Fixed(accent) } },
            });
            var frame = new Border { Width = 32, Height = 24, CornerRadius = new CornerRadius(7), Background = Fixed(back), Child = sample };
            var chip = new Button { Content = frame, Padding = new Thickness(0), Margin = new Thickness(0, 0, 6, 4), ToolTip = L.F("Tema {0}", L.T(name)) };
            chip.Click += (_, _) => { Settings.TextColor = text; Settings.AccentColor = accent; Settings.BackgroundColor = back; };
            System.Windows.Automation.AutomationProperties.SetName(chip, L.F("Tema {0}", L.T(name)));
            themes.Children.Add(chip);
            _themes.Add((frame, text, accent, back));
        }
        AddRow(L.T("Tema"), themes);

        AddRow(L.T("Texto"), SettingsWindow.SwatchRow(L.T("Cor do texto"), SettingsWindow.TextColors, () => Settings.TextColor, v => Settings.TextColor = v, 24, Ui.Text));
        AddRow(L.T("Destaque"), SettingsWindow.SwatchRow(L.T("Cor de destaque"), SettingsWindow.AccentColors, () => Settings.AccentColor, v => Settings.AccentColor = v, 24, Ui.Text));
        AddRow(L.T("Fundo"), SettingsWindow.SwatchRow(L.T("Cor do fundo"), SettingsWindow.BackgroundColors, () => Settings.BackgroundColor, v => Settings.BackgroundColor = v, 24, Ui.Text));

        _notch = Chip(L.T("Entalhe"), () => Settings.Floating = false);
        _floating = Chip(L.T("Flutuante"), () => Settings.Floating = true);
        AddRow(L.T("Forma"), new WrapPanel { Children = { _notch, _floating } });

        // Vidro e Sólido tiram a foto; Foto… escolhe um arquivo (a película da cor de fundo vai por cima).
        _glass = Chip(L.T("Vidro"), () => { Settings.BackgroundImage = ""; Settings.SolidBackground = false; });
        _solid = Chip(L.T("Sólido"), () => { Settings.BackgroundImage = ""; Settings.SolidBackground = true; });
        _photo = Chip(L.T("Foto…"), PickPhoto);
        AddRow(L.T("Estilo"), new WrapPanel { Children = { _glass, _solid, _photo } });

        var fonts = new WrapPanel();
        foreach (var (name, family) in Fonts)
        {
            var chip = Chip(name, () => Settings.FontName = family);
            chip.FontFamily = new FontFamily(family + ", Segoe UI");   // cada opção aparece na própria fonte
            fonts.Children.Add(chip);
            _fonts.Add((chip, family));
        }
        AddRow(L.T("Fonte"), fonts);

        // As animações do Windows desligadas ("melhor desempenho") paravam a ilha inteira; aqui dá para mantê-la animada.
        _followWindows = Chip(L.T("Seguir o Windows"), () => Settings.AlwaysAnimate = false);
        _always = Chip(L.T("Sempre"), () => Settings.AlwaysAnimate = true);
        AddRow(L.T("Animações"), new WrapPanel { Children = { _followWindows, _always } });

        // Liga e desliga cada um com um clique (aceso = ligado).
        _aura = Chip("Aura", () => Settings.Aura = !Settings.Aura);
        _aura.ToolTip = L.T("A borda da ilha acende com o som que está tocando");
        _seasons = Chip(L.T("Estações"), () => Settings.Seasons = !Settings.Seasons);
        _seasons.ToolTip = L.T("Partículas da estação do ano dentro da ilha compacta");
        _glow = Chip(L.T("Brilho"), () => Settings.Glow = !Settings.Glow);
        _glow.ToolTip = L.T("Um brilho na cor de destaque respira dentro da ilha, cresce com o som e segue o mouse");
        _liquid = Chip(L.T("Física"), () => Settings.Liquid = !Settings.Liquid);   // curto: os 4 efeitos cabem numa linha
        _liquid.ToolTip = L.T("A ilha estica ao ser arrastada e balança ao parar");
        AddRow(L.T("Efeitos"), new WrapPanel { Children = { _aura, _glow, _seasons, _liquid } });

        // Personagem: "Nenhum" ou um dos desenhos; ‹ › trocam e o chip do meio mostra o desenho (8 não cabem em chips).
        _noPet = Chip(L.T("Nenhum"), () => Settings.Pet = "");
        _pet = Chip("", () => { if (Settings.Pet == "") Settings.Pet = PetLayer.Characters[0].Id; });
        _pet.Padding = new Thickness(6, 1, 10, 1);
        var previousPet = Chip("‹", () => StepPet(-1));
        var nextPet = Chip("›", () => StepPet(1));
        previousPet.ToolTip = nextPet.ToolTip = L.T("Trocar de personagem");
        AddRow(L.T("Personagem"), new WrapPanel { Children = { _noPet, previousPet, _pet, nextPet } });

        var more = Chip(L.T("Mais opções…"), SettingsWindow.ShowOrFocus);
        var reset = Chip(L.T("Restaurar"), Settings.ResetAppearance);   // curto: o chip do idioma cabe na mesma linha
        reset.ToolTip = L.T("Restaurar a aparência padrão");
        // Idioma: o chip mostra o outro idioma; clicar troca e reabre a ilha (os textos são lidos ao abrir).
        var next = L.Available[(Array.FindIndex(L.Available, l => l.Code == Settings.Language) + 1) % L.Available.Length];
        var language = Chip(next.Name, () => { Settings.Language = next.Code; App.Restart(); });
        language.ToolTip = L.F("Mudar o idioma para {0} (reabre a ilha)", next.Name);
        AddRow("", new WrapPanel { Children = { more, reset, language } });

        ExpandedView = grid;
        grid.Loaded += (_, _) => { Mark(); Settings.Changed += Mark; };
        grid.Unloaded += (_, _) => Settings.Changed -= Mark;
    }

    static void PickPhoto()
    {
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = L.T("Foto de fundo da ilha"),
            Filter = L.T("Imagens") + "|*.jpg;*.jpeg;*.png;*.bmp;*.gif;*.webp",
            InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyPictures),
        };
        if (dialog.ShowDialog() == true) Settings.BackgroundImage = dialog.FileName;
    }

    static Button Chip(string text, Action onClick)
    {
        var b = Ui.Button(text, 12, onClick, text: true);
        b.Margin = new Thickness(0, 0, 6, 4);
        return b;
    }

    static SolidColorBrush Fixed(int rgb)
    {
        var b = new SolidColorBrush(Ui.Rgb(rgb));
        b.Freeze();
        return b;
    }

    // Escolhido = aceso, na cor do texto com o texto na cor do fundo, como os botões ligados da aba Controles.
    void Mark()
    {
        bool photo = Settings.BackgroundImage.Length > 0, solid = Settings.SolidBackground;
        string font = Settings.FontName;
        Light(_glass, !photo && !solid);
        Light(_solid, !photo && solid);
        Light(_photo, photo);
        Light(_notch, !Settings.Floating);
        Light(_floating, Settings.Floating);
        Light(_aura, Settings.Aura);
        Light(_glow, Settings.Glow);
        Light(_seasons, Settings.Seasons);
        Light(_liquid, Settings.Liquid);
        Light(_followWindows, !Settings.AlwaysAnimate);
        Light(_always, Settings.AlwaysAnimate);
        foreach (var (button, family) in _fonts) Light(button, family == font);
        Light(_noPet, Settings.Pet == "");
        Light(_pet, Settings.Pet != "");
        var shown = PetLayer.Characters.FirstOrDefault(c => c.Id == Settings.Pet) ?? PetLayer.Characters[0];
        var name = Ui.Label(12, _pet.Foreground);
        name.Text = L.T(shown.Name);
        name.VerticalAlignment = VerticalAlignment.Center;
        _pet.Content = new StackPanel { Orientation = Orientation.Horizontal, Children = { PetLayer.Preview(shown.Id), name } };
        // O tema não acende (já está nas próprias cores): o atual ganha um contorno na cor do texto.
        foreach (var (frame, text, accent, back) in _themes)
        {
            bool on = Settings.TextColor == text && Settings.AccentColor == accent && Settings.BackgroundColor == back;
            frame.BorderBrush = on ? Ui.Text : Ui.Track;
            frame.BorderThickness = new Thickness(on ? 2 : 1);
        }
    }

    // Anda na lista de personagens; de "Nenhum", a seta liga o primeiro (ou o último).
    static void StepPet(int step)
    {
        var all = PetLayer.Characters;
        int at = Array.FindIndex(all, c => c.Id == Settings.Pet);
        Settings.Pet = all[at < 0 ? (step > 0 ? 0 : all.Length - 1) : (at + step + all.Length) % all.Length].Id;
    }

    static void Light(Button b, bool on)
    {
        b.Background = on ? Ui.Text : Ui.Track;
        b.Foreground = on ? Ui.Back : Ui.Text;
    }
}
