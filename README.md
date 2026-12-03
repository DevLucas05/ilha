# Ilha

"Dynamic Island" para Windows: um entalhe preto no topo da tela que abre com o cursor em cima ou com um clique.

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

## Status do Claude Code

A ilha mostra cada sessão do Claude Code (trabalhando, precisa de você, terminou) a partir dos hooks
dele. O próprio exe instalado é o hook: `Ilha.exe --claude-hook` lê o evento no stdin e grava o estado
em `%LOCALAPPDATA%\Ilha\claude`. Os hooks são `async`: não atrasam nem alteram o Claude Code.

Junte isto ao `"hooks"` de `~/.claude/settings.json` (troque `<usuário>`; mantenha os hooks que já existem):

```json
"UserPromptSubmit":  [{ "hooks": [{ "type": "command", "command": "\"C:/Users/<usuário>/AppData/Local/Programs/Ilha/Ilha.exe\" --claude-hook", "async": true }] }],
"PermissionRequest": [{ "hooks": [{ "type": "command", "command": "\"C:/Users/<usuário>/AppData/Local/Programs/Ilha/Ilha.exe\" --claude-hook", "async": true }] }],
"PostToolUse":       [{ "hooks": [{ "type": "command", "command": "\"C:/Users/<usuário>/AppData/Local/Programs/Ilha/Ilha.exe\" --claude-hook", "async": true }] }],
"Notification":      [{ "hooks": [{ "type": "command", "command": "\"C:/Users/<usuário>/AppData/Local/Programs/Ilha/Ilha.exe\" --claude-hook", "async": true }] }],
"Stop":              [{ "hooks": [{ "type": "command", "command": "\"C:/Users/<usuário>/AppData/Local/Programs/Ilha/Ilha.exe\" --claude-hook", "async": true }] }],
"SessionEnd":        [{ "hooks": [{ "type": "command", "command": "\"C:/Users/<usuário>/AppData/Local/Programs/Ilha/Ilha.exe\" --claude-hook", "async": true }] }]
```
