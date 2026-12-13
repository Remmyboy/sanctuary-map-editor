# Build SanctuaryMapEditor.exe headlessly and print compile errors.
#   powershell -File Tools~/build.ps1 [-Out Build]
param([string]$Out = "Build", [string]$Unity = "C:\Program Files\Unity\Hub\Editor\6000.3.28f1\Editor\Unity.exe")
$root = Split-Path $PSScriptRoot -Parent
$log = Join-Path $env:TEMP "sanctuary-map-editor-build.log"
$outPath = if ([IO.Path]::IsPathRooted($Out)) { $Out } else { Join-Path $root $Out }
$p = Start-Process -FilePath $Unity -ArgumentList '-batchmode','-quit','-projectPath',"`"$root`"",'-executeMethod','SanctuaryBuild.Build','-buildPath',"`"$outPath`"",'-logFile',"`"$log`"" -Wait -PassThru
$errors = Select-String -Path $log -Pattern 'error CS\d+' | ForEach-Object { $_.Line.Trim() } | Sort-Object -Unique
$errors | ForEach-Object { Write-Output $_ }
Select-String -Path $log -Pattern 'SanctuaryBuild: ' | Select-Object -Last 1 | ForEach-Object { Write-Output $_.Line.Trim() }
Write-Output "unity exit $($p.ExitCode); $($errors.Count) compile error(s); log $log"
if ($p.ExitCode -ne 0) { exit $p.ExitCode }
# The map generator also ships as a .NET tool next to the editor, which runs
# it several times faster than Unity's Mono runtime (self-contained, trimmed).
$gen = Join-Path $outPath 'SanMapGen'
if (Test-Path $gen) { Remove-Item -Recurse -Force $gen }
& dotnet publish (Join-Path $root 'Tools~/SanMapGen') -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:EnableCompressionInSingleFile=true -p:PublishTrimmed=true -p:TrimMode=partial -p:DebugType=none -o $gen --nologo -v quiet | Out-Null
if ($LASTEXITCODE -ne 0 -or -not (Test-Path (Join-Path $gen 'SanMapGen.exe'))) { Write-Output "SanMapGen publish failed"; exit 1 }
Write-Output "SanMapGen -> $gen"
exit 0
