# Genera el .exe y el update.json de una nueva versión.
# Uso: clic derecho -> "Ejecutar con PowerShell"   (o:  powershell -ExecutionPolicy Bypass -File .\publicar.ps1)
# Antes de ejecutarlo, sube el número de <Version> en MiLauncher.csproj (ej. 1.3.0 -> 1.4.0).
$ErrorActionPreference = "Stop"
Set-Location $PSScriptRoot

$csproj = Get-Content .\MiLauncher.csproj -Raw
$ver = [regex]::Match($csproj, '<Version>([^<]+)</Version>').Groups[1].Value
if (-not $ver) { throw "No se encontró <Version> en MiLauncher.csproj" }
Write-Host "Versión a publicar: $ver" -ForegroundColor Cyan

$notes = Read-Host "Novedades de esta versión (una línea)"
$defBase = "https://github.com/WalterXSOB/OBSYD-Launcher/releases/latest/download"
$base = (Read-Host "Dirección de descarga (Enter = $defBase)")
if ([string]::IsNullOrWhiteSpace($base)) { $base = $defBase }
$base = $base.TrimEnd('/')

dotnet publish -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true
if ($LASTEXITCODE -ne 0) { throw "Falló dotnet publish" }

$out = ".\bin\Release\net8.0-windows\win-x64\publish"
$dist = ".\dist"
New-Item -ItemType Directory -Force $dist | Out-Null
Copy-Item "$out\OBSYD-Launcher.exe" "$dist\OBSYD-Launcher.exe" -Force

$hash = (Get-FileHash "$dist\OBSYD-Launcher.exe" -Algorithm SHA256).Hash.ToLower()
$json = [ordered]@{
    version  = $ver
    url      = "$base/OBSYD-Launcher.exe"
    sha256   = $hash
    notes    = $notes
    required = $false
} | ConvertTo-Json
[System.IO.File]::WriteAllText((Join-Path (Resolve-Path $dist) "update.json"), $json, (New-Object System.Text.UTF8Encoding($false)))

Write-Host ""
Write-Host "Listo. Sube estos 2 archivos de la carpeta 'dist':" -ForegroundColor Green
Write-Host "  - OBSYD-Launcher.exe"
Write-Host "  - update.json"
Write-Host "Sube ambos a una nueva Release de GitHub (etiqueta v$ver)." -ForegroundColor Yellow
explorer.exe (Resolve-Path $dist)
