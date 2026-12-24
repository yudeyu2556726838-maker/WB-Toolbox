$ErrorActionPreference = 'Stop'
$framework = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"
$compiler = Join-Path $framework 'csc.exe'
$output = Join-Path $PSScriptRoot 'dist\WBToolbox.RateTests.exe'
New-Item -ItemType Directory -Path (Split-Path -Parent $output) -Force | Out-Null

& $compiler /nologo /target:exe /platform:anycpu /optimize+ "/out:$output" `
    '/reference:System.Xml.dll' `
    "/reference:$(Join-Path $framework 'System.Net.Http.dll')" `
    (Join-Path $PSScriptRoot 'Core\CurrencyModels.cs') `
    (Join-Path $PSScriptRoot 'Services\ExchangeRateService.cs') `
    (Join-Path $PSScriptRoot 'Tests\RateTests.cs')
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
& $output
exit $LASTEXITCODE
