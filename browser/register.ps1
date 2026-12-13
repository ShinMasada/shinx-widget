[CmdletBinding()]
param([switch] $Unregister)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$name = 'com.shinxwidget.focus'
$origin = 'chrome-extension://hdpimkpaokigjenhepcnhacofoaphfab/'
$hosts = @("HKCU:\Software\Google\Chrome\NativeMessagingHosts\$name",
           "HKCU:\Software\Microsoft\Edge\NativeMessagingHosts\$name")
$manifest = [IO.Path]::Combine($root, 'bin', "$name.json")

if ($Unregister) {
    foreach ($key in $hosts) {
        if ((Test-Path -LiteralPath $key) -and (Get-Item -LiteralPath $key).GetValue('') -eq $manifest) {
            Remove-Item -LiteralPath $key
        }
    }
    if (Test-Path -LiteralPath $manifest) { Remove-Item -LiteralPath $manifest }
    Write-Output 'Shinx Widget was disconnected from Chrome and Edge for this checkout.'
    return
}

$executable = [IO.Path]::Combine($root, 'bin', 'ShinxWidget.exe')
if (-not (Test-Path -LiteralPath $executable)) {
    throw 'Build Shinx Widget before registering its browser connection.'
}

$definition = @{
    name = $name
    description = 'Shinx Widget focus connection'
    path = $executable
    type = 'stdio'
    allowed_origins = @($origin)
} | ConvertTo-Json
[IO.File]::WriteAllText($manifest, $definition, [Text.UTF8Encoding]::new($false))

foreach ($key in $hosts) {
    New-Item -Path $key -Force | Out-Null
    Set-Item -LiteralPath $key -Value $manifest
}
Write-Output 'Shinx Widget is registered for Chrome and Edge. Reload the extension or click its toolbar icon.'
