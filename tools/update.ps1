# Builds AuraWave and installs it as the Start menu copy. Building works while AuraWave is open; then this waits
# for you to quit it, and checks at the end that the new version really is in place.
$ErrorActionPreference = 'Stop'
$env:DOTNET_ROOT = Join-Path $env:LOCALAPPDATA 'Microsoft\dotnet'
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$root = Split-Path $PSScriptRoot
$app = Join-Path $env:LOCALAPPDATA 'AuraWave\App'
$new = Join-Path $env:LOCALAPPDATA 'AuraWave\App-next'

Write-Host 'Building the new version...'
& "$env:DOTNET_ROOT\dotnet.exe" publish (Join-Path $root 'src\AuraWave.App') -c Release -o $new --nologo -v quiet
if ($LASTEXITCODE) { throw 'Build failed. Your installed AuraWave was not changed.' }
Copy-Item (Join-Path $root 'packaging\app\AppxManifest.xml'), (Join-Path $root 'packaging\Assets'), (Join-Path $root 'packaging\Public') $new -Recurse -Force
Copy-Item (Join-Path $new 'AuraWave.App.pri') (Join-Path $new 'resources.pri') -Force

function Get-Running { Get-Process AuraWave.App -ErrorAction SilentlyContinue | Where-Object { $_.Path -like "$app\*" } }
if (Get-Running) {
    Write-Host 'The new version is ready. Right-click the AuraWave icon next to the clock and choose Quit; I will do the rest.'
    while (Get-Running) { Start-Sleep -Milliseconds 500 }
    Start-Sleep 1
}
# Keep the version that is being replaced, for go-back.cmd.
$before = Join-Path $env:LOCALAPPDATA 'AuraWave\App-previous'
function Get-Version($folder) { if (Test-Path "$folder\AppxManifest.xml") { ([xml](Get-Content "$folder\AppxManifest.xml")).Package.Identity.Version } }
if ((Get-Version $app) -and (Get-Version $app) -ne (Get-Version $new)) {
    & robocopy $app $before /MIR /NJH /NJS /NP /NFL /NDL | Out-Null
    if ($LASTEXITCODE -ge 8) { throw 'The installed version could not be kept for going back, so nothing was changed.' }
}
& robocopy $new $app /MIR /NJH /NJS /NP /NFL /NDL | Out-Null
if ($LASTEXITCODE -ge 8) { throw 'Some files could not be replaced. Quit AuraWave and run this again.' }
$global:LASTEXITCODE = 0
if ((Get-FileHash "$new\AuraWave.App.dll").Hash -ne (Get-FileHash "$app\AuraWave.App.dll").Hash) { throw 'The new version did not get installed.' }
& (Join-Path $root 'packaging\register-app.ps1')
if ((Get-AppxPackage AuraWave.App).Version -ne ([xml](Get-Content "$app\AppxManifest.xml")).Package.Identity.Version) {
    throw 'The files are updated, but Windows still has the old version registered. See the message above.'
}
Write-Host "Installed AuraWave $((Get-Item "$app\AuraWave.App.dll").VersionInfo.ProductVersion)." -ForegroundColor Green
