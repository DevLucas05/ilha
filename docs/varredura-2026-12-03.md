# Varredura da Ilha — 3 de dezembro de 2026

22 commits (`1e4c6d6` a `714b1d6`), todos publicados na cópia instalada. 37 arquivos, +834 / −468 linhas.
Cada correção foi conferida (teste interno, render ou teste de ponta a ponta) antes do commit.

## 1. Segurança

Nenhuma brecha permitia a outro usuário ou a uma página rodar código sem clique. Três achados médios e treze baixos,
todos corrigidos menos os da seção "Decisões".

| Achado | Gravidade | Correção | Commit |
|---|---|---|---|
| Permitir/Negar respondia o 1º da fila na hora do clique: clique duplo com dois pedidos aprovava o 2º sem ninguém ver; pedido novo surgindo com a ilha aberta empurrava o botão para baixo do cursor | média | O clique vale só para o pedido na tela; botões travados 600 ms a cada pedido novo | `fcb2575` |
| O comando aparecia cortado em 3 linhas (JSON em 200 caracteres): a parte perigosa podia ficar escondida | média | Pedido inteiro com rolagem; controle e bidi aparecem como `\uXXXX`; Permitir só se o pedido inteiro couber à vista | `fcb2575` |
| Notas: leitura falha (antivírus segurando `notas.txt`) virava lista vazia, e a próxima nota apagava todas | média (perda de dado) | Nada é gravado sem leitura bem-sucedida; a aba avisa e tenta de novo; erro de gravação não derruba a ilha | `bf7838e` |
| Bilhete: mesma falha de leitura; texto do último segundo perdido ao sair | baixa | Só leitura se não leu; salva também no Exit e no fim da sessão | `bf7838e` |
| Hook aceitava qualquer servidor do pipe com o mesmo nome | baixa | Hook só aceita a ilha do mesmo exe (`GetNamedPipeServerProcessId`); criar o pipe tenta de novo se o nome estiver tomado | `fcb2575` |
| Player: JSON nulo ou duração absurda (1e300) derrubavam a ilha; popups sem barra de endereço; título só o da página | baixa | Valida e limita; popups abrem na própria janela (só http/s); título mostra o site de verdade | `36251ae` |
| Regex de links do agente com tempo quadrático (resposta manipulada travava a ilha) | baixa | `RegexOptions.NonBacktracking` | `b665047` |
| Links do agente e do QR abriam o texto cru (aspas e espaços para a linha de comando do navegador) | baixa | Abre a `AbsoluteUri` já validada | `b665047`, `714b1d6` |
| Desinstalador gravava o `settings.json` a partir de uma foto tirada antes da pergunta | baixa (dado) | Relê depois do "Sim" e grava num temporário que troca de lugar | `afd0241` |
| `shutdown.exe` e `cmd.exe` pelo nome (procura antes na pasta da ilha) | baixa | Caminho do System32 | `afd0241` |
| Dock: gravação sem try derrubava a ilha; apps de pendrive/rede sumiam para sempre; leitura falha apagava a lista | baixa (dado) | Guarda tudo, mostra o que existe, não grava sem ler | `8211595` |
| Prateleira: arrastar para fora oferecia Mover (tirava o original do lugar; na Lixeira, apagava) | baixa (dado) | Só copia; lista não lida não é gravada | `8211595` |
| Área de transferência ignorava a marca "Clipboard Viewer Ignore" de gerenciadores de senha | baixa | Respeita as três marcas | `8211595` |
| AUMID de outro app ia para o explorer com espaço/vírgula | baixa | Recusado | `8211595` |

**Decisões que ficam com você** (não mudei):
- **LRCLIB (letras):** título, artista e duração de qualquer mídia tocando vão para lrclib.net, inclusive aba anônima
  do navegador. Foi aprovado como serviço externo; filtrar por "tipo música" quebraria as letras do YouTube Music no
  navegador. Opção: um botão para ligar e desligar as letras.
- **`claude.exe` pelo nome:** só o próprio usuário consegue pôr um arquivo na pasta da ilha. Risco aceito.

## 2. Bugs encontrados e corrigidos

- **Posição por programa e "seguir o cursor" paravam para sempre** depois de agarrar a ilha no meio do deslize
  (`_velocity` ficava velho). `bd47343`
- **Widgets fechados continuavam rodando** (relógio, sistema, fotos): timer e evento estático nunca desfeitos.
  Cada "Fechar" ou troca de conjunto deixava um widget fantasma lendo CPU ou decodificando foto. `383e2ee`
- **Prateleira vazia cortava o texto em inglês.** `88e6bf2`

## 3. Código morto e funções desnecessárias

Removido (`791881a`): `CompactRect` (sobra do balão do Discord), o apelido `TakeFocus`, o valor "Folder" do widget
de fotos (lido, nunca gravado), `ShowText` com um chamador só, campos e variáveis nunca lidos, `using` sem uso,
checagem sempre verdadeira e `catch` redundante.

