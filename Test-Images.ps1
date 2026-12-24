$ErrorActionPreference = 'Stop'
$framework = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"
$compiler = Join-Path $framework 'csc.exe'
$output = Join-Path $PSScriptRoot 'dist\WBToolbox.ImageTests.exe'
New-Item -ItemType Directory -Path (Split-Path -Parent $output) -Force | Out-Null

& $compiler /nologo /target:exe /platform:anycpu /optimize+ "/out:$output" `
    '/reference:System.Drawing.dll' `
    "/reference:$(Join-Path $framework 'System.IO.Compression.dll')" `
    (Join-Path $PSScriptRoot 'Services\ImageProcessor.cs') `
    (Join-Path $PSScriptRoot 'Services\ImageExporter.cs') `
    (Join-Path $PSScriptRoot 'Tests\ImageTests.cs')
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
& $output
exit $LASTEXITCODE
