# Ilha

"Dynamic Island" para Windows: um entalhe preto no topo da tela que abre com o cursor em cima ou com um clique.

Cada função é um módulo (`Modules/`, interface `IIslandModule`). A compacta mostra o de maior prioridade:

| Módulo | Compacta | Aberta |
| --- | --- | --- |
| Música (SMTC, qualquer player) | capa + ondinha enquanto toca | capa, título, artista, progresso, voltar/play/pular |
| Claude Code (hooks) | sessão que precisa de você / terminou | uma linha por sessão |
| Timer | contagem e "Acabou" | 1/5/15/25 min, +1 min, pausar, cancelar |
| Microfone e câmera | ponto laranja/verde + app | quem está usando |
| Bluetooth | — | bateria dos conectados |
| Sistema | — | % de CPU e RAM |
| Volume | nível por 1,5 s a cada mudança | — |

A ilha some com jogo, vídeo ou apresentação em tela cheia, arrasta com o mouse e lembra a posição.

## Rodar em desenvolvimento

```
dotnet run
```

## Instalar / atualizar o exe

A cópia instalada fica em `%LOCALAPPDATA%\Programs\Ilha` (é para ela que apontam o atalho e o
"Iniciar com o Windows"). O exe fica travado enquanto a ilha roda, então feche antes de publicar:

```
Stop-Process -Name Ilha -ErrorAction SilentlyContinue
dotnet publish -c Release -o "$env:LOCALAPPDATA\Programs\Ilha"
Start-Process "$env:LOCALAPPDATA\Programs\Ilha\Ilha.exe"
```

Precisa do .NET 8 Desktop Runtime (vem junto com o SDK). O publish sai pré-compilado (ReadyToRun, no `Ilha.csproj`):
na primeira vez o `dotnet restore` baixa o compilador (`microsoft.netcore.app.crossgen2.win-x64`).

## Idiomas

Os textos da tela passam por `L.T("texto em português")` (`Language.cs`). Cada idioma é um arquivo
`idiomas/<código>.txt`: uma linha por texto, o português, um Tab e a tradução (`\n` = quebra de linha).
Texto sem tradução aparece em português. O idioma se escolhe na aba Aparência (o chip com o nome do outro
idioma troca e reabre a ilha) ou em Configurações; vale ao reabrir a ilha.
Para outro idioma: crie o arquivo e acrescente o código em `L.Available`.

## Status do Claude Code

A ilha mostra cada sessão do Claude Code (trabalhando, precisa de você, terminou) a partir dos hooks
dele. O próprio exe instalado é o hook: `Ilha.exe --claude-hook` lê o evento no stdin e grava o estado
em `%LOCALAPPDATA%\Ilha\claude`. Os hooks são `async`: não atrasam nem alteram o Claude Code.

A exceção é o `PermissionRequest`, síncrono, para os botões Permitir / Negar / No terminal da ilha. O hook
manda o pedido por um named pipe só deste usuário e espera o clique. Nada é permitido sem clique: com a ilha
fechada ou escondida, com "No terminal" ou depois de 60 s sem resposta, o hook não decide e o Claude Code
pergunta no terminal como sempre.

Junte isto ao `"hooks"` de `~/.claude/settings.json` (troque `<usuário>`; mantenha os hooks que já existem):

```json
"UserPromptSubmit":  [{ "hooks": [{ "type": "command", "command": "\"C:/Users/<usuário>/AppData/Local/Programs/Ilha/Ilha.exe\" --claude-hook", "async": true }] }],
"PermissionRequest": [{ "hooks": [{ "type": "command", "command": "\"C:/Users/<usuário>/AppData/Local/Programs/Ilha/Ilha.exe\" --claude-hook", "timeout": 120 }] }],
"PostToolUse":       [{ "hooks": [{ "type": "command", "command": "\"C:/Users/<usuário>/AppData/Local/Programs/Ilha/Ilha.exe\" --claude-hook", "async": true }] }],
"Notification":      [{ "hooks": [{ "type": "command", "command": "\"C:/Users/<usuário>/AppData/Local/Programs/Ilha/Ilha.exe\" --claude-hook", "async": true }] }],
"Stop":              [{ "hooks": [{ "type": "command", "command": "\"C:/Users/<usuário>/AppData/Local/Programs/Ilha/Ilha.exe\" --claude-hook", "async": true }] }],
"SessionEnd":        [{ "hooks": [{ "type": "command", "command": "\"C:/Users/<usuário>/AppData/Local/Programs/Ilha/Ilha.exe\" --claude-hook", "async": true }] }]
```

### Codex CLI

O Codex não tem hooks como o Claude Code, mas chama um programa ao fim de cada resposta. Para a ilha mostrar
"Codex · projeto: terminou", ponha esta linha em `~/.codex/config.toml` (troque `<usuário>`):

```toml
notify = ["C:/Users/<usuário>/AppData/Local/Programs/Ilha/Ilha.exe", "--codex-notify"]
```
