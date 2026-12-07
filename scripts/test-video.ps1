param([int]$Frames = 180)
# Banco de latencia de la pantalla compartida en este equipo: compara la ruta anterior (GDI + JPEG por bloques)
# con la nueva (Desktop Duplication + H.264) etapa por etapa, con el monitor principal. No necesita red ni otro equipo.
# Uso: powershell -ExecutionPolicy Bypass -File scripts\test-video.ps1

$ErrorActionPreference = 'Stop'
$project = Split-Path -Parent $PSScriptRoot
& (Join-Path $PSScriptRoot 'build.ps1') -Release
$exe = Join-Path $project 'bin\Lazo.exe'
$report = Join-Path $env:TEMP 'lazo-video-bench.txt'
Remove-Item -LiteralPath $report -ErrorAction SilentlyContinue
# Lazo es una aplicación de ventana: se espera a que termine y se lee el informe que deja.
Start-Process -FilePath $exe -ArgumentList '--video-bench' -Wait -WindowStyle Hidden
if (!(Test-Path -LiteralPath $report)) { throw 'El banco no dejó informe.' }
Get-Content -LiteralPath $report -Encoding UTF8
Write-Host ''
Write-Host "Informe: $report"
