[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
$framework = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$compiler = Join-Path $framework 'csc.exe'
if (-not (Test-Path -LiteralPath $compiler)) {
    throw 'The 64-bit .NET Framework compiler was not found. Use Windows 10 or 11 with .NET Framework 4.8.'
}

$output = Join-Path $PSScriptRoot 'bin'
New-Item -ItemType Directory -Path $output -Force | Out-Null
$executable = Join-Path $output 'ShinxWidget.exe'
$manifest = Join-Path $PSScriptRoot 'src\app.manifest'
$settings = Join-Path $PSScriptRoot 'src\Settings.xaml'
$dlls = @(
    'System.Drawing.dll', 'System.Windows.Forms.dll', 'System.Xaml.dll',
    'System.Web.Extensions.dll', 'System.Xml.Linq.dll', 'WPF\WindowsBase.dll',
    'WPF\PresentationCore.dll', 'WPF\PresentationFramework.dll'
)
$references = $dlls | ForEach-Object { '/reference:' + (Join-Path $framework $_) }
$sources = Get-ChildItem -LiteralPath (Join-Path $PSScriptRoot 'src') -Filter '*.cs' |
    Select-Object -ExpandProperty FullName
$options = @('/nologo', '/target:winexe', '/platform:x64', '/optimize+', '/warnaserror+',
    "/out:$executable", "/win32manifest:$manifest", "/resource:$settings,ShinxWidget.Settings.xaml")

& $compiler $options $references $sources
if ($LASTEXITCODE -ne 0) { throw 'Build failed.' }
Copy-Item -Path (Join-Path $PSScriptRoot 'assets') -Destination $output -Recurse -Force
Write-Output $executable
