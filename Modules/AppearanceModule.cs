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

    readonly Button _glass, _solid, _photo, _followWindows, _always, _notch, _floating, _aura, _glow, _seasons, _liquid, _forceGlass;
    // Avisos honestos: por que o vidro está sem desfoque (ou sólido) e por que os efeitos animados não se mexem.
    readonly TextBlock _glassNote;
    readonly FrameworkElement _glassExtra, _motionExtra;
    readonly List<(Button Button, string Family)> _fonts = [];
    readonly Button _noPet, _pet;
    bool _importing;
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
            if (label.Length > 0) grid.Children.Add(text);   // rótulo vazio ainda tem altura de linha: a fileira escondida não sumiria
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

        _notch = Ui.Chip(L.T("Entalhe"), () => Settings.Floating = false);
        _floating = Ui.Chip(L.T("Flutuante"), () => Settings.Floating = true);
        AddRow(L.T("Forma"), new WrapPanel { Children = { _notch, _floating } });

        // Vidro e Sólido tiram a foto; Foto… escolhe um arquivo (a película da cor de fundo vai por cima).
        _glass = Ui.Chip(L.T("Vidro"), () => { Settings.BackgroundImage = ""; Settings.SolidBackground = false; });
        _solid = Ui.Chip(L.T("Sólido"), () => { Settings.BackgroundImage = ""; Settings.SolidBackground = true; });
        _photo = Ui.Chip(L.T("Foto…"), PickPhoto);
        AddRow(L.T("Estilo"), new WrapPanel { Children = { _glass, _solid, _photo } });
        // Abaixo do Estilo, só quando há o que dizer (Mark): o modo em que o vidro está e, com a gravação da NVIDIA
        // ligada, a escolha entre aparecer nas gravações (translúcido) ou o desfoque completo.
        _glassNote = Note("");
        _forceGlass = Ui.Chip(L.T("Forçar desfoque"), () => Settings.ForceGlass = !Settings.ForceGlass);
        _forceGlass.ToolTip = L.T("Desfoque completo mesmo com o Replay/Overlay da NVIDIA ligado: a ilha sai das gravações e a NVIDIA pode parar de gravar");
        AddRow("", _glassExtra = new StackPanel { Children = { _glassNote, new WrapPanel { Children = { _forceGlass } } } });

        var fonts = new WrapPanel();
        foreach (var (name, family) in Fonts)
        {
            var chip = Ui.Chip(name, () => Settings.FontName = family);
            chip.FontFamily = new FontFamily(family + ", Segoe UI");   // cada opção aparece na própria fonte
            fonts.Children.Add(chip);
            _fonts.Add((chip, family));
        }
        AddRow(L.T("Fonte"), fonts);

        // As animações do Windows desligadas ("melhor desempenho") paravam a ilha inteira; aqui dá para mantê-la animada.
        _followWindows = Ui.Chip(L.T("Seguir o Windows"), () => Settings.AlwaysAnimate = false);
        _always = Ui.Chip(L.T("Sempre"), () => Settings.AlwaysAnimate = true);
        AddRow(L.T("Animações"), new WrapPanel { Children = { _followWindows, _always } });

        // Liga e desliga cada um com um clique (aceso = ligado).
        _aura = Ui.Chip("Aura", () => Settings.Aura = !Settings.Aura);
        _aura.ToolTip = L.T("A borda da ilha acende com o som que está tocando");
        _seasons = Ui.Chip(L.T("Estações"), () => Settings.Seasons = !Settings.Seasons);
        _seasons.ToolTip = L.T("Partículas da estação do ano dentro da ilha compacta");
        _glow = Ui.Chip(L.T("Brilho"), () => Settings.Glow = !Settings.Glow);
        _glow.ToolTip = L.T("Um brilho na cor de destaque respira dentro da ilha, cresce com o som e segue o mouse");
        _liquid = Ui.Chip(L.T("Física"), () => Settings.Liquid = !Settings.Liquid);   // curto: os 4 efeitos cabem numa linha
        _liquid.ToolTip = L.T("A ilha estica ao ser arrastada e balança ao parar");
        AddRow(L.T("Efeitos"), new WrapPanel { Children = { _aura, _glow, _seasons, _liquid } });
        // Animações do Windows desligadas: Estações e Física não rodam e o Brilho fica parado (a Aura segue o som assim
        // mesmo). Com um deles ligado, avisa e oferece animar a ilha mesmo assim.
        var animateAnyway = Ui.Chip(L.T("Animar mesmo assim"), () => Settings.AlwaysAnimate = true);
        AddRow("", _motionExtra = new StackPanel { Children =
        {
            Note(L.T("As animações do Windows estão desligadas: as Estações e a Física ficam paradas e o Brilho não respira.")),
            new WrapPanel { Children = { animateAnyway } },
        } });

        // Personagem: "Nenhum" ou um dos desenhos; ‹ › trocam e o chip do meio mostra o desenho (8 não cabem em chips).
        // O último é o próprio: clicar nele importa a sua animação (de novo, para trocar).
        _noPet = Ui.Chip(L.T("Nenhum"), () => Settings.Pet = "");
        _pet = Ui.Chip("", () =>
        {
            if (Settings.Pet == PetImage.Id) ImportPet();
            else if (Settings.Pet == "") Settings.Pet = PetLayer.Characters[0].Id;
        });
        _pet.Padding = new Thickness(6, 1, 10, 1);
        var previousPet = Ui.Chip("‹", () => StepPet(-1));
        var nextPet = Ui.Chip("›", () => StepPet(1));
        previousPet.ToolTip = nextPet.ToolTip = L.T("Trocar de personagem");
        AddRow(L.T("Personagem"), new WrapPanel { Children = { _noPet, previousPet, _pet, nextPet } });

        var more = Ui.Chip(L.T("Mais opções…"), SettingsWindow.ShowOrFocus);
        var reset = Ui.Chip(L.T("Restaurar"), Settings.ResetAppearance);   // curto: o chip do idioma cabe na mesma linha
        reset.ToolTip = L.T("Restaurar a aparência padrão");
        // Idioma: o chip mostra o outro idioma; clicar troca e reabre a ilha (os textos são lidos ao abrir).
        var next = L.Available[(Array.FindIndex(L.Available, l => l.Code == Settings.Language) + 1) % L.Available.Length];
        var language = Ui.Chip(next.Name, () => { Settings.Language = next.Code; App.Restart(); });
        language.ToolTip = L.F("Mudar o idioma para {0} (reabre a ilha)", next.Name);
        AddRow("", new WrapPanel { Children = { more, reset, language } });

        ExpandedView = grid;
        grid.Loaded += (_, _) => { Mark(); Settings.Changed += Mark; };
        grid.Unloaded += (_, _) => Settings.Changed -= Mark;
        // A opção da NVIDIA muda fora das Configurações: confere de novo cada vez que a aba aparece.
        grid.IsVisibleChanged += (_, e) => { if ((bool)e.NewValue) Mark(); };
    }

    static TextBlock Note(string text)
    {
        var note = Ui.Label(11, Ui.Dim);
        note.Text = text;
        note.TextWrapping = TextWrapping.Wrap;
        note.TextTrimming = TextTrimming.None;
        note.Margin = new Thickness(0, 0, 0, 4);
        return note;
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

    /// <summary>
    /// Escolhe a animação parada e, se quiser, a do clique, e importa fora da tela (GIF grande leva uns segundos).
    /// Se não achar os olhos, ele entra assim mesmo, só sem olhar para o mouse.
    /// </summary>
    void ImportPet()
    {
        if (_importing) return;
        static string? Pick(string title)
        {
            var dialog = new Microsoft.Win32.OpenFileDialog
            {
                Title = title,
                Filter = L.T("Animações e imagens") + "|*.gif;*.png",
                InitialDirectory = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads"),
            };
            return dialog.ShowDialog() == true ? dialog.FileName : null;
        }
        if (Pick(L.T("Seu personagem: a animação parada")) is not { } still) return;
        string? click = Pick(L.T("A animação do clique (opcional: Cancelar pula)"));
        _importing = true;
        Mark();
        Task.Run(() => PetImage.Import(still, click)).ContinueWith(task =>
        {
            _importing = false;
            if (task.Exception?.InnerException is { } error)
            {
                Mark();
                string why = error is OutOfMemoryException ? L.T("o arquivo não é uma imagem que dê para abrir") : error.Message;   // GDI+ diz "sem memória" para arquivo ruim
                MessageBox.Show(L.F("Não deu para importar: {0}", why), "Ilha", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            Settings.Pet = PetImage.Id;   // mesmo valor também avisa: a ilha recarrega a animação nova
            if (task.Result.WithEyes == 0)
                MessageBox.Show(L.T("Importado, mas não achei os olhos: ele aparece sem olhar para o mouse. Funciona com olhos escuros dentro do rosto."), "Ilha");
        }, TaskScheduler.FromCurrentSynchronizationContext());
    }

    static SolidColorBrush Fixed(int rgb) => Ui.Frozen(new SolidColorBrush(Ui.Rgb(rgb)));

    // Escolhido = aceso, na cor do texto com o texto na cor do fundo, como os botões ligados da aba Controles.
    void Mark()
    {
        bool photo = Settings.BackgroundImage.Length > 0, solid = Settings.SolidBackground;
        string font = Settings.FontName;
        Ui.Light(_glass, !photo && !solid);
        Ui.Light(_solid, !photo && solid);
        Ui.Light(_photo, photo);
        bool glass = !photo && !solid;
        string note = glass ? Application.Current.Windows.OfType<IslandWindow>().FirstOrDefault()?.GlassNote ?? "" : "";
        _glassNote.Text = note;
        _glassNote.Visibility = note.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        // Sem a gravação da NVIDIA o desfoque já é completo: o chip só aparece quando muda algo (ou ligado, para desligar).
        bool force = glass && (Settings.ForceGlass || Nvidia.ShadowPlayActive);
        _forceGlass.Visibility = force ? Visibility.Visible : Visibility.Collapsed;
        Ui.Light(_forceGlass, Settings.ForceGlass);
        _glassExtra.Visibility = note.Length > 0 || force ? Visibility.Visible : Visibility.Collapsed;
        _motionExtra.Visibility = !Ui.Motion && (Settings.Seasons || Settings.Liquid || Settings.Glow) ? Visibility.Visible : Visibility.Collapsed;
        Ui.Light(_notch, !Settings.Floating);
        Ui.Light(_floating, Settings.Floating);
        Ui.Light(_aura, Settings.Aura);
        Ui.Light(_glow, Settings.Glow);
        Ui.Light(_seasons, Settings.Seasons);
        Ui.Light(_liquid, Settings.Liquid);
        Ui.Light(_followWindows, !Settings.AlwaysAnimate);
        Ui.Light(_always, Settings.AlwaysAnimate);
        foreach (var (button, family) in _fonts) Ui.Light(button, family == font);
        Ui.Light(_noPet, Settings.Pet == "");
        Ui.Light(_pet, Settings.Pet != "");
        var shown = PetLayer.Characters.FirstOrDefault(c => c.Id == Settings.Pet) ?? PetLayer.Characters[0];
        var name = Ui.Label(12, _pet.Foreground);
        name.Text = _importing ? L.T("Importando…") : shown.Image && !PetImage.Exists ? L.T("Importar…") : L.T(shown.Name);
        _pet.ToolTip = shown.Image ? L.T("Seu personagem: clique para importar uma animação (GIF ou PNG); os olhos dele seguem o mouse") : null;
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

}
