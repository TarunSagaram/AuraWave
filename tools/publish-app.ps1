# Builds only the main app, without tests, for quick checks. It goes to its own folder, so an open AuraWave is not disturbed.
$ErrorActionPreference = 'Stop'
$env:DOTNET_ROOT = Join-Path $env:LOCALAPPDATA 'Microsoft\dotnet'
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
& "$env:DOTNET_ROOT\dotnet.exe" publish (Join-Path $PSScriptRoot '..\src\AuraWave.App') -c Release -o (Join-Path $env:LOCALAPPDATA 'AuraWave\App-test') --nologo
