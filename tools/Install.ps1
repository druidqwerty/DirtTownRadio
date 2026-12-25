# Windows PowerShell 5.1+ / PowerShell 7. The game must be closed.
param([string]$GameDir)
$ErrorActionPreference = 'Stop'
if (Get-Process dirttown -ErrorAction SilentlyContinue) { throw 'Close Dirt Town and try again.' }
if (!$GameDir) {
    $steam = (Get-ItemProperty 'HKCU:\Software\Valve\Steam' -ErrorAction SilentlyContinue).SteamPath
    if ($steam) { $GameDir = Join-Path $steam 'steamapps\common\Dirt Town' }
    if (!$GameDir -or !(Test-Path -LiteralPath (Join-Path $GameDir 'dirttown.exe'))) { $GameDir = Read-Host 'Full path to the Dirt Town game folder' }
}
$GameDir = (Resolve-Path -LiteralPath $GameDir.Trim('"')).Path
$exe = Join-Path $GameDir 'dirttown.exe'
if ((Get-FileHash -Algorithm SHA256 -LiteralPath $exe).Hash -ne 'D89A27086E3216095316DE691B247A2F03C538CCD04F6EC7AAA48A646BDB8876') { throw 'Unsupported game version. Requires Dirt Town 0.2.0 staging4 / 778e4f870e24.' }
if ($env:SystemRoot -ine 'C:\Windows') {throw 'Unsupported Windows directory.'}
$dllFrom = Join-Path $PSScriptRoot 'WINMM.dll'
$dllTo = Join-Path $GameDir 'WINMM.dll'
$playerFrom = Join-Path $PSScriptRoot 'DirtRadio.exe'
$playerTo = Join-Path $GameDir 'DirtRadio.exe'
if (!(Test-Path -LiteralPath $dllFrom -PathType Leaf) -or !(Test-Path -LiteralPath $playerFrom -PathType Leaf)) { throw 'Extract the full ZIP before installing.' }
$dllHash = (Get-FileHash -Algorithm SHA256 -LiteralPath $dllFrom).Hash
$playerHash = (Get-FileHash -Algorithm SHA256 -LiteralPath $playerFrom).Hash
$copyDll = $true
if (Test-Path -LiteralPath $dllTo) {
    if ((Get-FileHash -Algorithm SHA256 -LiteralPath $dllTo).Hash -eq $dllHash) { $copyDll = $false }
    else { throw 'Another WINMM.dll already exists. Nothing was changed.' }
}
$copyPlayer = $true
if (Test-Path -LiteralPath $playerTo) {
    if ((Get-FileHash -Algorithm SHA256 -LiteralPath $playerTo).Hash -eq $playerHash) { $copyPlayer = $false }
    else { throw 'Another DirtRadio.exe already exists in the game folder. Remove the old version first. Nothing was changed.' }
}
if (!$copyDll -and !$copyPlayer) { 'Already installed.'; return }
if (Get-Process dirttown -ErrorAction SilentlyContinue) { throw 'Close Dirt Town first.' }
if ($copyDll) { [IO.File]::Copy($dllFrom,$dllTo,$false) }
if ($copyPlayer) { [IO.File]::Copy($playerFrom,$playerTo,$false) }
if ((Get-FileHash -Algorithm SHA256 -LiteralPath $dllTo).Hash -ne $dllHash) { throw 'The copied WINMM.dll does not match.' }
if ((Get-FileHash -Algorithm SHA256 -LiteralPath $playerTo).Hash -ne $playerHash) { throw 'The copied DirtRadio.exe does not match.' }
'Installed. Start Dirt Town - DirtRadio.exe launches automatically.'
