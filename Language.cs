using System.Diagnostics;
using System.IO;

namespace Ilha;

/// <summary>
/// Idiomas, como no Atoll: os textos de cada idioma num arquivo, idiomas\&lt;código&gt;.txt ao lado do Ilha.exe, uma linha
/// por texto: o texto em português, um Tab e a tradução ("\n" vira quebra de linha). O português é o próprio texto do
/// código; faltando a tradução de um texto, ele aparece em português. Trocar o idioma vale ao reabrir a ilha.
/// </summary>
static class L
{
    public static readonly (string Code, string Name)[] Available = [("pt", "Português"), ("en", "English")];

    static readonly Dictionary<string, string> Map = Load(Settings.Language);

    /// <summary>Datas, horas e números no idioma escolhido (pt-BR ou en-US): use no lugar de CultureInfo("pt-BR") na tela.</summary>
    public static readonly System.Globalization.CultureInfo Culture =
        System.Globalization.CultureInfo.GetCultureInfo(Settings.Language == "en" ? "en-US" : "pt-BR");

    static L() => Debug.Assert(Parse(["Fechar\tClose", "# comentário", "Linha 1\\nLinha 2\tLine 1\\nLine 2", "sem tab"]) is { Count: 2 } m
        && m["Fechar"] == "Close" && m["Linha 1\nLinha 2"] == "Line 1\nLine 2");

    /// <summary>O texto no idioma escolhido.</summary>
    public static string T(string portuguese) => Map.TryGetValue(portuguese, out var t) ? t : portuguese;

    /// <summary>Texto com valores ({0}, {1}…): traduz o modelo e depois preenche.</summary>
    public static string F(string portuguese, params object?[] values) => string.Format(T(portuguese), values);

    static Dictionary<string, string> Load(string code)
    {
        if (code == "pt") return [];
        try { return Parse(File.ReadAllLines(Path.Combine(AppContext.BaseDirectory, "idiomas", code + ".txt"))); }
        catch (IOException) { return []; }   // arquivo do idioma sumiu: fica em português
    }

    static Dictionary<string, string> Parse(IEnumerable<string> lines)
    {
        var map = new Dictionary<string, string>();
        foreach (var line in lines)
        {
            if (line.StartsWith('#') || line.Split('\t') is not [var pt, var other]) continue;
            map[pt.Replace("\\n", "\n")] = other.Replace("\\n", "\n");
        }
        return map;
    }
}
