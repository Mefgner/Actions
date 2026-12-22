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

$dist = Join-Path $root 'dist'
$appOut = Join-Path $dist 'publish'
$packagingCfg = Join-Path $root 'Installer\NuGet.Config'

Write-Host '[1/4] Building Actions (Release) with its own .NET...'
if (Test-Path $appOut) { Remove-Item $appOut -Recurse -Force }
dotnet publish .\Actions.csproj -c Release -r win-x64 --self-contained true "-p:Voice=$($WithVoice.IsPresent.ToString().ToLower())" -p:SatelliteResourceLanguages=en -p:DebugType=none -p:RestoreConfigFile="$packagingCfg" -o $appOut
if ($LASTEXITCODE -ne 0) { throw "Actions build failed ($LASTEXITCODE)" }

$stage = Join-Path $dist 'stage'
$payloadZip = Join-Path $root 'Installer\payload.zip'

if (Test-Path $stage) { Remove-Item $stage -Recurse -Force }
New-Item -ItemType Directory -Path $stage -Force | Out-Null

Write-Host '[2/4] Staging app files and language overlays...'
Copy-Item (Join-Path $appOut '*') $stage -Recurse -Force

# Python, NumPy and ONNX Runtime keep their licences in their own folders.
$stageLicenses = Join-Path $stage 'licenses'
New-Item -ItemType Directory -Path $stageLicenses -Force | Out-Null
Copy-Item (Join-Path $root 'LICENSE'), (Join-Path $root 'THIRD-PARTY-NOTICES.md'), (Join-Path $root 'licenses\*.txt') $stageLicenses
if ($WithVoice) { Copy-Item (Join-Path $root 'licenses\voice') $stageLicenses -Recurse }
foreach ($pack in 'microsoft.netcore.app.runtime.win-x64', 'microsoft.windowsdesktop.app.runtime.win-x64') {
    $folder = Get-ChildItem (Join-Path $env:NUGET_PACKAGES $pack) -Directory | Sort-Object { [version]$_.Name } | Select-Object -Last 1
    $texts = Get-ChildItem $folder.FullName -File | Where-Object { $_.Name -match '^(LICENSE|THIRD-PARTY-NOTICES)' }
    if (-not $texts) { throw "No licence files in $($folder.FullName)" }
    foreach ($text in $texts) { Copy-Item $text.FullName (Join-Path $stageLicenses "$pack-$($text.BaseName).txt") }
}

if (-not $SkipModel) {
    Write-Host '[2b/4] Staging intent model, ONNX runtime and Python...'
    $modelFiles = 'intent.onnx', 'labels.json', 'vocab.tsv' | ForEach-Object { Join-Path $root ".model\intent\$_" }
    $pythonRuntime = Join-Path $root '.python\runtime'
    $pythonLib = Join-Path $root '.python\lib'
    foreach ($path in $pythonRuntime, $pythonLib, (Join-Path $pythonLib 'onnxruntime')) {
        if (-not (Test-Path $path)) { throw "Missing $path. Run: python prepare_python.py" }
    }
    # A package without its model would install silently and never suggest anything.
    foreach ($path in $modelFiles) {
        if (-not (Test-Path $path)) { throw "Missing $path. See ML.md, or pass -SkipModel to build without the model." }
    }

    Copy-Item (Join-Path $root 'suggest.py') $stage
    $stageModel = Join-Path $stage '.model\intent'
    New-Item -ItemType Directory -Path $stageModel -Force | Out-Null
    Copy-Item $modelFiles $stageModel

    $stageLib = Join-Path $stage 'ml\lib'
    New-Item -ItemType Directory -Path $stageLib -Force | Out-Null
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
        # Without these Whisper does not start on a computer that lacks the Visual C++ runtime.
        $voiceRuntime = Join-Path $root '.python\voice'
        if (-not (Test-Path $voiceRuntime)) { throw "Missing $voiceRuntime. Run: python prepare_python.py" }
        Copy-Item (Join-Path $voiceRuntime '*') $stageVoice
    }
}

Write-Host '[3/4] Packing payload.zip...'
if (Test-Path $payloadZip) { Remove-Item $payloadZip -Force }
Add-Type -AssemblyName System.IO.Compression.FileSystem
[System.IO.Compression.ZipFile]::CreateFromDirectory($stage, $payloadZip, [System.IO.Compression.CompressionLevel]::Optimal, $false)
$zipMB = [math]::Round((Get-Item $payloadZip).Length / 1MB, 2)
Write-Host "      payload.zip: $zipMB MB"

Write-Host '[4/4] Building ActionsSetup...'
# The voice package has its own name, so it never replaces the default one.
$setupName = if ($WithVoice) { 'ActionsSetup-Voice' } else { 'ActionsSetup' }
$setupOut = Join-Path $dist $setupName
if (Test-Path $setupOut) { Remove-Item $setupOut -Recurse -Force }
dotnet build .\Installer\ActionsSetup.csproj -c Release -p:RestoreConfigFile="$packagingCfg" -o $setupOut
if ($LASTEXITCODE -ne 0) { throw "ActionsSetup build failed ($LASTEXITCODE)" }

Remove-Item $stage, $appOut -Recurse -Force
Remove-Item $payloadZip -Force -ErrorAction SilentlyContinue

$exePath = Join-Path $setupOut "$setupName.exe"
if ($WithVoice) { Move-Item (Join-Path $setupOut 'ActionsSetup.exe') $exePath }
$totalMB = [math]::Round(((Get-ChildItem $setupOut -File | Measure-Object Length -Sum).Sum) / 1MB, 2)
Write-Host ""
Write-Host "Done! Installer ready at: $exePath (package size: $totalMB MB)"
