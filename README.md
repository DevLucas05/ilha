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
