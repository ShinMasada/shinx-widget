[CmdletBinding()]
param([switch] $Unregister)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$executable = Join-Path $root 'bin\ShinxWidget.exe'
if (-not (Test-Path -LiteralPath $executable)) {
    throw 'Build Shinx Widget before configuring its browser connection.'
}

$command = if ($Unregister) { '--unregister-browser' } else { '--register-browser' }
$process = Start-Process -FilePath $executable -ArgumentList $command -WindowStyle Hidden -Wait -PassThru
if ($process.ExitCode -ne 0) {
    throw 'Windows could not configure the browser connection. Open Focus rules in Shinx Settings to check its status.'
}

if ($Unregister) {
    $legacy = Join-Path $root 'bin\com.shinxwidget.focus.json'
    if (Test-Path -LiteralPath $legacy) { Remove-Item -LiteralPath $legacy }
    Write-Output 'Shinx Widget was disconnected from Chrome and Edge.'
} else {
    Write-Output 'Shinx Widget is registered for Chrome and Edge. Reload the Shinx extension or click its toolbar icon.'
}
