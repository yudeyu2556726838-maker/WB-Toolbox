$ErrorActionPreference = 'Stop'

$compiler = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
$root = $PSScriptRoot
$outputDirectory = Join-Path $root 'dist'
$outputFile = Join-Path $outputDirectory 'WB-Toolbox-v4.0.0-alpha.55.exe'
$icon = Join-Path $root 'Assets\WBToolbox.ico'

if (-not (Test-Path -LiteralPath $compiler)) {
    throw "未找到 C# 编译器：$compiler"
}
if (-not (Test-Path -LiteralPath $icon)) {
    throw "未找到应用图标：$icon"
}

New-Item -ItemType Directory -Path $outputDirectory -Force | Out-Null
& (Join-Path $root 'Build-WebView2.ps1') -OutputDirectory $outputDirectory

$inputs = @( & (Join-Path $root 'Get-NativeInputs.ps1') -OutputDirectory $outputDirectory )

$arguments = @(
    '/nologo'
    '/target:winexe'
    '/platform:anycpu'
    '/optimize+'
    '/debug-'
    "/out:$outputFile"
    "/win32icon:$icon"
    "/win32manifest:$(Join-Path $root 'app.manifest')"
) + $inputs

& $compiler @arguments
if ($LASTEXITCODE -ne 0) {
    exit $LASTEXITCODE
}

Copy-Item -LiteralPath (Join-Path $root 'App.config') -Destination "$outputFile.config" -Force
Write-Output "Built: $outputFile"
