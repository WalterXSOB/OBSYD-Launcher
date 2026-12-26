# Prepara y sube OBSYD Launcher a GitHub.
# Antes: 1) instala Git (https://git-scm.com)  2) crea en github.com un repositorio PÚBLICO vacío llamado OBSYD-Launcher
# Uso: powershell -ExecutionPolicy Bypass -File .\subir_github.ps1
$ErrorActionPreference = "Stop"
Set-Location $PSScriptRoot
$user = (Read-Host "Tu usuario de GitHub").Trim()
if (-not $user) { throw "Falta el usuario" }

$utf8 = New-Object System.Text.UTF8Encoding($false)
foreach ($f in @("Services\Branding.cs","publicar.ps1","README.md","docs\index.html")) {
    $p = Join-Path $PSScriptRoot $f
    $t = [System.IO.File]::ReadAllText($p)
    [System.IO.File]::WriteAllText($p, $t.Replace("__USUARIO__", $user), $utf8)
}
Write-Host "Enlaces actualizados con tu usuario." -ForegroundColor Cyan

if (-not (Test-Path .git)) { git init -b main }
git add .
git commit -m "OBSYD Launcher"
git remote remove origin 2>$null
git remote add origin "https://github.com/$user/OBSYD-Launcher.git"
git push -u origin main

Write-Host ""
Write-Host "Código subido: https://github.com/$user/OBSYD-Launcher" -ForegroundColor Green
Write-Host "Falta: activar la página (Settings > Pages > Branch main, carpeta /docs) y crear la Release con el exe." -ForegroundColor Yellow
