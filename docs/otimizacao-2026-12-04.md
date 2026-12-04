# Otimização da ilha (2026-12-04)

Pedido: "melhorar o máximo os números de otimização". Tudo abaixo foi medido nesta máquina (12 núcleos lógicos,
NVIDIA, 1920×1080 a 96 DPI), com a ilha de verdade: as configurações do usuário, o Claude Code trabalhando ao lado e o
que estiver atrás da ilha no topo da tela. Por isso os números variam de uma medição para outra; a tabela compara
medições feitas do mesmo jeito.

## Como foi medido

- **CPU e memória do processo**: `TotalProcessorTime` e memória privada da ilha instalada em janelas de 2 min.
- **Thread da interface**: `Ilha.exe --profile saida.txt` (build Debug; teste novo, `d0b4ff3`). Roda a ilha normal e
  grava a cada minuto quanto da thread da interface foi para cada timer, continuação async e desenho, com a memória do
  .NET. Para medir como a instalada: build com `-p:Optimize=true --no-incremental` rodando no lugar dela.
- **Threads de fora**: CPU por thread, com o módulo onde cada uma começou (`wpfgfx` = desenho do WPF).
- **Pilhas**: amostragem da pilha de uma thread (suspende por microssegundos, caminha com o `dbghelp` do Windows, nomes
  pelos exports). Foi o que identificou a thread do SHCORE e o custo da thread de desenho.

## Números

| | Início da rodada | Fim |
|---|---|---|
| CPU do processo | 0,51% a 0,66% da máquina (2 min) | 0,19% de média em 20 min (0,13% a 0,29% por minuto), com o Claude trabalhando ao lado |
| Thread da interface ocupada (`--profile`) | 6,3 s por minuto | 0,4 s por minuto |
| Desenhos do WPF | 58 por segundo (76 com música tocando) | 10 a 14 por segundo |
| CPU por thread (ms por segundo) | 65 (interface 30, avisos/SHCORE 7, desenho 6, COM 10) | 30 (desenho 9, interface 8, avisos 5) |
| Memória privada | 122 MB aos 3,5 min, 177 MB aos 25 min, crescendo aos saltos | 76 MB ao abrir, estável em 91 a 93 MB de 5 a 20 min |
| Conjunto privado (o número do Gerenciador de Tarefas) | — | ~58 MB aos 20 min |
| Handles, GDI, threads aos 20 min | — | 961 (1.021 ao abrir), 36 (36), 26 (34): sem vazamento |

## O que pesava e o que foi feito

1. **Avisos**: a cada 3 s, relia texto, app e hora de todas as notificações da Central de Ações na thread da interface
   (~190 ms travada por leitura). Agora cada uma é lida uma vez (`e3a99b8`), a permissão é conferida só até ser dada
   (`0d29e4a`) e a leitura é a cada 5 s, 30 s com o PC sem uso há 5 min, nada em tela cheia (`a314b4d`). A thread do
   SHCORE que gastava ~9 ms/s desde a abertura era essa leitura (RPC ao `wpnapps`).
2. **Vidro**: cada cópia da tela espera ~7 ms pelo compositor (DWM), de 1×1 pixel ou da janela inteira, e rodava no
   timer da interface. Agora numa thread própria, no ritmo da tela (`d76ebab`), com a imagem publicada no relógio dos
   quadros (`5cb3790`) e copiando só a área atrás da ilha: o CPU da cópia é proporcional à área, 0,94 ms a janela
   inteira e 0,05 ms a compacta (`980991c`).
3. **Quadros**: o custo de cada quadro é quase fixo (o driver trava e copia de volta a superfície da janela
   transparente), então o que pesa é quantos. Brilho, onda, disco, arco do Claude e estações tinham relógios próprios e
   desalinhados. Agora há um relógio só, `Frames` (`e6285e3`), e nada gira escondido (`a438a0a`). O brilho cai para
   10 quadros por segundo quando está tudo quieto (`f6a6db3`).
