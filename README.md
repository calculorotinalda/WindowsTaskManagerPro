# Windows Task Manager Pro

Aplicação desktop profissional em **C# (.NET 8, WPF + WebView2, MVVM)** para gestão avançada de tarefas agendadas do Windows, diagnóstico do Registo (`TaskCache\Tree` e `TaskCache\Tasks`), auditoria completa e backup/restauro XML.

## Funcionalidades Principais

- **Dashboard Interativo (WebView2 + HTML5/CSS3/JS Glassmorphism)**
  - KPIs em tempo real: Total de tarefas, Ativas, Em execução, Desativadas e Com erros.
  - Gráficos SVG interativos (distribuição por estado, top pastas e tipos de agendamento).
  - Últimas tarefas executadas, próximas tarefas agendadas e estado do serviço `Schedule`.
  - Tema **Dark Mode** por defeito e **Light Mode** opcional sincronizados entre WPF e WebView2.

- **Explorador Completo de Tarefas**
  - Árvore hierárquica de pastas do Agendador de Tarefas.
  - Listagem detalhada com pesquisa instantânea e filtros por Estado, Âmbito (Sistema/Utilizador) e Tipo de Agendamento.
  - Painel lateral de propriedades (executável, argumentos, utilizador, código HRESULT traduzido, triggers e XML).
  - Operações individuais e em lote: **Criar, Modificar, Executar, Parar, Ativar, Desativar, Eliminar, Exportar XML e Importar XML**.

- **Editor Visual de Tarefas e Agendamentos**
  - Execução única, diária, semanal, mensal, ao iniciar o Windows, no início de sessão, mediante eventos (Event Log / ID) e intervalos personalizados.
  - Repetição automática, data de início/fim, condições de energia/inatividade/rede, execução sem sessão iniciada (quando autorizada) e recuperação automática após falhas.

- **Registry Explorer (`TaskCache\Tree` e `TaskCache\Tasks`)**
  - Navegação segura (somente leitura) nas chaves `HKLM\SOFTWARE\Microsoft\Windows NT\CurrentVersion\Schedule\TaskCache\Tree` e `Tasks`.
  - Visualização de valores, GUIDs, cruzamento automático `Tree ↔ Tasks ↔ Agendador de Tarefas`, deteção de tarefas órfãs/inconsistentes e exportação de relatórios de diagnóstico (JSON/CSV/TXT).
  - Proteção integrada: nunca elimina chaves internas do `TaskCache` diretamente como substituto da API oficial do Agendador.

- **Segurança, UAC, Histórico, Logs e Backup/Restauro**
  - Deteção automática de privilégios administrativos e elevação UAC com um clique.
  - Proteção contra eliminação/modificação acidental de tarefas críticas do Windows (`\Microsoft\Windows\*`).
  - Backup XML automático opcional antes da eliminação, exportação em lote para ZIP, validação rigorosa de XML na importação e backup/restauro das definições.
  - Histórico de auditoria e logs técnicos gravados em `%LocalAppData%\WindowsTaskManagerPro\`.

## Estrutura do Projeto

```text
WindowsTaskManagerPro/
├── WindowsTaskManagerPro.sln
├── project.config.json
├── Directory.Build.props
├── src/
│   └── WindowsTaskManagerPro/
│       ├── Views/
│       ├── ViewModels/
│       ├── Models/
│       ├── Services/
│       ├── Helpers/
│       ├── Converters/
│       ├── Resources/WebUI/
│       ├── Assets/Icons/ & Images/
│       ├── Styles/
│       └── App.xaml
├── Installer/
│   └── WindowsTaskManagerPro.iss
├── Build/
│   └── build.ps1
├── Logs/
├── Publish/
├── README.md
└── LICENSE
```

## Requisitos de Compilação

- Windows 10/11 (x64)
- [.NET 8 SDK](https://dotnet.microsoft.com/download) (ou superior)
- [Inno Setup 6](https://jrsoftware.org/isinfo.php) (`ISCC.exe`)

## Compilação e Distribuição Automática

Execute o script único `Build\build.ps1` a partir do PowerShell:

```powershell
powershell -ExecutionPolicy Bypass -File .\Build\build.ps1
```

O script executa automaticamente todas as fases:
1. Verificação do `.NET SDK`, `ISCC.exe`, estrutura e ícone `app.ico`.
2. Registo completo em `Logs\log.txt`.
3. `dotnet restore` e `dotnet build -c Release`.
4. Publicação **portable single-file self-contained (`win-x64`)** em `Publish\WindowsTaskManagerPro.exe` (não requer instalação prévia do .NET Runtime).
5. Compilação do instalador Inno Setup em `Installer\Output\WindowsTaskManagerPro_Setup.exe` com o mesmo ícone da aplicação.
6. Validação final da existência, tamanhos e hashes SHA-256 dos artefactos.

## Requisitos de Execução (Utilizador Final)

- Windows 10 ou Windows 11 (64-bit).
- **Não requer .NET Runtime instalado** (executável self-contained).
- Microsoft Edge WebView2 Runtime (pré-instalado no Windows 10/11; inclui fallback WPF nativo caso não esteja presente).
