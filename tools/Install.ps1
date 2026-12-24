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
$from = Join-Path $PSScriptRoot 'WINMM.dll'
$to = Join-Path $GameDir 'WINMM.dll'
if (!(Test-Path -LiteralPath $from -PathType Leaf)) {throw 'Extract the full ZIP before installing.'}
if (Test-Path -LiteralPath $to) {
    if ((Get-FileHash -LiteralPath $from).Hash -eq (Get-FileHash -LiteralPath $to).Hash) { 'Already installed.';return }
    throw 'Another WINMM.dll already exists. Nothing was changed.'
}
if (Get-Process dirttown -ErrorAction SilentlyContinue) {throw 'Close Dirt Town first.'}
[IO.File]::Copy($from,$to,$false)
if ((Get-FileHash -LiteralPath $from).Hash -ne (Get-FileHash -LiteralPath $to).Hash) {throw 'The copied file does not match.'}
'Installed. Start the game and open DirtRadio.exe from the extracted folder.'