4. **Polls que não precisavam existir**: microfone e câmera por aviso do registro, não lendo ~120 chaves por segundo
   (`260c026`); Downloads e status do Claude por aviso da pasta (`bd63163`, `96a5b48`); Sistema, mixer, volume do player e
   progresso da música só com a vista na tela (`03613ca`, `a25d810`); o contador de GPU (~8 MB) abre só na primeira vez
   que aparece.
5. **Miudezas da thread da interface**: cursor a 10 passos por segundo quando longe da ilha (cada passo custa ao WPF
   rearmar o timer do Windows) e sem atravessar a árvore visual à toa (`02f5108`, `7bbd9e9`); nome do app da frente
   guardado pelo PID (`0f3c5d9`).

## Medido e descartado

- **Encolher a janela fechada** (440×480 → 440×64): num A/B, o custo por quadro não caiu, e a memória subiu (o driver
  aloca superfícies novas a cada troca de tamanho). Desfeito; o patch ficou fora do repositório.
- **`TieredPGO=0` e GC sem concorrência**: mesma memória (81 MB); só menos CPU no primeiro minuto. Sem mudança.
- **Evento `NotificationChanged`**: falha em app sem pacote (`0x80070490`), então o poll de avisos fica.
- **Vigiar o banco de notificações** (`wpndatabase.db`): é gravado milhares de vezes por minuto, não serve de aviso.
- **Redução `COLORONCOLOR` na cópia do vidro**: 4,5 vezes menos CPU que `HALFTONE`, mas serrilha; copiar só a área da
  ilha deu mais ganho sem perder qualidade.

## Pré-compilação (ReadyToRun)

Testada a pedido do usuário e desligada de novo por escolha dele, já que não mudou a abertura (`PublishReadyToRun`,
com `RuntimeIdentifier` win-x64, pré-compilando a ilha e os pacotes ZXing e WebView2). Medido com 5 aberturas de cada (a
primeira descartada), apagando as DLLs da pasta instalada antes de cada publish:

| | Sem | Com |
|---|---|---|
| Pronta para uso (primeira ociosidade da interface) | 390 ms | 397 ms |
| CPU nos primeiros 15 s | 2,60 s | 2,69 s |
| Memória privada aos 60 s | 84 MB | 90 MB |

Sem diferença mensurável: a variação entre uma abertura e outra (±0,4 s de CPU) é maior que o efeito, porque a abertura
não é dominada pelo JIT do código da ilha (WPF, placa de vídeo, APIs do Windows, a primeira leitura de cada módulo).
Uma primeira medição (346 contra 374 ms) estava errada: o publish só copia arquivo mais novo que o de destino, e a
projeção do Windows pré-compilada de um teste anterior tinha ficado na pasta nas duas séries. Ao voltar de um publish
pré-compilado, apague as DLLs da pasta instalada antes de publicar.

Pré-compilar também a projeção das APIs do Windows (`Microsoft.Windows.SDK.NET`, que o publish pula por vir como
"runtime pack") foi testado e descartado: o arquivo vai de 24 para 55 MB, a memória sobe e a primeira abertura depois
do publish levou 860 ms.

## Esquisitices do Windows encontradas

- Copiar a tela por GDI (`GetDC(NULL)` + `BitBlt`/`StretchBlt`) leva ~7 ms de relógio qualquer que seja o tamanho: é a
  espera pelo DWM, quase sem CPU.
- Em janela WPF com `AllowsTransparency`, cada quadro trava e destrava a superfície no driver
  (`NtGdiDdDDILock2`/`Unlock2`): custo fixo por quadro, não por tamanho.

## O que sobra

- A thread de desenho (~9 ms/s com o arco do Claude girando a 30 quadros por segundo) é o maior custo restante; menos
  que isso só com menos movimento (arco mais lento, brilho parado) ou sem janela transparente.
- A leitura de avisos (~35 ms de CPU por leitura, somando o Windows) continua sendo por poll.
- O áudio (volume, pico, mixer) continua na thread da interface.
