# Build the editor and zip what a user needs to run it.
#   powershell -File Tools~/package.ps1 [-Version v0.1] [-NoBuild] [-From Build]
# -From packages another build folder (e.g. while Build\ is open).
# Writes release\SanctuaryMapEditor-<version>-win64.zip: the exe, Unity's
# runtime files, the data folder, LICENSE.md and a short README.txt. Test
# screenshots and other files left in Build\ are not included. Publishing
# (a GitHub release) is a separate, deliberate step.
param([string]$Version = "v0.3.17", [switch]$NoBuild, [string]$From = "Build")
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$build = if ([IO.Path]::IsPathRooted($From)) { $From } else { Join-Path $root $From }
if (-not $NoBuild) {
	& (Join-Path $PSScriptRoot 'build.ps1') -Out $build | Write-Output
	if ($LASTEXITCODE -ne 0) { throw "build failed" }
}
$keep = @('SanctuaryMapEditor.exe', 'UnityPlayer.dll', 'UnityCrashHandler64.exe', 'SanctuaryMapEditor_Data', 'SanMapGen', 'MonoBleedingEdge', 'D3D12')
foreach ($k in $keep[0..4]) { if (-not (Test-Path (Join-Path $build $k))) { throw "missing from Build: $k" } }

$out = Join-Path $root 'release'
New-Item -ItemType Directory -Force $out | Out-Null
$zip = Join-Path $out "SanctuaryMapEditor-$Version-win64.zip"
if (Test-Path $zip) { Remove-Item $zip }

$stage = Join-Path ([IO.Path]::GetTempPath()) ("sme-package-" + [Guid]::NewGuid().ToString('N'))
$dir = Join-Path $stage "SanctuaryMapEditor-$Version"
New-Item -ItemType Directory -Force $dir | Out-Null
foreach ($k in $keep) {
	$src = Join-Path $build $k
	if (Test-Path $src) { Copy-Item $src -Destination $dir -Recurse }
}
Copy-Item (Join-Path $root 'LICENSE.md') $dir
Copy-Item (Join-Path $root 'docs/user-guide.md') (Join-Path $dir 'User Guide.md')
# the interactive guide: open 'User Guide\index.html' in a browser
if (Test-Path (Join-Path $root 'docs/guide/index.html')) { Copy-Item (Join-Path $root 'docs/guide') (Join-Path $dir 'User Guide') -Recurse }
@"
Sanctuary Map Editor $Version
=============================

UNOFFICIAL: a personal project, not affiliated with or endorsed by the
developers or publishers of Sanctuary: Shattered Sun.

A map editor for Sanctuary: Shattered Sun. Extract the whole zip first
(right-click, Extract All), then run SanctuaryMapEditor.exe from the
extracted folder. Run straight from inside the zip, it stops with
"UnityPlayer.dll was not found".

- It finds the game through Steam. If it doesn't, set the install folder
  in Edit > Preferences.
- File > Open takes a map's .sanmap (the game's Maps folder is
  Sanctuary_Data\Maps). File > Save writes it back; before overwriting, the
  files it rewrites are copied to %LOCALAPPDATA%\SanctuaryMapEditor\Backups.
- File > New Map makes a blank map; File > Save As copies the map to a new
  folder in Maps.
- Restart the game after saving a map: it reads maps at start.
- Generate (in the menu bar, on the start screen too) makes a new map from
  a seed: 256 to 4096 m, 2 to 16 players, teams or free for all. Keep in
  Maps saves the one you like into the game's Maps folder.

- From this version on, the editor updates itself: when a new version is
  out, a card in the corner offers to update it for you.

The full guide is in User Guide.md (any text editor opens it).

Edits terrain, texture layers (click a layer's texture to pick another),
water, spawns and alloy spots, the playable area, and props (the Props
icon on the left rail), plus lighting, tint and decals from the top bar.
Generate makes whole maps from a seed.

Based on the FA Forever Map Editor by ozonex and contributors (MIT);
see LICENSE.md. Source and notes:
https://github.com/Remmyboy/sanctuary-map-editor
"@ | Set-Content -Encoding utf8 (Join-Path $dir 'README.txt')

# Entries written one by one with forward slashes: Windows PowerShell's
# ZipFile.CreateFromDirectory writes backslashes, which other unzippers
# turn into odd file names.
Add-Type -AssemblyName System.IO.Compression, System.IO.Compression.FileSystem
$fs = [IO.File]::Open($zip, 'CreateNew')
$archive = New-Object IO.Compression.ZipArchive($fs, [IO.Compression.ZipArchiveMode]::Create)
foreach ($f in Get-ChildItem $stage -Recurse -File) {
	$name = $f.FullName.Substring($stage.Length + 1).Replace('\', '/')
	[void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive, $f.FullName, $name, [IO.Compression.CompressionLevel]::Optimal)
}
$archive.Dispose()
$fs.Dispose()
Remove-Item $stage -Recurse -Force
$mb = [Math]::Round((Get-Item $zip).Length / 1MB, 1)
Write-Output "packaged $zip ($mb MB)"
