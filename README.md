<div align="center">

<img src="ilha.ico" width="96" alt="Ícone da Ilha">

# Ilha

**A "Dynamic Island" que faltava no Windows.**

Um entalhe discreto no topo da tela que mostra o que está acontecendo agora
e abre quando você passa o mouse.

![Windows 10 e 11](https://img.shields.io/badge/Windows-10%20%7C%2011-0078D4)
![.NET 8](https://img.shields.io/badge/.NET-8-512BD4)
![WPF](https://img.shields.io/badge/interface-WPF-2b2b2b)
![Idiomas](https://img.shields.io/badge/idiomas-PT%20%7C%20EN-2ea44f)

</div>

## Como funciona

- **Fechada**, mostra só o mais importante do momento: a música, o timer, um download, o volume.
- **Aberta**, vira um painel com abas. Abre com o cursor em cima ou com um clique, que a mantém aberta.
- **Nunca interrompe:** não abre sozinha e some com jogo, vídeo ou apresentação em tela cheia.
- `Ctrl+Alt+O` abre a ilha de qualquer lugar. Dá para arrastá-la, e ela lembra a posição.

## O que ela faz

| | |
| --- | --- |
| 🎵 **Música** | Capa, progresso, controles e letra de qualquer player do Windows |
| 🎧 **Player próprio** | Arquivos do computador, Spotify, YouTube Music e Deezer |
| ⏱️ **Tempo** | Timer, Pomodoro, cronômetro e alarme |
| 🤖 **Claude Code** | Status de cada sessão, Permitir/Negar pela ilha e um agente para conversar |
| ✂️ **Ações rápidas** | Recorte e print da tela, texto da imagem (OCR), leitor de QR e conta-gotas |
| 📋 **Ferramentas** | Histórico da área de transferência e ferramentas de texto |
| 📦 **Prateleira** | Solte arquivos na ilha para zipar, compartilhar, converter ou levar a outro app |
| 🎛️ **Controles** | Volume por programa, Wi-Fi, Bluetooth, não perturbe, bloquear e desligar |
| 🌦️ **Clima** | Agora, as próximas 12 horas e um conselho |
| 📝 **Notas e apps** | Notas rápidas e um dock com seus programas |
| 💻 **Sistema** | CPU, GPU, RAM, bateria do Bluetooth, downloads, microfone e câmera em uso |

## Do seu jeito

Temas claros e escuros, vidro, cor sólida ou foto de fundo, fontes, efeitos e um personagem que reage ao que
acontece. São oito prontos, ou você importa o seu.

<div align="center">
<img src="docs/personagens.png" width="620" alt="Os oito personagens da Ilha, cada um com oito expressões">
</div>

## Privacidade

Não precisa de conta. A internet é usada só pelo que depende dela: o clima
([Open-Meteo](https://open-meteo.com)), as letras ([LRCLIB](https://lrclib.net), que recebe título, artista e
duração da música), os sites do player e o agente do Claude Code.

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

Precisa do .NET 8 Desktop Runtime (vem junto com o SDK).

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

## Inspiração

A ideia vem da Dynamic Island do iPhone e do [Atoll](https://github.com/Ebullioscopic/Atoll), para macOS.
