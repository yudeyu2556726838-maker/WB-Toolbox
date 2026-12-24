param([Parameter(Mandatory)][string]$OutputDirectory)

# Both the executable and WPF regression harness compile exactly the project sources and resources.
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$framework = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"
$wpfFramework = Join-Path $framework 'WPF'
[xml]$project = Get-Content -LiteralPath (Join-Path $root 'WBToolbox.Native.csproj') -Raw -Encoding UTF8
foreach ($item in $project.GetElementsByTagName('Compile')) {
    Join-Path $root $item.Include
}
foreach ($item in $project.GetElementsByTagName('EmbeddedResource')) {
    "/resource:$(Join-Path $root $item.Include),$($item.LogicalName)"
}

@(
    '/reference:System.dll'
    '/reference:System.Core.dll'
    '/reference:System.Drawing.dll'
    '/reference:System.Windows.Forms.dll'
    '/reference:System.IO.Compression.dll'
    "/reference:$(Join-Path $outputDirectory 'Microsoft.Web.WebView2.Core.dll')"
    "/reference:$(Join-Path $outputDirectory 'Microsoft.Web.WebView2.Wpf.dll')"
    "/reference:$(Join-Path $framework 'System.Net.Http.dll')"
    "/reference:$(Join-Path $framework 'System.Web.Extensions.dll')"
    "/reference:$(Join-Path $framework 'System.Xml.dll')"
    "/reference:$(Join-Path $framework 'System.Xaml.dll')"
    "/reference:$(Join-Path $wpfFramework 'WindowsBase.dll')"
    "/reference:$(Join-Path $wpfFramework 'PresentationCore.dll')"
    "/reference:$(Join-Path $wpfFramework 'PresentationFramework.dll')"
)
