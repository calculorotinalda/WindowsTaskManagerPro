# Windows Task Manager Pro — Apresentação da Solução

## 1. Visão Geral

O **Windows Task Manager Pro** é uma aplicação desktop comercial para Windows 10 e Windows 11 (x64), desenvolvida em **C# (.NET 8)** com **WPF + WebView2 (HTML5/CSS3/JS)** e arquitetura **MVVM**, concebida para administração avançada das tarefas agendadas do Windows e diagnóstico da estrutura interna do Registo (`TaskCache`).

A solução substitui fluxos fragmentados da consola clássica do Agendador por uma experiência moderna, responsiva, segura e totalmente automatizada desde o código-fonte até ao executável portable single-file e ao instalador Inno Setup.

---

## 2. Arquitetura Técnica

A aplicação segue rigorosamente o padrão **MVVM (Model-View-ViewModel)** com separação clara entre apresentação, estado/comandos e serviços nativos do Windows:

| Camada | Componentes | Responsabilidade |
| :--- | :--- | :--- |
| **Apresentação (Views & WebUI)** | `MainWindow.xaml`, `TaskEditorDialog.xaml`, `ImportTaskDialog.xaml`, `ConfirmDialog.xaml`, `dashboard.html`, `schedules.html` | Interface WPF moderna com tema Dark/Light, Glassmorphism via WebView2, gráficos SVG interativos e diálogos temáticos. |
| **Lógica de Vista (ViewModels)** | `MainViewModel.cs`, `TaskEditorViewModel.cs` | Comandos assíncronos (`CommunityToolkit.Mvvm`), pesquisa instantânea, filtros avançados, operações em lote, notificações Toast e ponte bidirecional C# ↔ JS. |
| **Serviços Windows (Services)** | `TaskSchedulerService.cs`, `RegistryExplorerService.cs`, `SecurityService.cs`, `LoggingService.cs`, `SettingsService.cs` | Acesso oficial à API do Agendador (`Microsoft.Win32.TaskScheduler`), consulta 64-bit ao Registo (`TaskCache\Tree` e `Tasks`), verificação de serviço `Schedule`, deteção/elevação UAC, proteção de tarefas críticas, auditoria e backup/restauro XML. |
| **Modelos (Models)** | `ScheduledTaskItem`, `TaskFolderNode`, `TaskEditModels`, `RegistryModels`, `HistoryAndLogModels` | Entidades fortemente tipadas para tarefas, pastas, triggers, condições, diagnósticos do Registo, logs e definições. |
| **Configuração Centralizada** | `project.config.json`, `Directory.Build.props` | Fonte única de verdade para nome, versão, fabricante, runtime, caminhos de publicação, ícone e metadados do instalador. |

---

## 3. Funcionalidades Implementadas

### 3.1. Dashboard Analítico (WebView2 + Glassmorphism)
- Indicadores KPI em tempo real: Total de tarefas, Ativas, Em execução, Desativadas e Com erros.
- Estado do serviço Windows `Schedule` e indicador de privilégios administrativos (UAC).
- Gráficos SVG interativos offline (distribuição por estado, top pastas e tipos de agendamento).
- Listagens clicáveis de **Últimas Tarefas Executadas** e **Próximas Tarefas Agendadas**.

### 3.2. Explorador Avançado de Tarefas
- Navegação em árvore por pastas do Agendador (`\`, `\Microsoft\Windows\...`, pastas personalizadas).
- Pesquisa instantânea global e filtros por Estado, Âmbito (Sistema/Utilizador), Tipo de Agendamento e subpastas.
- Painel lateral de propriedades com executável, argumentos, utilizador, explicação em português do código `HRESULT` da última execução, resumo de acionadores e cópia rápida do XML.
- Operações individuais e em lote: **Criar, Modificar, Executar, Parar, Ativar, Desativar, Eliminar, Exportar XML/ZIP e Importar XML**.

### 3.3. Editor Visual de Tarefas e Agendamentos
- Configuração completa em 5 separadores: **Geral e Segurança**, **Ações**, **Agendamentos (Visual)**, **Condições** e **Avançadas e Recuperação**.
- Suporte para todos os tipos de acionadores: execução única, diária, semanal, mensal, ao iniciar o Windows, no início de sessão, mediante eventos (`Event Log` / `Event ID`) e intervalos personalizados com repetição automática e datas de início/fim.
- Mapa horário visual de 24 horas (WebView2) com filtragem interativa por hora na secção **Agendamentos**.

### 3.4. Registry Explorer (`TaskCache\Tree` & `TaskCache\Tasks`)
- Inspeção segura das chaves:
  - `HKLM\SOFTWARE\Microsoft\Windows NT\CurrentVersion\Schedule\TaskCache\Tree`
  - `HKLM\SOFTWARE\Microsoft\Windows NT\CurrentVersion\Schedule\TaskCache\Tasks`
- Navegador hierárquico de chaves, visualizador de valores e GUIDs.
- Motor de diagnóstico e cruzamento **Tree ↔ Tasks ↔ API do Agendador** para detetar entradas órfãs em `Tree`, chaves órfãs em `Tasks`, caminhos inconsistentes ou tarefas ausentes/restritas.
- Exportação de relatórios de diagnóstico em **JSON, CSV e TXT**.
- **Eliminação Protegida no Registo:** permite apagar entradas individuais ou selecionadas em lote (em `TaskCache\Tree`, `TaskCache\Tasks\{GUID}` e no Agendador associado) com verificação obrigatória de Administrador, alerta para tarefas críticas do sistema, proteção das chaves raiz e criação automática opcional de cópia de segurança `.reg` / XML antes da remoção.

### 3.5. Segurança, Proteção, Logs e Backup/Restauro
- Deteção automática de privilégios de Administrador com elevação UAC num clique, permitindo leitura sem elevação sempre que possível.
- Proteção dedicada para tarefas críticas do Windows (`\Microsoft\Windows\*`, Defender, Windows Update, `SYSTEM`), bloqueando eliminações acidentais em lote e apresentando alertas destacados.
- Backup XML automático opcional antes de eliminar tarefas, exportação em lote para ZIP e validação rigorosa de XML antes de importar/substituir tarefas existentes.
- Histórico persistente de auditoria e logs técnicos pesquisáveis e exportáveis.

---

## 4. Pipeline de Compilação e Distribuição (`Build\build.ps1`)

O ficheiro `Build\build.ps1` automatiza todo o ciclo de compilação e empacotamento a partir de `project.config.json`:

1. Validação do `.NET SDK`, `ISCC.exe` (Inno Setup), estrutura do projeto e ícone multi-resolução (`app.ico`).
2. Registo integral da sessão de build em `Logs\log.txt` (`Start-Transcript`).
3. Restauro NuGet (`dotnet restore`) e compilação `Release` (`dotnet build -c Release`).
4. Publicação **portable single-file self-contained (`win-x64`)** em `Publish\WindowsTaskManagerPro.exe` (sem necessidade de instalar o .NET Runtime no destino).
5. Compilação automática do instalador **Inno Setup** em `Installer\Output\WindowsTaskManagerPro_Setup.exe`, utilizando o mesmo ícone profissional incorporado.
6. Validação final de existência, tamanho e hash **SHA-256** de todos os artefactos.

```powershell
powershell -ExecutionPolicy Bypass -File .\Build\build.ps1
```
