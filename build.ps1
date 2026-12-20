<#
.SYNOPSIS
  Compila Blinder y lo publica en .\dist\Blinder.exe

.EXAMPLE
  .\build.ps1          # compila
  .\build.ps1 -Run     # compila y lanza Blinder
#>
param(
    [ValidateSet('Release', 'Debug')]
    [string]$Configuration = 'Release',
    [switch]$Run
)

$ErrorActionPreference = 'Stop'
Set-Location -LiteralPath $PSScriptRoot

if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) {
    Write-Host "No se encontro 'dotnet'. Instala el SDK de .NET, por ejemplo:" -ForegroundColor Red
    Write-Host "  winget install Microsoft.DotNet.SDK.9"
    exit 1
}

# El framework de destino sale del propio proyecto (no se pasa por linea de comandos).
[xml]$proj = Get-Content -LiteralPath .\Blinder.csproj
$tfm = @($proj.Project.PropertyGroup.TargetFramework | Where-Object { $_ })[0]
$tfmMajor = [int](($tfm -replace '^net(\d+)\..*$', '$1'))
$sdkVersion = (& dotnet --version).Trim()
$sdkMajor = [int]($sdkVersion.Split('.')[0])
Write-Host "SDK $sdkVersion  ->  destino $tfm"
if ($sdkMajor -lt $tfmMajor) {
    Write-Host "El proyecto apunta a $tfm pero el SDK instalado es el $sdkVersion." -ForegroundColor Red
    Write-Host "Cambia TargetFramework en Blinder.csproj o instala el SDK $tfmMajor."
    exit 1
}

if (Get-Process -Name Blinder -ErrorAction SilentlyContinue) {
    Write-Host "Blinder se esta ejecutando. Cierralo desde el icono de la bandeja (Salir) y vuelve a lanzar este script." -ForegroundColor Yellow
    exit 1
}

# Si obj contiene una restauracion hecha para otro framework (p. ej. por el editor), se descarta.
$assets = Join-Path $PSScriptRoot 'obj\project.assets.json'
if ((Test-Path -LiteralPath $assets) -and -not (Select-String -LiteralPath $assets -SimpleMatch $tfm -Quiet)) {
    Write-Host "Eliminando una restauracion anterior hecha para otro framework (obj)..." -ForegroundColor Yellow
    Remove-Item -LiteralPath (Join-Path $PSScriptRoot 'obj') -Recurse -Force
}

dotnet publish .\Blinder.csproj -c $Configuration -r win-x64 --self-contained false -p:PublishSingleFile=true -o .\dist
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

Write-Host ""
Write-Host "Listo: $PSScriptRoot\dist\Blinder.exe" -ForegroundColor Green

if ($Run) {
    Start-Process -FilePath "$PSScriptRoot\dist\Blinder.exe"
}
