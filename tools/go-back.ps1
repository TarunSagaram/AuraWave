# Puts back the AuraWave version that the last update replaced. Your looks and settings are not touched.
$ErrorActionPreference = 'Stop'
$app = Join-Path $env:LOCALAPPDATA 'AuraWave\App'
$before = Join-Path $env:LOCALAPPDATA 'AuraWave\App-previous'
if (-not (Test-Path "$before\AuraWave.App.exe")) { throw 'There is no earlier version to go back to.' }
if (Get-Process AuraWave.App -ErrorAction SilentlyContinue | Where-Object { $_.Path -like "$app\*" }) {
    throw 'AuraWave is open. Right-click its icon next to the clock, choose Quit and run this again.'
}
& robocopy $before $app /MIR /NJH /NJS /NP /NFL /NDL | Out-Null
if ($LASTEXITCODE -ge 8) { throw 'Some files could not be put back. Run this again.' }
$global:LASTEXITCODE = 0
& (Join-Path $PSScriptRoot '..\packaging\register-app.ps1')
Write-Host "AuraWave $((Get-AppxPackage AuraWave.App).Version) is back." -ForegroundColor Green
