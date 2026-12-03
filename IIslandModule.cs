using System.Windows;

namespace Ilha;

/// <summary>
/// Uma função da ilha. Compacta, a ilha mostra o <see cref="CompactView"/> do módulo de maior
/// <see cref="Priority"/> (nenhum, se todas forem 0). Aberta, empilha os <see cref="ExpandedView"/>
/// na ordem em que os módulos foram passados para a janela.
/// </summary>
public interface IIslandModule
{
    FrameworkElement CompactView { get; }

    /// <summary>Fica Collapsed quando o módulo não tem nada a mostrar com a ilha aberta.</summary>
    FrameworkElement ExpandedView { get; }

    /// <summary>0 = nada para a ilha compacta.</summary>
    int Priority { get; }

    /// <summary>Prioridade, conteúdo ou tamanho mudou. Sempre disparado na thread da UI.</summary>
    event Action? Changed;

    /// <summary>Aba da ilha aberta em que o ExpandedView aparece. Com mais de uma aba, a ilha mostra o seletor no topo.</summary>
    string Page => "Início";

    /// <summary>Ícone da aba (glifo do Segoe Fluent Icons); vale o do primeiro módulo de cada aba.</summary>
    string PageGlyph => "";

    /// <summary>Ícone desenhado da aba (quando a fonte de ícones não tem); se houver, substitui o PageGlyph.</summary>
    FrameworkElement? PageIcon => null;

    /// <summary>Aceita arquivos soltos na ilha? A janela abre na aba dele enquanto se arrasta e entrega no soltar.</summary>
    bool AcceptsFiles => false;

    /// <summary>Arquivos soltos na ilha (caminhos completos), quando <see cref="AcceptsFiles"/>.</summary>
    void TakeFiles(string[] files) { }
}
