param([string]$Tag='v0.5.0-preview.1')
$ErrorActionPreference='Stop'
if ($Tag -cnotmatch '\Av[0-9]+\.[0-9]+\.[0-9]+-preview\.[0-9]+\z') { throw 'Expected preview tag' }
if ((Get-Location).Path -ne (Resolve-Path -LiteralPath "$PSScriptRoot/..").Path) { throw 'Package from the repository root.' }
Add-Type -AssemblyName System.IO.Compression
Add-Type -AssemblyName System.IO.Compression.FileSystem
$utf8 = [Text.UTF8Encoding]::new($false)
$files=[ordered]@{'WINMM.dll'='build/Release/WINMM.dll'; 'DirtRadio.exe'='build/player/DirtRadio.exe'; 'Install.ps1'='tools/Install.ps1'; 'README.md'='README.md'; 'LICENSE'='LICENSE'; 'MinHook.LICENSE.txt'='third_party/minhook/LICENSE.txt'; 'WebView2.LICENSE.txt'='third_party/WebView2.LICENSE.txt'; 'WebView2.NOTICE.txt'='third_party/WebView2.NOTICE.txt'}
# Reject stale build directories before creating or truncating any release file.
$version = $Tag.Substring(1)
$playerVersion = (Get-Item -LiteralPath $files['DirtRadio.exe']).VersionInfo.ProductVersion
if (!$playerVersion -or $playerVersion.Split('+')[0] -cne $version) {
  throw "Player version mismatch: expected $version, found $playerVersion. Publish the remote again."
}
$adapter = [IO.File]::ReadAllBytes((Resolve-Path -LiteralPath $files['WINMM.dll']).Path)
$marker = 'WINMM v' + $version + ' boot'
if (![Text.Encoding]::ASCII.GetString($adapter).Contains($marker)) {
  throw "Adapter version mismatch: expected $marker. Rebuild WINMM.dll for this preview."
}
if (![IO.File]::ReadAllText((Resolve-Path -LiteralPath $files['Install.ps1']).Path).Contains("`$version -cne '$version'")) {
  throw 'Installer version mismatch; check the clean-install guard.'
}
$pairHashes = foreach ($name in 'WINMM.dll','DirtRadio.exe') {
  '{0}  {1}' -f (Get-FileHash -Algorithm SHA256 -LiteralPath $files[$name]).Hash,$name
}
$files['RadioFiles.sha256'] = Join-Path (Resolve-Path -LiteralPath build).Path 'RadioFiles.sha256'
[IO.File]::WriteAllLines($files['RadioFiles.sha256'],[string[]]$pairHashes,$utf8)
$pkg="DirtTownRadio-$Tag-win64.zip"
New-Item -ItemType Directory -Force dist | Out-Null
$dest=(Resolve-Path -LiteralPath dist).Path
$stage=Join-Path $dest ('.pack-' + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $stage | Out-Null
$out=Join-Path $stage $pkg
$stream=[IO.File]::Open($out,[IO.FileMode]::CreateNew)
try {
  $zip=[IO.Compression.ZipArchive]::new($stream,[IO.Compression.ZipArchiveMode]::Create)
  try {
    foreach($pair in $files.GetEnumerator()) {
      $entry=$zip.CreateEntry($pair.Key)
      $entry.LastWriteTime=[DateTimeOffset]::Parse('2026-12-25T00:00:00Z')
      $inputFile=[IO.File]::OpenRead((Resolve-Path $pair.Value).Path)
      try { $target=$entry.Open();try{$inputFile.CopyTo($target)}finally{$target.Dispose()} } finally {$inputFile.Dispose()}
    }
  } finally {$zip.Dispose()}
} finally {$stream.Dispose()}
$check=[IO.Compression.ZipFile]::OpenRead($out)
try {
  if($check.Entries.Count -ne $files.Count){throw 'Wrong file count'}
  $seen=@{}
  foreach($row in $check.Entries){
    if ($files.Keys -cnotcontains $row.Name -or $row.FullName -cne $row.Name -or $seen.ContainsKey($row.Name)){throw 'Unexpected ZIP member'}
    $data=$row.Open();try{$h=(Get-FileHash -Algorithm SHA256 -InputStream $data).Hash}finally{$data.Dispose()}
    if($h -ne (Get-FileHash -LiteralPath $files[$row.Name]).Hash){throw 'ZIP content mismatch'}
    $seen[$row.Name]=$h
  }
  if ($pairHashes[0] -cne ($seen['WINMM.dll'] + '  WINMM.dll') -or $pairHashes[1] -cne ($seen['DirtRadio.exe'] + '  DirtRadio.exe')) {
    throw 'Radio files changed while packaging.'
  }
} finally {$check.Dispose()}
$lines=@(('{0}  {1}' -f (Get-FileHash -LiteralPath $out).Hash,$pkg)) + $pairHashes
[IO.File]::WriteAllLines((Join-Path $stage 'SHA256SUMS.txt'),[string[]]$lines,$utf8)
# Never truncate the previous ZIP while building its replacement.
if ((Split-Path -Parent $stage) -ne $dest -or (Get-Item -LiteralPath $stage -Force).Attributes -band [IO.FileAttributes]::ReparsePoint) { throw 'Unexpected staging directory' }
foreach ($name in $pkg,'SHA256SUMS.txt') {
  $path=Join-Path $dest $name
  if ((Test-Path -LiteralPath $path) -and ((Get-Item -LiteralPath $path -Force).Attributes -band ([IO.FileAttributes]::ReparsePoint -bor [IO.FileAttributes]::Directory))) { throw 'Unexpected output path' }
}
foreach ($name in $pkg,'SHA256SUMS.txt') {
  Move-Item -LiteralPath (Join-Path $stage $name) -Destination (Join-Path $dest $name) -Force
}
[IO.Directory]::Delete($stage, $false)
$lines