Consolidado (`cedeb3c` a `e997613`):
- 10 cópias de `Freeze` passam a ser um `Ui.Frozen`;
- as cores de estado (laranja, azul, verde, vermelho), declaradas em 7 arquivos, passam a ser `Ui.Orange/Blue/Green/Red`;
- fábricas de botão e "aceso/apagado" passam a ser `Ui.Chip`/`Ui.Light`;
- a fonte de ícones, o ícone de arquivo e o "abrir pelo Windows" ficam em `Ui`;
- o P/Invoke de GDI, declarado duas vezes, vai para o `Native`;
- o `keybd_event` obsoleto dá lugar ao `Native.SendChord`;
- a chave do registro, a pasta de dados e a pasta Downloads ficam num lugar só;
- um enumerador de áudio só, e a escala lida uma vez no deslize em vez de a cada quadro.

Nenhuma chave de tradução sobrando. Nada sobrou do espectro neste branch.

## 4. Interface

Validado com render (a ilha não aparece em print de tela):
- as 12 abas em português e em inglês;
- tema claro;
- forma flutuante a 130%;
- entalhe a 80%;
- a janela de Configurações inteira nas duas línguas (teste novo `--render-settings`).

Corrigido: Prateleira em inglês (acima). Conferido e descartado: um "texto cortado" na janela de Configurações era só
o render desenhando o painel junto com a margem (`ca432db`).

## 5. Desempenho (medido, 12 núcleos)

| Situação | CPU da máquina |
|---|---|
| Ilha com vidro | ~0,8% |
| Ilha com fundo sólido | ~0,56% |
| Brilho ligado vs desligado | sem diferença acima do ruído |
| 2026-12-04, antes dos itens 1 a 4 da seção 6 | 0,66% (2 min) |
| 2026-12-04, depois dos itens 1 a 4 | 0,51% (2 min; uma medição de cada, o fundo atrás da ilha muda o número) |

## 6. Melhorias sugeridas

Os itens 1 a 6 foram feitos em 2026-12-04, um commit cada; o 7 continua com você.

1. Feito: **Vidro (~0,25% da CPU).** Com a tela atrás parada, 5 cópias por segundo em vez de 16; volta a 16 na
   primeira mudança. `4b70188`
2. Feito: **Um só leitor do pico de áudio.** `CoreAudio.Peak()` serve a aura, o brilho, o personagem e a onda da
   música. Continua na thread da interface. `a84e150`
3. Feito: **Configurações guardadas na memória** no `Settings` (não em `ApplySettings`, para valer para todos); a
   cidade do clima passa pelo `Settings`. `9be4e1a`
4. Feito: **Tela cheia verificada uma vez só**, pela ilha, que avisa os widgets. `4e2b8e8`
5. Feito: **Volume por app com o nome do app** ("WhatsApp" no lugar de "Msedgewebview2", "Área de Trabalho Remota"
   no lugar de "Msrdc"), pelo nome do pacote ou pela descrição do exe. `10bec76`
6. Feito: **Clima:** o campo mostra só a cidade (o nome inteiro aparece ao passar o mouse) e cresce até 240 px.
   `323dc07`
7. **Letras (LRCLIB):** botão para ligar e desligar (ver Decisões).

## 7. Personagens (opções)

Folha com todos em todas as emoções: [`personagens.png`](personagens.png).

| Personagem | Jeito |
|---|---|
| Bolinha | na cor de destaque (o de antes) |
| Gato | o de antes |
| Gota | azul, com brilho |
| Fantasminha | sempre flutuando |
| Robô | a luz da antena fica laranja quando o Claude precisa de você |
| Caranguejo | dança de lado |
| Polvo | roxo |
| Broto | vaso com folhas |

São todos desenhos próprios. O Mochi do coucou (nome, desenho e sons) é reservado ao autor; só o código do coucou é
MIT. A interação lembra a dele e vale para todos os personagens:
- os olhos seguem o cursor;
- o mouse em cima arregala os olhos e, depois de 2 s, ele se apaixona;
- clicar amassa e ele fica bravo; três cliques rápidos deixam tonto;
- Claude esperando ou fim do timer deixam atento, pulando com um "!" (acorda quem dormia);
- volta do ocioso: acorda feliz com um pulinho;
- dança com o som e dorme depois de 1 min sem uso.

Fica fora o "vira caixa e engole o arquivo" do coucou: arrastar arquivo abre a ilha, e aberta o personagem some.
Escolha em Aparência › Personagem: [Nenhum] [‹] [desenho + nome] [›]. `9b4d839`

## 8. Brilho (aura glow)

Inspirado no ["aura"](https://21st.dev/@lukedarrendesigns/components/aura) (estilo Core Glow) e no "Glow" do
21st.dev. As páginas não mostram o código sem chave do 21st, então a receita é a descrita lá: núcleo radial de 2
cores, que pulsa e reage ao mouse. Em WPF, dentro da forma da ilha (brilho por fora bloquearia cliques):
- a cor de destaque, clareada no meio, sobe do pé da ilha;
- respira a cada 4,5 s e passeia de um lado ao outro;
- cresce com o som e, com a ilha aberta, segue o mouse.

Ligado por padrão; chip "Brilho" em Aparência › Efeitos. `1e4c6d6`

## 9. Testes que ficaram no código (só no Debug)

- `--render saida.png [--page Aba] [--play a.mp3 …]`: desenha a ilha (com música no mudo, se pedir).
- `--render-settings saida.png`: janela de Configurações inteira.
- `--pets folha.png`: todos os personagens em todas as emoções.
- `--permission-probe saida.txt`: fila do Permitir/Negar com cliques simulados.
- `--web-probe saida.txt url`: site no player, no mudo (título, DRM, controle de mídia).
