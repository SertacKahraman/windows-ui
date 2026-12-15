# HarmonyShell — Tek komutla arayüzü derle ve Windows HarmonyOS Alt Navbar'ı başlat
param(
    [switch]$Dev,
    [switch]$SkipUiBuild
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $MyInvocation.MyCommand.Path

if (-not $SkipUiBuild -and -not $Dev) {
    Write-Host "[1/2] React arayüzü derleniyor..." -ForegroundColor Cyan
    Push-Location (Join-Path $root "ui")
    npm run build
    if ($LASTEXITCODE -ne 0) { Pop-Location; exit $LASTEXITCODE }
    Pop-Location
}

Write-Host "[2/2] HarmonyShell (C# + WebView2) başlatılıyor..." -ForegroundColor Cyan
Write-Host "Acil kurtarma kısayolu (Windows görev çubuğunu geri getir): Ctrl + Alt + Shift + R" -ForegroundColor Yellow

Push-Location (Join-Path $root "shell\HarmonyShell")
if ($Dev) {
    dotnet run -- --dev
} else {
    dotnet run -c Release
}
Pop-Location
