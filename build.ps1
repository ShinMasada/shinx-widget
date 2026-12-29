[CmdletBinding()]
param([string] $OutputDirectory)

$ErrorActionPreference = 'Stop'
$framework = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$compiler = Join-Path $framework 'csc.exe'
if (-not (Test-Path -LiteralPath $compiler)) {
    throw 'The 64-bit .NET Framework compiler was not found. Use Windows 10 or 11 with .NET Framework 4.8.'
}

if ([string]::IsNullOrWhiteSpace($OutputDirectory)) {
    $OutputDirectory = Join-Path $PSScriptRoot 'bin'
}
$output = [IO.Path]::GetFullPath($OutputDirectory)
New-Item -ItemType Directory -Path $output -Force | Out-Null
$executable = Join-Path $output 'ShinxWidget.exe'
$temporary = Join-Path $output ('ShinxWidget.' + [Guid]::NewGuid().ToString('N') + '.exe')
$response = "$temporary.rsp"
$manifest = Join-Path $PSScriptRoot 'src\app.manifest'
$settings = Join-Path $PSScriptRoot 'src\Settings.xaml'
$world = Join-Path $PSScriptRoot 'src\World.xaml'
$icon = Join-Path $PSScriptRoot 'assets\Shinx.ico'
$dlls = @(
    'System.Drawing.dll', 'System.Windows.Forms.dll', 'System.Xaml.dll',
    'System.Web.Extensions.dll', 'System.Xml.Linq.dll', 'WPF\WindowsBase.dll',
    'WPF\PresentationCore.dll', 'WPF\PresentationFramework.dll',
    'WPF\UIAutomationClient.dll', 'WPF\UIAutomationTypes.dll'
)
$references = $dlls | ForEach-Object { '/reference:' + (Join-Path $framework $_) }
$sources = Get-ChildItem -LiteralPath (Join-Path $PSScriptRoot 'src') -Filter '*.cs' |
    Select-Object -ExpandProperty FullName
$options = @('/nologo', '/target:winexe', '/platform:x64', '/optimize+', '/warnaserror+', '/codepage:65001',
    "/out:$temporary", "/win32manifest:$manifest", "/win32icon:$icon", "/resource:$settings,ShinxWidget.Settings.xaml",
    "/resource:$world,ShinxWidget.World.xaml",
    "/resource:$(Join-Path $PSScriptRoot 'phone/index.html'),ShinxWidget.Assets.Phone.html")
$assets = @('AnimData.xml', 'Idle-Anim.png', 'Walk-Anim.png', 'Attack-Anim.png',
    'Sit-Anim.png', 'Sleep-Anim.png', 'Eat-Anim.png', 'Pose-Anim.png', 'Awake-Art.png', 'Rest-Art.png', 'Sleep-Art.png', 'Settings-Portrait.png',
    'Shinx.ico', 'shinx.wav') | ForEach-Object {
        '/resource:' + (Join-Path $PSScriptRoot "assets\$_") + ",ShinxWidget.Assets.$_"
    }
$worldAssets = Join-Path $PSScriptRoot 'assets\world'
$assets += @(Get-ChildItem -LiteralPath $worldAssets -Recurse -File | ForEach-Object {
    $name = $_.FullName.Substring($worldAssets.Length + 1).Replace('\', '.')
    '/resource:' + $_.FullName + ',ShinxWidget.Assets.World.' + $name
})

try {
    $arguments = ($options + @($references) + $assets + @($sources)) | ForEach-Object { '"' + $_ + '"' }
    Set-Content -LiteralPath $response -Value $arguments -Encoding UTF8
    & $compiler "@$response"
    if ($LASTEXITCODE -ne 0) { throw 'Build failed.' }
    if (Test-Path -LiteralPath $executable) {
        [IO.File]::Replace($temporary, $executable, [System.Management.Automation.Language.NullString]::Value)
    } else {
        [IO.File]::Move($temporary, $executable)
    }
} finally {
    if (Test-Path -LiteralPath $temporary) { Remove-Item -LiteralPath $temporary }
    if (Test-Path -LiteralPath $response) { Remove-Item -LiteralPath $response }
}
Write-Output $executable
