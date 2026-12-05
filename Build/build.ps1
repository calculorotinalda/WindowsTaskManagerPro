<#
.SYNOPSIS
    Automated build, portable single-file publish, and Inno Setup installer pipeline
    for Windows Task Manager Pro.
.DESCRIPTION
    Reads centralized metadata from project.config.json, logs all output to Logs\log.txt,
    restores, builds (Release), publishes a self-contained win-x64 single-file executable,
    compiles the Inno Setup installer, and validates all generated artifacts.
#>

[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
$stopwatch = [System.Diagnostics.Stopwatch]::StartNew()
$startTime = Get-Date
$transcriptStarted = $false
$finalStatus = 'FAILED'

# Resolve project root from Build\build.ps1
$scriptDir = Split-Path -Parent $MyInvocation.MyCommand.Path
$rootDir   = Split-Path -Parent $scriptDir

# Load centralized project settings
$configPath = Join-Path $rootDir 'project.config.json'
if (-not (Test-Path $configPath)) {
    Write-Error "Ficheiro de configuracao centralizado nao encontrado: $configPath"
    exit 1
}
$cfg = Get-Content -Path $configPath -Raw -Encoding UTF8 | ConvertFrom-Json

$logsDir            = Join-Path $rootDir $cfg.LogsDir
$logFile            = Join-Path $rootDir $cfg.BuildLogFile
$solutionPath       = Join-Path $rootDir $cfg.SolutionPath
$projectPath        = Join-Path $rootDir $cfg.ProjectPath
$publishDir         = Join-Path $rootDir $cfg.PublishDir
$exePath            = Join-Path $publishDir $cfg.ExecutableName
$iconPath           = Join-Path $rootDir $cfg.IconPath
$installerScript    = Join-Path $rootDir $cfg.InstallerScriptPath
$installerOutputDir = Join-Path $rootDir $cfg.InstallerOutputDir
$installerExePath   = Join-Path $installerOutputDir "$($cfg.InstallerBaseName).exe"

function Write-Phase {
    param([string]$Title)
    Write-Host ""
    Write-Host "================================================================================" -ForegroundColor Cyan
    Write-Host "  $Title" -ForegroundColor Cyan
    Write-Host "================================================================================" -ForegroundColor Cyan
}

function Find-InnoSetupCompiler {
    $candidates = @(
        'C:\Program Files (x86)\Inno Setup 6\ISCC.exe',
        'C:\Program Files\Inno Setup 6\ISCC.exe',
        'C:\Program Files (x86)\Inno Setup 5\ISCC.exe'
    )
    $cmd = Get-Command 'ISCC.exe' -ErrorAction SilentlyContinue
    if ($cmd) { $candidates = @($cmd.Source) + $candidates }

    foreach ($p in $candidates) {
        if ($p -and (Test-Path $p)) { return $p }
    }
    return $null
}

try {
    # Ensure Logs folder exists BEFORE starting transcript
    New-Item -ItemType Directory -Force -Path $logsDir | Out-Null

    # PHASE 2 — LOG INITIALIZATION
    Start-Transcript -Path $logFile -Force | Out-Null
    $transcriptStarted = $true

    Write-Host "================================================================================"
    Write-Host "  $($cfg.AppName) v$($cfg.Version) — BUILD AUTOMATICO"
    Write-Host "  Fabricante : $($cfg.Manufacturer)"
    Write-Host "  Inicio     : $($startTime.ToString('yyyy-MM-dd HH:mm:ss'))"
    Write-Host "  Diretorio  : $rootDir"
    Write-Host "  Log        : $logFile"
    Write-Host "================================================================================"

    # PHASE 1 — PREPARATION & ENVIRONMENT CHECKS
    Write-Phase "FASE 1 — PREPARACAO E VERIFICACAO DO AMBIENTE"

    $dotnetCmd = Get-Command 'dotnet' -ErrorAction SilentlyContinue
    if (-not $dotnetCmd) {
        throw ".NET SDK nao encontrado no PATH. Instale o .NET 8 SDK ou superior."
    }
    $dotnetVersion = (& dotnet --version).Trim()
    Write-Host "[OK] .NET SDK detetado: $dotnetVersion ($($dotnetCmd.Source))"

    $sdks = & dotnet --list-sdks
    Write-Host "[INFO] SDKs instalados:"
    $sdks | ForEach-Object { Write-Host "       $_" }

    $isccPath = Find-InnoSetupCompiler
    if (-not $isccPath) {
        throw "Inno Setup Compiler (ISCC.exe) nao encontrado. Instale o Inno Setup 6."
    }
    Write-Host "[OK] Inno Setup detetado: $isccPath"

    # Verify required project files
    foreach ($reqFile in @($solutionPath, $projectPath, $iconPath, $installerScript)) {
        if (-not (Test-Path $reqFile)) {
            throw "Ficheiro obrigatorio em falta: $reqFile"
        }
        Write-Host "[OK] Verificado: $reqFile"
    }

    # Create output directories
    New-Item -ItemType Directory -Force -Path $publishDir, $installerOutputDir | Out-Null

    # Clean old build/publish/installer artifacts safely (preserving Logs and source files)
    Write-Host "[INFO] A limpar artefactos antigos em Publish e Installer\Output..."
    if (Test-Path $exePath) { Remove-Item -Force $exePath }
    if (Test-Path $installerExePath) { Remove-Item -Force $installerExePath }
    Get-ChildItem -Path $publishDir -File -ErrorAction SilentlyContinue | Remove-Item -Force -ErrorAction SilentlyContinue

    # PHASE 5 CHECK — ICON VERIFICATION
    Write-Phase "FASE 2 & 5 — VERIFICACAO DO ICONE EMBUTIDO"
    $iconInfo = Get-Item $iconPath
    if ($iconInfo.Length -le 0) {
        throw "O ficheiro de icone esta vazio: $iconPath"
    }
    $csprojText = Get-Content -Path $projectPath -Raw -Encoding UTF8
    if ($csprojText -notmatch '<ApplicationIcon>Assets\\Icons\\app\.ico</ApplicationIcon>') {
        throw "O projeto C# nao tem <ApplicationIcon> configurado corretamente para incorporar app.ico."
    }
    Write-Host "[OK] Icone multi-resolucao validado ($($iconInfo.Length) bytes) e configurado no .csproj."

    # PHASE 3 — RESTORE & BUILD (RELEASE)
    Write-Phase "FASE 3 — RESTAURO DE DEPENDENCIAS E COMPILACAO (RELEASE)"

    Write-Host "[CMD] dotnet restore `"$solutionPath`""
    & dotnet restore $solutionPath
    if ($LASTEXITCODE -ne 0) {
        throw "Falha no 'dotnet restore' (codigo de saida: $LASTEXITCODE)."
    }
    Write-Host "[OK] Restauro de dependencias concluido."

    Write-Host "[CMD] dotnet build `"$solutionPath`" -c $($cfg.Configuration) --no-restore"
    & dotnet build $solutionPath `
        -c $cfg.Configuration `
        --no-restore `
        "-p:Version=$($cfg.Version)" `
        "-p:FileVersion=$($cfg.FileVersion)" `
        "-p:Company=$($cfg.Manufacturer)" `
        "-p:Product=$($cfg.AppName)"
    if ($LASTEXITCODE -ne 0) {
        throw "Falha no 'dotnet build -c $($cfg.Configuration)' (codigo de saida: $LASTEXITCODE)."
    }
    Write-Host "[OK] Compilacao Release concluida sem erros."

    # PHASE 4 — PORTABLE SINGLE-FILE PUBLISH
    Write-Phase "FASE 4 — PUBLICACAO PORTABLE SINGLE-FILE (SELF-CONTAINED WIN-X64)"

    $publishArgs = @(
        'publish', $projectPath,
        '-c', $cfg.Configuration,
        '-r', $cfg.Runtime,
        '--self-contained', 'true',
        '-p:PublishSingleFile=true',
        '-p:IncludeNativeLibrariesForSelfExtract=true',
        '-p:EnableCompressionInSingleFile=true',
        '-p:PublishTrimmed=false',
        '-p:OutputType=WinExe',
        '-p:DebugType=embedded',
        "-p:Version=$($cfg.Version)",
        "-p:FileVersion=$($cfg.FileVersion)",
        "-p:Company=$($cfg.Manufacturer)",
        "-p:Product=$($cfg.AppName)",
        '-o', $publishDir
    )

    Write-Host "[CMD] dotnet $($publishArgs -join ' ')"
    & dotnet @publishArgs
    if ($LASTEXITCODE -ne 0) {
        throw "Falha na publicacao single-file (codigo de saida: $LASTEXITCODE)."
    }

    # Ensure portable directory stays clean (remove any auxiliary non-exe debug symbols if emitted)
    Get-ChildItem -Path $publishDir -Filter '*.pdb' -ErrorAction SilentlyContinue | Remove-Item -Force -ErrorAction SilentlyContinue

    if (-not (Test-Path $exePath)) {
        throw "Executavel portable nao encontrado apos publicacao: $exePath"
    }
    Write-Host "[OK] Executavel portable single-file gerado: $exePath"

    # PHASE 6 & 7 — INNO SETUP COMPILATION
    Write-Phase "FASE 6 & 7 — COMPILACAO DO INSTALADOR INNO SETUP"

    $isccArgs = @(
        "/DAppName=$($cfg.AppName)",
        "/DAppVersion=$($cfg.Version)",
        "/DAppPublisher=$($cfg.Manufacturer)",
        "/DAppExeName=$($cfg.ExecutableName)",
        "/DAppIcon=$iconPath",
        "/DPublishDir=$publishDir",
        "/DOutputDir=$installerOutputDir",
        "/DOutputBaseFilename=$($cfg.InstallerBaseName)",
        "/DAppId=$($cfg.AppId)",
        $installerScript
    )

    Write-Host "[CMD] `"$isccPath`" $($isccArgs -join ' ')"
    & $isccPath @isccArgs
    if ($LASTEXITCODE -ne 0) {
        throw "Falha na compilacao do instalador Inno Setup (codigo de saida: $LASTEXITCODE)."
    }
    Write-Host "[OK] Instalador compilado com sucesso: $installerExePath"

    # PHASE 8 — FINAL VALIDATION
    Write-Phase "FASE 8 — VALIDACAO FINAL DOS ARTEFACTOS"

    if (-not (Test-Path $exePath)) {
        throw "Validacao falhou: executavel portable em falta ($exePath)."
    }
    if (-not (Test-Path $installerExePath)) {
        throw "Validacao falhou: instalador em falta ($installerExePath)."
    }

    $exeFile       = Get-Item $exePath
    $installerFile = Get-Item $installerExePath

    if ($exeFile.Length -le 1048576) {
        throw "Validacao falhou: tamanho inesperado do executavel portable ($($exeFile.Length) bytes)."
    }
    if ($installerFile.Length -le 1048576) {
        throw "Validacao falhou: tamanho inesperado do instalador ($($installerFile.Length) bytes)."
    }

    $exeHash       = (Get-FileHash -Path $exePath -Algorithm SHA256).Hash
    $installerHash = (Get-FileHash -Path $installerExePath -Algorithm SHA256).Hash
    $exeSizeMB     = [Math]::Round($exeFile.Length / 1MB, 2)
    $instSizeMB    = [Math]::Round($installerFile.Length / 1MB, 2)

    $stopwatch.Stop()
    $endTime = Get-Date
    $finalStatus = 'SUCCESS'

    Write-Host ""
    Write-Host "================================================================================" -ForegroundColor Green
    Write-Host "  RESUMO FINAL DO BUILD — ESTADO: $finalStatus" -ForegroundColor Green
    Write-Host "================================================================================" -ForegroundColor Green
    Write-Host "  Aplicacao           : $($cfg.AppName) v$($cfg.Version)"
    Write-Host "  .NET SDK            : $dotnetVersion"
    Write-Host "  Executavel Portable : $exePath ($exeSizeMB MB)"
    Write-Host "  SHA256 (Portable)   : $exeHash"
    Write-Host "  Instalador Setup    : $installerExePath ($instSizeMB MB)"
    Write-Host "  SHA256 (Installer)  : $installerHash"
    Write-Host "  Inicio              : $($startTime.ToString('yyyy-MM-dd HH:mm:ss'))"
    Write-Host "  Conclusao           : $($endTime.ToString('yyyy-MM-dd HH:mm:ss'))"
    Write-Host "  Duracao Total       : $([Math]::Round($stopwatch.Elapsed.TotalSeconds, 2))s"
    Write-Host "  Ficheiro de Log     : $logFile"
    Write-Host "  ESTADO FINAL        : $finalStatus"
    Write-Host "================================================================================" -ForegroundColor Green
}
catch {
    $stopwatch.Stop()
    $endTime = Get-Date
    $finalStatus = 'FAILED'

    Write-Host ""
    Write-Host "================================================================================" -ForegroundColor Red
    Write-Host "  ERRO NO PROCESSO DE BUILD — ESTADO: $finalStatus" -ForegroundColor Red
    Write-Host "================================================================================" -ForegroundColor Red
    Write-Host "  Mensagem : $($_.Exception.Message)" -ForegroundColor Red
    Write-Host "  Detalhes : $($_.ScriptStackTrace)" -ForegroundColor DarkRed
    Write-Host "  Conclusao: $($endTime.ToString('yyyy-MM-dd HH:mm:ss'))"
    Write-Host "  Duracao  : $([Math]::Round($stopwatch.Elapsed.TotalSeconds, 2))s"
    Write-Host "  ESTADO FINAL: $finalStatus"
    Write-Host "================================================================================" -ForegroundColor Red

    if ($transcriptStarted) {
        try { Stop-Transcript | Out-Null } catch {}
    }
    exit 1
}

if ($transcriptStarted) {
    try { Stop-Transcript | Out-Null } catch {}
}
exit 0
