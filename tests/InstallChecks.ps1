# Windows PowerShell 5.1+ / PowerShell 7. Only work on private temporary copies.
param([Parameter(Mandatory)][string]$ZipPath, [string]$GameExe)
$ErrorActionPreference = 'Stop'
$root = Join-Path ([IO.Path]::GetTempPath()) ('Radio-Install-' + [guid]::NewGuid().ToString('N'))
$base = (New-Item -ItemType Directory -Path $root).FullName
$package = Join-Path $base 'unpacked'
$testGame = Join-Path $base 'Dirt Town [test]'
$count = 0
function Confirm([bool]$ok,[string]$why) {
    if (!$ok) { throw $why }
    $script:count++
}
function Refuses([scriptblock]$Action,[string]$Expected) {
    try { & $Action | Out-Null } catch {
        if ($_.Exception.Message -notlike $Expected) { throw }
        $script:count++
        return
    }
    throw "Did not refuse: $Expected"
}
function Hash([string]$Path) { (Get-FileHash -Algorithm SHA256 -LiteralPath $Path).Hash }
try {
    # Run only the checked-in script, after checking the ZIP has the same script and a flat allowlist.
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $expected = @('WINMM.dll','DirtRadio.exe','Install.ps1','README.md','LICENSE','WebView2.NOTICE.txt',
        'WebView2.LICENSE.txt','MinHook.LICENSE.txt','RadioFiles.sha256')
    $zip = [IO.Compression.ZipFile]::OpenRead((Resolve-Path -LiteralPath $ZipPath).Path)
    try {
        $names = @($zip.Entries | ForEach-Object FullName)
        Confirm ($names.Count -eq $expected.Count -and !(Compare-Object $expected $names -CaseSensitive)) 'ZIP member mismatch'
        Confirm (($zip.Entries | Measure-Object -Property Length -Sum).Sum -lt 64MB) 'Unexpected ZIP size'
    } finally { $zip.Dispose() }
    [IO.Compression.ZipFile]::ExtractToDirectory((Resolve-Path -LiteralPath $ZipPath).Path,$package)
    $install = Join-Path $package 'Install.ps1'
    Confirm ((Hash $install) -eq (Hash (Join-Path $PSScriptRoot '..\tools\Install.ps1'))) 'Installer drift'
    Confirm ((& $install -VerifyOnly) -like 'Verified Radio *') 'Offline check failed'
    foreach ($file in 'WINMM.dll','DirtRadio.exe','RadioFiles.sha256') {
        $broken = Join-Path $base ('broken-' + $file)
        Copy-Item -LiteralPath $package -Destination $broken -Recurse
        $target = Join-Path $broken $file
        # A version marker alone is not a valid integrity check.
        [IO.File]::AppendAllText($target, 'X')
        Refuses { & (Join-Path $broken 'Install.ps1') -VerifyOnly } '*checksum mismatch*'
    }
    $incomplete = (New-Item -ItemType Directory -Path (Join-Path $base 'incomplete')).FullName
    Copy-Item -LiteralPath $install,(Join-Path $package 'DirtRadio.exe') -Destination $incomplete
    Refuses { & (Join-Path $incomplete 'Install.ps1') -VerifyOnly } '*full ZIP*'
    if ($GameExe) {
        if (Get-Process -Name dirttown,DirtRadio -ErrorAction SilentlyContinue) { throw 'Close Dirt Town and DirtRadio before local staging tests.' }
        $null = [IO.Directory]::CreateDirectory($testGame)
        $exe = Join-Path $testGame 'dirttown.exe'
        $dll = Join-Path $testGame 'WINMM.dll'
        $player = Join-Path $testGame 'DirtRadio.exe'
        [IO.File]::WriteAllText($exe,'wrong build')
        Refuses { & $install -GameDir $testGame } 'Unsupported game version*'
        Confirm (!(Test-Path -LiteralPath $dll) -and !(Test-Path -LiteralPath $player)) 'Wrong game partially installed'
        [IO.File]::Copy((Resolve-Path -LiteralPath $GameExe).Path,$exe,$true)
        foreach ($conflict in 'WINMM.dll','DirtRadio.exe') {
            $blocked = (New-Item -ItemType Directory -Path (Join-Path $base ('conflict-' + $conflict))).FullName
            [IO.File]::Copy($exe,(Join-Path $blocked 'dirttown.exe'))
            $foreign = Join-Path $blocked $conflict
            [IO.File]::WriteAllText($foreign,'another application')
            Refuses { & $install -GameDir $blocked } "Another $conflict*"
            Confirm ([IO.File]::ReadAllText($foreign) -eq 'another application' -and [IO.Directory]::GetFiles($blocked).Length -eq 2) 'Touched unrelated files'
        }
        # Simulate a competing installer claiming the loader path after our player was moved.
        # The injected side effect is scoped to this temporary game copy only.
        $race = (New-Item -ItemType Directory -Path (Join-Path $base 'late-conflict')).FullName
        [IO.File]::Copy($exe,(Join-Path $race 'dirttown.exe'))
        $lateDll = Join-Path $race 'WINMM.dll'
        $latePlayer = Join-Path $race 'DirtRadio.exe'
        & {
            function Get-FileHash([string]$LiteralPath,[string]$Algorithm) {
                $result = Microsoft.PowerShell.Utility\Get-FileHash -LiteralPath $LiteralPath -Algorithm $Algorithm
                if ($LiteralPath -eq $latePlayer -and ![IO.File]::Exists($lateDll)) {
                    [IO.File]::WriteAllText($lateDll,'late arrival')
                }
                $result
            }
            Refuses { & $install -GameDir $race } '*'
        }
        Confirm ([IO.File]::ReadAllText($lateDll) -eq 'late arrival' -and ![IO.File]::Exists($latePlayer) -and
            [IO.Directory]::GetFiles($race).Length -eq 2) 'Failed to roll back our player or touched a concurrent DLL'
        Confirm ((& $install -GameDir ($testGame + '\')) -like 'Installed.*') 'Clean install'
        Confirm ((& $install -GameDir $testGame) -eq 'Already installed.') 'Idempotent install'
        Confirm ((Hash $dll) -eq (Hash (Join-Path $package 'WINMM.dll')) -and (Hash $player) -eq (Hash (Join-Path $package 'DirtRadio.exe'))) 'Wrong installed pair'
        Confirm ([IO.Directory]::GetFiles($testGame).Length -eq 3) 'Unexpected extra files'
    }
    "PASS: $count installer and package checks; local game copy: $([bool]$GameExe)"
} finally {
    $actual = Get-Item -Force -LiteralPath $base
    if ($actual.FullName -ne $root -or $actual.Name -notmatch '^Radio-Install-[a-f0-9]{32}$' -or
        ($actual.Attributes -band [IO.FileAttributes]::ReparsePoint)) { throw 'Unexpected test folder; refusing cleanup' }
    Remove-Item -Force -Recurse -LiteralPath $actual.FullName
}
