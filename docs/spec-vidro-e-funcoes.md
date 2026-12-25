# Spec — Vidro Translúcido Real e Funções Acionáveis (Ilha)

## Objetivo
1. Devolver o **efeito de vidro translúcido** ao Ilha mesmo quando a Captura da área de trabalho da NVIDIA estiver ligada, tornar o desfoque mais cristalino quando disponível e dar feedback claro na aba Aparência.
2. Eliminar comportamentos silenciosos ou "de enfeite" nos módulos de controles, ações rápidas, Bluetooth, clima, dock e agente.

---

## Frente A — Vidro Translúcido Real (`VidroReal` / Opus 5.5)
**Arquivos sob responsabilidade:** `IslandWindow.xaml`, `IslandWindow.xaml.cs`, `Settings.cs`, `Modules/AppearanceModule.cs`, `SettingsWindow.cs`, `idiomas/en.txt`.

### Problemas atuais
- Quando `Nvidia.DesktopCapture` é `true` (`_excluded == false`), `RefreshGlass()` força `Island.Background = _solid` (100% opaco), fazendo o botão **Vidro** parecer que não funciona.
- Mesmo com `_excluded == true`, a película `0.42 + 0.45 * light` chega a ~87% opaca sobre fundos claros, escondendo o desfoque translúcido.
- Na aba **Aparência**, clicar em **Vidro** ou em efeitos (`Aura`, `Brilho`, `Estações`, `Física`) com animações do Windows desligadas (`Ui.Motion == false`) não avisa o usuário do porquê nada mudou.

### Requisitos
1. **Vidro translúcido compatível com NVIDIA (`!_excluded`):** quando `!_solidBackground && _photo == null && !_lightGraphics` e `!_excluded`, em vez de `_solid` opaco, aplicar uma superfície translúcida fosca real (ex.: gradiente/película translúcida com alfa ~`0x98`–`0xB0` na cor de fundo + leve reflexo especular superior tipo *liquid glass* + borda iluminada), permitindo ver o conteúdo atrás da ilha sem ativar `WDA_EXCLUDEFROMCAPTURE` e sem bloquear gravações da NVIDIA.
2. **Desfoque (`ScreenBackdrop`) mais translúcido quando `_excluded == true`:** ajustar a curva de alfa de `RefreshGlass()` para algo mais translúcido e legível (ex.: `Math.Clamp(0.28 + 0.34 * light, 0.28, 0.62)`) preservando contraste em temas claro e escuro.
3. **Opção explícita `Settings.ForceGlass`:** adicionar `bool ForceGlass` (padrão `false`, incluído no `ResetAppearance()`) em `Settings.cs`, exposto em `AppearanceModule.cs` e `SettingsWindow.cs` (ex.: chip/checkbox "Forçar desfoque" com tooltip explicando que usa o desfoque completo mesmo com a captura da NVIDIA ligada). Em `ApplyCaptureMode()`, usar `bool exclude = !Nvidia.DesktopCapture || Settings.ForceGlass;`.
4. **Feedback honesto na aba Aparência:**
   - Exibir nota curta abaixo de "Estilo" quando o modo Vidro estiver em translúcido compatível com NVIDIA (ou bloqueado por transparência do Windows / modo leve).
   - Se `Ui.Motion == false` e o usuário clicar em `Aura`, `Brilho`, `Estações` ou `Física` para ligar um efeito, avisar discretamente (ou oferecer/ativar `AlwaysAnimate`) para que os efeitos funcionem de fato.
5. Atualizar novas strings em `idiomas/en.txt`.

---

## Frente B — Funções Reais e Feedback (`FuncoesReais` / Sonnet 5.5)
**Arquivos sob responsabilidade:** `Modules/ControlsModule.cs`, `Modules/QuickActionsModule.cs`, `Modules/BluetoothModule.cs`, `Modules/WeatherModule.cs`, `Modules/DockModule.cs`, `Modules/AgentModule.cs`.

### Requisitos
1. **`ControlsModule.cs`:**
   - **Não perturbe:** além de gravar `NOC_GLOBAL_SETTING_TOASTS_ENABLED`, notificar o shell via `SendMessageTimeout(HWND_BROADCAST, WM_SETTINGCHANGE, ...)` para efeito imediato; tratar falhas de registro com aviso visível.
   - **Wi-Fi / Bluetooth (`Flip`):** não engolir exceções silenciosamente; mostrar feedback curto no botão/tooltip caso o Windows recuse a troca e sincronizar o estado real após `SetStateAsync`.
   - **Área de trabalho limpa (`ToggleCleanDesktop`):** garantir descoberta confiável de `SHELLDLL_DefView`/`SysListView32` sob `Progman` e `WorkerW` (Windows 11) e refletir o estado real em `Ui.Light`.
2. **`QuickActionsModule.cs`:**
   - Garantir feedback imediato e acionável em todas as ações (`Recorte`, `Tela inteira`, `Texto`/OCR, `QR`, `Cor`, botões `NVIDIA`), sem cliques mudos ou estados presos em `_busy`.
3. **`BluetoothModule.cs`, `WeatherModule.cs`, `DockModule.cs`, `AgentModule.cs`:**
   - Eliminar falhas silenciosas e estados travados (ex.: `_busy` preso no `AgentModule`, erro de rede/cidade sem mensagem clara no `WeatherModule`, erro ao abrir atalho no `DockModule`, dispositivos Bluetooth sem feedback claro).
   - Preservar otimizações de performance existentes.
