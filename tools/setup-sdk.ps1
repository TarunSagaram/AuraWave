# Installs the .NET 10 SDK for the current user only. No admin, no PATH or registry change.
$ErrorActionPreference = 'Stop'
$script = Join-Path $PSScriptRoot 'dotnet-install.ps1'
if (-not (Test-Path $script)) {
    Invoke-WebRequest -UseBasicParsing https://dot.net/v1/dotnet-install.ps1 -OutFile $script
}
if ((Get-AuthenticodeSignature $script).Status -ne 'Valid') { throw 'dotnet-install.ps1 is not validly signed.' }
$env:DOTNET_GENERATE_ASPNET_CERTIFICATE = 'false'
$dir = Join-Path $env:LOCALAPPDATA 'Microsoft\dotnet'
& $script -Channel 10.0 -InstallDir $dir -NoPath
& (Join-Path $dir 'dotnet.exe') --version
