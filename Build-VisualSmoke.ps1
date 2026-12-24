param(
    [switch]$Interaction,
    [switch]$IdlePerformance,
    [switch]$YandexWeb,
    [string]$VideoPath
)

$ErrorActionPreference = 'Stop'

if (($Interaction -and $IdlePerformance) -or ($YandexWeb -and ($Interaction -or $IdlePerformance -or $VideoPath))) {
    throw 'Use one smoke test mode at a time.'
}

$compiler = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
$root = $PSScriptRoot
$outputRoot = Join-Path (Split-Path -Parent $root) 'work\visual-smoke'
$runId = '{0}-{1}-{2}' -f (
    (Get-Date -Format 'yyyyMMdd-HHmmssfff'),
    $PID,
    ([Guid]::NewGuid().ToString('N').Substring(0, 8)))
$outputDirectory = Join-Path $outputRoot $runId
$outputName = 'WBToolbox.VisualSmoke.exe'
if ($Interaction) {
    $outputName = 'WBToolbox.MiniInteractionSmoke.exe'
}
elseif ($IdlePerformance) {
    $outputName = 'WBToolbox.IdlePerformanceSmoke.exe'
}
$outputFile = Join-Path $outputDirectory $outputName

New-Item -ItemType Directory -Path $outputDirectory -Force | Out-Null
& (Join-Path $root 'Build-WebView2.ps1') -OutputDirectory $outputDirectory

$inputs = @( & (Join-Path $root 'Get-NativeInputs.ps1') -OutputDirectory $outputDirectory )
$inputs += @(
    Join-Path $root 'Tests\VisualSmoke.cs'
    Join-Path $root 'Tests\MiniInteractionSmoke.cs'
    Join-Path $root 'Tests\IdlePerformanceSmoke.cs'
)

$arguments = @(
    '/nologo'
    '/target:exe'
    '/platform:anycpu'
    '/optimize+'
    "/out:$outputFile"
    $(if ($Interaction) { '/main:WBToolbox.Native.Tests.MiniInteractionSmoke' } elseif ($IdlePerformance) { '/main:WBToolbox.Native.Tests.IdlePerformanceSmoke' } else { '/main:WBToolbox.Native.Tests.VisualSmoke' })
) + $inputs

& $compiler @arguments
if ($LASTEXITCODE -ne 0) {
    exit $LASTEXITCODE
}

if ($Interaction) {
    Write-Output "Smoke executable: $outputFile"
    return
}

if ($YandexWeb) {
    & $outputFile $outputDirectory '--yandex-web'
}
elseif ($IdlePerformance) {
    & $outputFile $outputDirectory
}
else {
    if ([string]::IsNullOrWhiteSpace($VideoPath)) {
        & $outputFile $outputDirectory
    }
    else {
        & $outputFile $outputDirectory $VideoPath
    }
}
if ($LASTEXITCODE -ne 0) {
    exit $LASTEXITCODE
}

if ($IdlePerformance) {
    Write-Output "Idle performance smoke: $outputDirectory"
}
else {
    Write-Output "Visual smoke: $outputDirectory"
}
