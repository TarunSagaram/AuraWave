# Builds everything, runs the tests, and puts the ready-to-run programs in %LOCALAPPDATA%\AuraWave.
# -TestsOnly stops after the tests.
param([switch]$TestsOnly)
$ErrorActionPreference = 'Stop'
$dotnet = Join-Path $env:LOCALAPPDATA 'Microsoft\dotnet\dotnet.exe'
if (-not (Test-Path $dotnet)) { throw 'The .NET 10 SDK is missing. Run tools\setup-sdk.ps1 first.' }
$env:DOTNET_ROOT = Split-Path $dotnet
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:DOTNET_GENERATE_ASPNET_CERTIFICATE = 'false'
$app = Join-Path $env:LOCALAPPDATA 'AuraWave\LightTest'
$main = Join-Path $env:LOCALAPPDATA 'AuraWave\App'

& $dotnet test (Join-Path $PSScriptRoot 'tests\AuraWave.Core.Tests') --nologo --logger 'console;verbosity=minimal'
if ($LASTEXITCODE) { throw 'Tests failed.' }
if ($TestsOnly) { return }
# A running copy locks its files. Leave it alone and skip that part.
if (Get-Process AuraWave.LightTest -ErrorAction SilentlyContinue) {
    Write-Warning 'The light test is open, so it was not updated. Close it and run this again.'
} else {
    & $dotnet publish (Join-Path $PSScriptRoot 'src\AuraWave.LightTest') -c Release -o $app --nologo
    if ($LASTEXITCODE) { throw 'Light test build failed.' }
    Copy-Item (Join-Path $PSScriptRoot 'packaging\*') $app -Recurse -Force -Exclude '*.ps1', 'app'
    "Ready: $app\AuraWave.LightTest.exe"
}
if (Get-Process AuraWave.App -ErrorAction SilentlyContinue) {
    Write-Warning 'AuraWave is open, so it was not updated. Close it and run this again.'
} else {
    & $dotnet publish (Join-Path $PSScriptRoot 'src\AuraWave.App') -c Release -o $main --nologo
    if ($LASTEXITCODE) { throw 'App build failed.' }
    # Ready for register-app.ps1. A packaged app looks for its resources under this fixed name.
    Copy-Item (Join-Path $PSScriptRoot 'packaging\app\AppxManifest.xml'), (Join-Path $PSScriptRoot 'packaging\Assets'), (Join-Path $PSScriptRoot 'packaging\Public') $main -Recurse -Force
    Copy-Item (Join-Path $main 'AuraWave.App.pri') (Join-Path $main 'resources.pri') -Force
    "Ready: $main\AuraWave.App.exe"
}
