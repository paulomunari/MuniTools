# Compila o MuniTools e gera:
#   dist\portable\MuniTools.exe        -> versão portátil (não precisa instalar nada, nem o .NET)
#   dist\MuniTools-Setup-<versão>.exe  -> instalador/desinstalador com o visual do programa
# Uso:  .\build.ps1   (usa a <Version> do MuniTools.csproj)   ou   .\build.ps1 -Version 1.2.0
param([string]$Version = "")
if (-not $Version) { $Version = ([xml](Get-Content "$PSScriptRoot\MuniToolsWpf\MuniTools.csproj")).Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1 }
$ErrorActionPreference = "Stop"
$root = $PSScriptRoot
Set-Location $root

Write-Host "==> Compilando MuniTools $Version (autocontido, arquivo único)..." -ForegroundColor Cyan
dotnet publish "$root\MuniToolsWpf\MuniTools.csproj" -c Release -r win-x64 --self-contained true `
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true `
  -p:Version=$Version -o "$root\dist\portable"
if ($LASTEXITCODE -ne 0) { throw "Falha ao compilar." }
Get-ChildItem "$root\dist\portable" -Exclude MuniTools.exe | Remove-Item -Recurse -Force
$size = [math]::Round((Get-Item "$root\dist\portable\MuniTools.exe").Length / 1MB, 1)
Write-Host "    Portátil: dist\portable\MuniTools.exe ($size MB)" -ForegroundColor Green

Copy-Item "$root\dist\portable\MuniTools.exe" "$root\dist\MuniTools-Setup-$Version.exe" -Force
Write-Host "    Instalador: dist\MuniTools-Setup-$Version.exe" -ForegroundColor Green
Write-Host "    (é o mesmo programa: com 'Setup' no nome ele abre o instalador; instalado, vira o MuniTools e se desinstala por Aplicativos do Windows)"
