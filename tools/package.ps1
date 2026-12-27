param([string]$Tag='v0.4.0-preview.1', [switch]$UseReleased031Adapter)
$ErrorActionPreference='Stop'
if ($Tag -notmatch '^v[0-9]+\.[0-9]+\.[0-9]+-preview\.[0-9]+$') { throw 'Expected preview tag' }
$files=[ordered]@{'WINMM.dll'='build/Release/WINMM.dll'; 'DirtRadio.exe'='build/player/DirtRadio.exe'; 'Install.ps1'='tools/Install.ps1'; 'README.md'='README.md'; 'LICENSE'='LICENSE'; 'MinHook.LICENSE.txt'='third_party/minhook/LICENSE.txt'; 'WebView2.LICENSE.txt'='third_party/WebView2.LICENSE.txt'; 'WebView2.NOTICE.txt'='third_party/WebView2.NOTICE.txt'}
if ($UseReleased031Adapter) {
  # Local player-only preview: keep the exact previously verified binary when native sources are unchanged.
  $adapter = '.lab/published5/WINMM.dll'
  if ((Get-FileHash -LiteralPath $adapter -Algorithm SHA256).Hash -ne '0B3E23B2606B28578B555B0693E2D28163441C082ACF3E66D49D4DC610FE6995') { throw 'Expected the released 0.3.1 adapter.' }
  git diff --quiet v0.3.1-preview.1 -- native CMakeLists.txt third_party/minhook
  if ($LASTEXITCODE -ne 0) { throw 'Native sources differ from the released adapter.' }
  $files['WINMM.dll']=$adapter
}
$pkg="DirtTownRadio-$Tag-win64.zip"
New-Item -ItemType Directory -Force dist | Out-Null
$out=Join-Path (Resolve-Path dist) $pkg
$stream=[IO.File]::Open($out,[IO.FileMode]::Create)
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
  foreach($row in $check.Entries){
    if (!$files.Contains($row.Name) -or $row.FullName -ne $row.Name){throw 'Unexpected ZIP member'}
    $data=$row.Open();try{$h=(Get-FileHash -InputStream $data).Hash}finally{$data.Dispose()}
    if($h -ne (Get-FileHash $files[$row.Name]).Hash){throw 'ZIP content mismatch'}
  }
} finally {$check.Dispose()}
$lines=foreach($file in @($out,$files['WINMM.dll'],$files['DirtRadio.exe'])) { '{0}  {1}' -f (Get-FileHash $file).Hash,(Split-Path $file -Leaf) }
$lines | Set-Content -Encoding utf8NoBOM dist/SHA256SUMS.txt
$lines
