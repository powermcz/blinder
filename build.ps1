<#
.SYNOPSIS
  Builds Blinder and publishes it to .\dist\Blinder.exe

.EXAMPLE
  .\build.ps1          # build
  .\build.ps1 -Run     # build and launch Blinder
#>
param(
    [ValidateSet('Release', 'Debug')]
    [string]$Configuration = 'Release',
    [switch]$Run
)

$ErrorActionPreference = 'Stop'
Set-Location -LiteralPath $PSScriptRoot

if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) {
    Write-Host "'dotnet' was not found. Install the .NET SDK, for example:" -ForegroundColor Red
    Write-Host "  winget install Microsoft.DotNet.SDK.9"
    exit 1
}

# The target framework comes from the project itself (it is not passed on the command line).
[xml]$proj = Get-Content -LiteralPath .\Blinder.csproj
$tfm = @($proj.Project.PropertyGroup.TargetFramework | Where-Object { $_ })[0]
$tfmMajor = [int](($tfm -replace '^net(\d+)\..*$', '$1'))
$sdkVersion = (& dotnet --version).Trim()
$sdkMajor = [int]($sdkVersion.Split('.')[0])
Write-Host "SDK $sdkVersion  ->  target $tfm"
if ($sdkMajor -lt $tfmMajor) {
    Write-Host "The project targets $tfm but the installed SDK is $sdkVersion." -ForegroundColor Red
    Write-Host "Change TargetFramework in Blinder.csproj or install SDK $tfmMajor."
    exit 1
}

if (Get-Process -Name Blinder -ErrorAction SilentlyContinue) {
    Write-Host "Blinder is running. Close it from the tray icon (Exit) and run this script again." -ForegroundColor Yellow
    exit 1
}

# If obj holds a restore made for another framework (e.g. by the editor), discard it.
$assets = Join-Path $PSScriptRoot 'obj\project.assets.json'
if ((Test-Path -LiteralPath $assets) -and -not (Select-String -LiteralPath $assets -SimpleMatch $tfm -Quiet)) {
    Write-Host "Removing a previous restore made for another framework (obj)..." -ForegroundColor Yellow
    Remove-Item -LiteralPath (Join-Path $PSScriptRoot 'obj') -Recurse -Force
}

dotnet publish .\Blinder.csproj -c $Configuration -r win-x64 --self-contained false -p:PublishSingleFile=true -o .\dist
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

Write-Host ""
Write-Host "Done: $PSScriptRoot\dist\Blinder.exe" -ForegroundColor Green

if ($Run) {
    Start-Process -FilePath "$PSScriptRoot\dist\Blinder.exe"
}
