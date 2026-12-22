<#
.SYNOPSIS
Builds Actions (Release) and packages a standalone Windows per-user installer in dist\.
#>
[CmdletBinding()]
param(
    [switch]$SkipModel,
    # Voice input is being reworked, so the default package has none.
    [switch]$WithVoice
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
Set-Location $root

$env:DOTNET_CLI_HOME = Join-Path $root '.dotnet'
$env:NUGET_PACKAGES = Join-Path $root '.dotnet\packages'
$env:DOTNET_SKIP_FIRST_TIME_EXPERIENCE = '1'
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$nugetCfg = Join-Path $root 'NuGet.Config'

# If user roaming NuGet.Config is unreadable (e.g. restricted sandbox), redirect APPDATA to workspace .dotnet.
$roamingNuget = Join-Path $env:APPDATA 'NuGet\NuGet.Config'
try {
    if (Test-Path $roamingNuget) { [void][System.IO.File]::ReadAllBytes($roamingNuget) }
} catch {
    $env:APPDATA = Join-Path $root '.dotnet\appdata'
    New-Item -ItemType Directory -Path (Join-Path $env:APPDATA 'NuGet') -Force | Out-Null
    Copy-Item $nugetCfg (Join-Path $env:APPDATA 'NuGet\NuGet.Config') -Force
}

Write-Host '[1/4] Building Actions (Release)...'
dotnet build .\Actions.csproj -c Release "-p:Voice=$($WithVoice.IsPresent.ToString().ToLower())" -p:RestoreConfigFile="$nugetCfg"
if ($LASTEXITCODE -ne 0) { throw "Actions build failed ($LASTEXITCODE)" }

$appOut = Join-Path $root 'bin\Release\net10.0-windows'
$stage = Join-Path $root 'dist\stage'
$dist = Join-Path $root 'dist'
$payloadZip = Join-Path $root 'Installer\payload.zip'

if (Test-Path $stage) { Remove-Item $stage -Recurse -Force }
New-Item -ItemType Directory -Path $stage -Force | Out-Null

Write-Host '[2/4] Staging app files and language overlays...'
Copy-Item (Join-Path $appOut 'Actions.exe') $stage
Copy-Item (Join-Path $appOut 'Actions.dll') $stage
Copy-Item (Join-Path $appOut 'Actions.Core.dll') $stage
Copy-Item (Join-Path $appOut 'Actions.deps.json') $stage
Copy-Item (Join-Path $appOut 'Actions.runtimeconfig.json') $stage
Copy-Item (Join-Path $root 'locales') (Join-Path $stage 'locales') -Recurse -Force

if (-not $SkipModel) {
    Write-Host '[2b/4] Staging intent model, ONNX runtime and Python...'
    $modelFiles = 'intent.onnx', 'labels.json', 'vocab.tsv' | ForEach-Object { Join-Path $root ".model\intent\$_" }
    $ortLib = Join-Path $root '..\..\experiments\001-actions\encoders\lib\onnxruntime'
    $pythonRuntime = Join-Path $root '.python\runtime'
    $pythonLib = Join-Path $root '.python\lib'
    foreach ($path in $pythonRuntime, $pythonLib) {
        if (-not (Test-Path $path)) { throw "Missing $path. Run: python prepare_python.py" }
    }
    # A package without its model would install silently and never suggest anything.
    foreach ($path in $modelFiles + $ortLib) {
        if (-not (Test-Path $path)) { throw "Missing $path. See ML.md, or pass -SkipModel to build without the model." }
    }

    Copy-Item (Join-Path $root 'suggest.py') $stage
    $stageModel = Join-Path $stage '.model\intent'
    New-Item -ItemType Directory -Path $stageModel -Force | Out-Null
    Copy-Item $modelFiles $stageModel

    $stageLib = Join-Path $stage 'ml\lib'
    New-Item -ItemType Directory -Path $stageLib -Force | Out-Null
    Copy-Item $ortLib (Join-Path $stageLib 'onnxruntime') -Recurse -Force
    Copy-Item (Join-Path $pythonLib '*') $stageLib -Recurse -Force
    Copy-Item $pythonRuntime (Join-Path $stage 'python') -Recurse -Force
}

if ($WithVoice) {
    $voiceSrc = Join-Path $root '.voice'
    if (Test-Path (Join-Path $voiceSrc 'whisper-server.exe')) {
        Write-Host '[2c/4] Staging offline Whisper engine and default Base model...'
        $stageVoice = Join-Path $stage 'voice'
        New-Item -ItemType Directory -Path $stageVoice -Force | Out-Null
        Copy-Item (Join-Path $voiceSrc 'whisper-server.exe') $stageVoice
        Copy-Item (Join-Path $voiceSrc 'whisper.dll') $stageVoice
        Copy-Item (Join-Path $voiceSrc 'ggml.dll') $stageVoice
        Copy-Item (Join-Path $voiceSrc 'ggml-base.dll') $stageVoice
        Copy-Item (Join-Path $voiceSrc 'ggml-cpu-*.dll') $stageVoice
        $baseModel = Join-Path $voiceSrc 'ggml-base-q5_1.bin'
        if (Test-Path $baseModel) { Copy-Item $baseModel $stageVoice }
    }
}

Write-Host '[3/4] Packing payload.zip...'
if (Test-Path $payloadZip) { Remove-Item $payloadZip -Force }
Add-Type -AssemblyName System.IO.Compression.FileSystem
[System.IO.Compression.ZipFile]::CreateFromDirectory($stage, $payloadZip, [System.IO.Compression.CompressionLevel]::Optimal, $false)
$zipMB = [math]::Round((Get-Item $payloadZip).Length / 1MB, 2)
Write-Host "      payload.zip: $zipMB MB"

Write-Host '[4/4] Building ActionsSetup...'
$setupOut = Join-Path $dist 'ActionsSetup'
if (Test-Path $setupOut) { Remove-Item $setupOut -Recurse -Force }
dotnet build .\Installer\ActionsSetup.csproj -c Release -p:RestoreConfigFile="$nugetCfg" -o $setupOut
if ($LASTEXITCODE -ne 0) { throw "ActionsSetup build failed ($LASTEXITCODE)" }

Remove-Item $stage -Recurse -Force
Remove-Item $payloadZip -Force -ErrorAction SilentlyContinue

$exePath = Join-Path $setupOut 'ActionsSetup.exe'
$totalMB = [math]::Round(((Get-ChildItem $setupOut -File | Measure-Object Length -Sum).Sum) / 1MB, 2)
Write-Host ""
Write-Host "Done! Installer ready at: $exePath (package size: $totalMB MB)"
