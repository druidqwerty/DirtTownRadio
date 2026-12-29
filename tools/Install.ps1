# Windows PowerShell 5.1+ / PowerShell 7. The game must be closed.
param([string]$GameDir, [switch]$VerifyOnly)
$ErrorActionPreference = 'Stop'
function Assert-Closed {
    if (Get-Process -Name dirttown,DirtRadio -ErrorAction SilentlyContinue) { throw 'Close Dirt Town and DirtRadio first.' }
}
$dllFrom = Join-Path $PSScriptRoot 'WINMM.dll'
$playerFrom = Join-Path $PSScriptRoot 'DirtRadio.exe'
$checksums = Join-Path $PSScriptRoot 'RadioFiles.sha256'
if (!(Test-Path -LiteralPath $dllFrom -PathType Leaf) -or !(Test-Path -LiteralPath $playerFrom -PathType Leaf)) { throw 'Extract the full ZIP before installing.' }
# Refuse a mixture of previews before copying either part. This is a consistency check,
# not authentication: verify the downloaded archive against the release SHA256SUMS.txt.
$version = ([string](Get-Item -LiteralPath $playerFrom).VersionInfo.ProductVersion).Split('+')[0]
if ($version -cne '0.5.0-preview.1' -or (Get-Item -LiteralPath $dllFrom).Length -gt 8MB -or
    ![Text.Encoding]::ASCII.GetString([IO.File]::ReadAllBytes($dllFrom)).Contains("WINMM v$version boot")) {
    throw 'Mismatched Radio files. Extract this release to a new folder. Nothing was changed.'
}
$dllHash = (Get-FileHash -Algorithm SHA256 -LiteralPath $dllFrom).Hash
$playerHash = (Get-FileHash -Algorithm SHA256 -LiteralPath $playerFrom).Hash
if (!(Test-Path -LiteralPath $checksums -PathType Leaf) -or (Get-Item -LiteralPath $checksums).Length -gt 512) {
    throw 'Missing or invalid RadioFiles.sha256. Extract the complete release.'
}
$lines = [IO.File]::ReadAllLines($checksums)
if ($lines.Length -ne 2 -or $lines[0] -cne "$dllHash  WINMM.dll" -or $lines[1] -cne "$playerHash  DirtRadio.exe") {
    throw 'Radio checksum mismatch. Do not install this copy. Nothing was changed.'
}
if ($VerifyOnly) { "Verified Radio $version (both hashes)."; return }
Assert-Closed
if (!$GameDir) {
    $steam = (Get-ItemProperty 'HKCU:\Software\Valve\Steam' -ErrorAction SilentlyContinue).SteamPath
    if ($steam) { $GameDir = Join-Path $steam 'steamapps\common\Dirt Town' }
    if (!$GameDir -or !(Test-Path -LiteralPath (Join-Path $GameDir 'dirttown.exe'))) { $GameDir = Read-Host 'Full path to the Dirt Town game folder' }
}
$folder = Get-Item -LiteralPath $GameDir.Trim('"') -ErrorAction Stop
if ($folder -isnot [IO.DirectoryInfo] -or !$folder.Parent) { throw 'Select the game directory.' }
$GameDir = $folder.FullName.TrimEnd('\')
$exe = Join-Path $GameDir 'dirttown.exe'
if ((Get-FileHash -Algorithm SHA256 -LiteralPath $exe).Hash -ne 'E657244CD510D797DBB0F9DCE853051FDBB509ECB1F228BE1060A4D8A7B14DCC') { throw 'Unsupported game version. Requires Dirt Town 0.2.0 staging5 / d92831bb5c11.' }
if ($env:SystemRoot -ine 'C:\Windows') {throw 'Unsupported Windows directory.'}
$dllTo = Join-Path $GameDir 'WINMM.dll'
$playerTo = Join-Path $GameDir 'DirtRadio.exe'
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
# Stage and hash before committing. Move without replacement; expose the loader last.
$staged = @{}
$installed = @{}
function Remove-OwnedCopy([string]$Path,[string]$Hash) {
    try {
        if (!(Test-Path -LiteralPath $Path -PathType Leaf)) { return }
        $file = Get-Item -Force -LiteralPath $Path
        if ($file.DirectoryName -ine $GameDir -or $file.FullName -ine $Path -or
            ($file.Attributes -band [IO.FileAttributes]::ReparsePoint) -or
            (Get-FileHash -LiteralPath $file.FullName -Algorithm SHA256).Hash -ne $Hash) {
            Write-Warning "Unrecognized file left untouched: $Path"; return
        }
        [IO.File]::Delete($file.FullName)
    } catch { Write-Warning "Could not clean up $Path" }
}
$pair = @(
    @{Source=$playerFrom; Destination=$playerTo; Hash=$playerHash; Needed=$copyPlayer},
    @{Source=$dllFrom; Destination=$dllTo; Hash=$dllHash; Needed=$copyDll}
)
try {
    foreach ($part in $pair) {
        if (!$part.Needed) { continue }
        $tmp = Join-Path $GameDir ('DirtRadio-' + [guid]::NewGuid().ToString('N') + '.tmp')
        [IO.File]::Copy($part.Source,$tmp,$false)
        $staged[$tmp] = $part.Hash
        if ((Get-FileHash -LiteralPath $tmp -Algorithm SHA256).Hash -ne $part.Hash) { throw 'Staged file mismatch.' }
        $part.TempPath = $tmp
    }
    Assert-Closed
    foreach ($part in $pair) {
        if ($part.Needed) {
            [IO.File]::Move($part.TempPath,$part.Destination)
            $installed[$part.Destination] = $part.Hash
            $staged.Remove($part.TempPath)
        }
        if ((Get-FileHash -LiteralPath $part.Destination -Algorithm SHA256).Hash -ne $part.Hash) { throw 'Installed file mismatch.' }
    }
} catch {
    # Roll back only our own newly installed copies. Move to an unpredictable name first;
    # recheck the moved file rather than deleting a public destination by name.
    foreach ($path in $installed.Keys) {
        try {
            $candidate = Get-Item -Force -LiteralPath $path
            if ($candidate.DirectoryName -ine $GameDir -or $candidate.FullName -ine $path -or
                ($candidate.Attributes -band [IO.FileAttributes]::ReparsePoint) -or
                (Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash -ne $installed[$path]) {
                Write-Warning "Changed file left in place: $path"; continue
            }
            $undo = Join-Path $GameDir ('DirtRadio-' + [guid]::NewGuid().ToString('N') + '.tmp')
            [IO.File]::Move($path,$undo)
            if ((Get-FileHash -LiteralPath $undo -Algorithm SHA256).Hash -eq $installed[$path]) {
                $staged[$undo] = $installed[$path]
            } else {
                Write-Warning "Restoring concurrently modified file from $undo"
                [IO.File]::Move($undo,$path)
            }
        } catch { Write-Warning "Check $path before starting Dirt Town." }
    }
    throw
} finally {
    foreach ($path in $staged.Keys) { Remove-OwnedCopy $path $staged[$path] }
}
'Installed. Start Dirt Town - DirtRadio.exe launches automatically.'
