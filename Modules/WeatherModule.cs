using System.Diagnostics;
using System.Globalization;
using System.Net.Http;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;

namespace Ilha;

/// <summary>
/// Aba "Clima" pelo Open-Meteo (gratuito, sem chave): agora, as próximas 12 horas e um conselho ("chuva por volta
/// das 17:00"), como no Atoll. A cidade é digitada uma vez (geocodificação do próprio Open-Meteo) e fica salva.
/// Só o nome da cidade e as coordenadas saem da máquina.
/// </summary>
sealed class WeatherModule : IIslandModule
{
    static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(15) };

    readonly DispatcherTimer _refresh = new() { Interval = TimeSpan.FromMinutes(15) };
    readonly TextBox _city = new();
    readonly TextBlock _place = Ui.Label(12, Ui.Dim), _temp = Ui.Label(30, Ui.Text, FontWeights.Light),
        _condition = Ui.Label(14, Ui.Text, FontWeights.SemiBold), _details = Ui.Label(12, Ui.Dim), _advice = Ui.Label(12, Ui.Text);
    readonly StackPanel _hours = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 10, 0, 0) };
    (double Lat, double Lon, string Name)? _where = Load();

    /// <summary>Última leitura (temperatura, condição, cidade), para o widget de clima não consultar de novo.</summary>
    public static (string Temp, string Condition, string Place)? Last { get; private set; }
    public static event Action? Updated;

    public FrameworkElement CompactView { get; } = new Grid();
    public FrameworkElement ExpandedView { get; }
    public int Priority => 0;
    public string Page => "Clima";
    public string PageGlyph => "";
    public event Action? Changed;

    static WeatherModule()
    {
        Debug.Assert(Condition(0) == "Céu limpo" && Condition(63) == "Chuva");
        var t0 = new DateTime(2026, 12, 3, 14, 0, 0);
        Debug.Assert(Advice([t0, t0.AddHours(1), t0.AddHours(2), t0.AddHours(3)], [10, 20, 60, 80], t0) == "Chuva provável por volta das 16:00");
    }

    public WeatherModule()
    {
        _city.Background = Ui.Track;
        _city.Foreground = Ui.Text;
        _city.CaretBrush = Ui.Text;
        _city.BorderThickness = new Thickness(0);
        _city.Padding = new Thickness(8, 4, 8, 4);
        Ui.WithFont(_city);
        _city.FontSize = 12;
        // Cresce com o nome até 240 px; o "Atualizado às" ao lado encolhe com reticências.
        _city.MinWidth = 160;
        _city.MaxWidth = 240;
        _city.HorizontalAlignment = HorizontalAlignment.Right;
        _city.Text = City(_where?.Name);
        _city.ToolTip = _where?.Name;
        Grid.SetColumn(_city, 1);
        _place.Margin = new Thickness(0, 0, 8, 0);
        _city.KeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; _ = SearchCityAsync(_city.Text); } };
        _temp.Margin = new Thickness(0, 0, 12, 0);
        _advice.Margin = new Thickness(0, 6, 0, 0);
        _advice.TextWrapping = TextWrapping.Wrap;
        _details.TextWrapping = TextWrapping.Wrap;
        _details.TextTrimming = TextTrimming.None;
        DockPanel.SetDock(_temp, Dock.Left);
        var now = new DockPanel { Children = { _temp, new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { _condition, _details } } } };
        var header = new Grid { ColumnDefinitions = { new ColumnDefinition(), new ColumnDefinition { Width = GridLength.Auto } }, Children = { _place, _city } };
        ExpandedView = new StackPanel { Children = { header, now, _advice, _hours } };
        _place.Text = _where == null ? L.T("Digite sua cidade e aperte Enter") : "";
        _refresh.Tick += (_, _) => _ = UpdateAsync();
        _refresh.Start();
        _ = UpdateAsync();
    }

    // No campo, só a cidade: com o estado ("São João de Meriti, Rio de Janeiro") o nome não cabia.
    static string City(string? name) => name?.Split(", ")[0] ?? "";

    static (double, double, string)? Load() =>
        Settings.WeatherPlace.Split('|') is [var lat, var lon, var name]
            && double.TryParse(lat, CultureInfo.InvariantCulture, out var la) && double.TryParse(lon, CultureInfo.InvariantCulture, out var lo)
            ? (la, lo, name) : null;

    async Task SearchCityAsync(string city)
    {
        if (city.Trim().Length < 2) { _place.Text = L.T("Digite pelo menos 2 letras da cidade"); return; }
        _place.Text = L.T("Buscando…");
        try
        {
            var url = $"https://geocoding-api.open-meteo.com/v1/search?count=1&language={L.Culture.TwoLetterISOLanguageName}&name={Uri.EscapeDataString(city.Trim())}";
            using var json = JsonDocument.Parse(await Http.GetStringAsync(url));
            if (!json.RootElement.TryGetProperty("results", out var results) || results.GetArrayLength() == 0) { _place.Text = L.T("Cidade não encontrada"); return; }
            var first = results[0];
            string name = first.GetProperty("name").GetString() ?? city;
            if (first.TryGetProperty("admin1", out var state)) name += ", " + state.GetString();
            _where = (first.GetProperty("latitude").GetDouble(), first.GetProperty("longitude").GetDouble(), name);
            Settings.WeatherPlace = string.Create(CultureInfo.InvariantCulture, $"{_where.Value.Lat}|{_where.Value.Lon}|{name}");
            _city.Text = City(name);
            _city.ToolTip = name;
            Keyboard.ClearFocus();
            await UpdateAsync();
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException or KeyNotFoundException or InvalidOperationException)
        {
            _place.Text = L.T("Sem conexão com o serviço de clima");
        }
    }

    async Task UpdateAsync()
    {
        if (_where is not { } where) return;
        try
        {
            const string fields = "&current=temperature_2m,apparent_temperature,relative_humidity_2m,weather_code,wind_speed_10m" +
                "&hourly=temperature_2m,precipitation_probability&daily=temperature_2m_max,temperature_2m_min,sunrise,sunset,uv_index_max";
            var url = FormattableString.Invariant($"https://api.open-meteo.com/v1/forecast?latitude={where.Lat}&longitude={where.Lon}&timezone=auto&forecast_days=2") + fields;
            using var json = JsonDocument.Parse(await Http.GetStringAsync(url));
            Show(json.RootElement);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException or KeyNotFoundException or InvalidOperationException)
        {
            _place.Text = L.T("Sem conexão com o serviço de clima");
        }
        catch (Exception ex) when (ex is FormatException or ArgumentException or IndexOutOfRangeException)
        {
            _place.Text = L.T("Resposta inesperada do serviço de clima");   // formato mudou: avisa em vez de ficar parado
        }
    }

    void Show(JsonElement root)
    {
        var current = root.GetProperty("current");
        var daily = root.GetProperty("daily");
        var hourly = root.GetProperty("hourly");
        _place.Text = L.F("Atualizado às {0:HH:mm}", DateTime.Now);
        _temp.Text = $"{Math.Round(current.GetProperty("temperature_2m").GetDouble())}°";
        _condition.Text = L.T(Condition(current.GetProperty("weather_code").GetInt32()));   // traduz aqui: Condition fica em português para o teste
        _details.Text = L.F("sensação {0}° · máx {1}° mín {2}° · umidade {3}% · vento {4} km/h",
                Math.Round(current.GetProperty("apparent_temperature").GetDouble()),
                Math.Round(daily.GetProperty("temperature_2m_max")[0].GetDouble()), Math.Round(daily.GetProperty("temperature_2m_min")[0].GetDouble()),
                current.GetProperty("relative_humidity_2m").GetInt32(), Math.Round(current.GetProperty("wind_speed_10m").GetDouble())) + "\n" +
            L.F("UV {0} · sol {1}–{2}", Math.Round(daily.GetProperty("uv_index_max")[0].GetDouble()), Hour(daily.GetProperty("sunrise")[0]), Hour(daily.GetProperty("sunset")[0]));

        var times = hourly.GetProperty("time").EnumerateArray().Select(t => DateTime.Parse(t.GetString()!, CultureInfo.InvariantCulture)).ToList();
        var temps = hourly.GetProperty("temperature_2m").EnumerateArray().Select(t => t.GetDouble()).ToList();
        var rain = hourly.GetProperty("precipitation_probability").EnumerateArray().Select(t => t.ValueKind == JsonValueKind.Number ? t.GetInt32() : 0).ToList();
        var now = DateTime.Parse(current.GetProperty("time").GetString()!, CultureInfo.InvariantCulture);
        _advice.Text = Advice(times, rain, now, L.T("Chuva provável por volta das {0:HH:mm}")) ?? L.T("Sem chuva nas próximas 12 horas");
        Last = (_temp.Text, _condition.Text, _where?.Name ?? "");
        Updated?.Invoke();
        _hours.Children.Clear();
        for (int i = 0, shown = 0; i < times.Count && shown < 8; i++)
        {
            if (times[i] < now.AddMinutes(-59)) continue;
            _hours.Children.Add(new StackPanel
            {
                Width = 44,
                Children =
                {
                    new TextBlock { Text = times[i].ToString(L.T("HH'h'"), L.Culture), Foreground = Ui.Dim, FontSize = 11, HorizontalAlignment = HorizontalAlignment.Center },
                    new TextBlock { Text = $"{Math.Round(temps[i])}°", Foreground = Ui.Text, FontSize = 13, HorizontalAlignment = HorizontalAlignment.Center },
                    new TextBlock { Text = rain[i] > 0 ? $"{rain[i]}%" : "", Foreground = Ui.Dim, FontSize = 10, HorizontalAlignment = HorizontalAlignment.Center },
                },
            });
            shown++;
        }
        Changed?.Invoke();
    }

    static string Hour(JsonElement isoTime) => DateTime.Parse(isoTime.GetString()!, CultureInfo.InvariantCulture).ToString("HH:mm", L.Culture);

    // Primeira hora das próximas 12 com chance de chuva de 50% ou mais.
    // O modelo chega traduzido; o padrão em português é o que o teste do construtor estático confere.
    static string? Advice(IList<DateTime> times, IList<int> rainChance, DateTime now, string template = "Chuva provável por volta das {0:HH:mm}")
    {
        for (int i = 0; i < times.Count; i++)
            if (times[i] >= now && times[i] <= now.AddHours(12) && rainChance[i] >= 50)
                return string.Format(template, times[i]);
        return null;
    }

    // Códigos WMO de tempo do Open-Meteo.
    static string Condition(int code) => code switch
    {
        0 => "Céu limpo",
        1 => "Quase limpo",
        2 => "Parcialmente nublado",
        3 => "Nublado",
        45 or 48 => "Neblina",
        51 or 53 or 55 or 56 or 57 => "Garoa",
        61 or 63 or 65 or 66 or 67 => "Chuva",
        71 or 73 or 75 or 77 => "Neve",
        80 or 81 or 82 => "Pancadas de chuva",
        85 or 86 => "Pancadas de neve",
        95 or 96 or 99 => "Trovoada",
        _ => "—",
    };
}
