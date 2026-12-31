# Registers the main app as a local package for this user, so Windows lets it control the lights in the background.
# Changes no Windows settings. Undo: Get-AppxPackage AuraWave.App | Remove-AppxPackage
# From the release zip the app is next to this script; from the source code it is where build.ps1 puts it.
$manifest = Join-Path $PSScriptRoot 'AppxManifest.xml'
# The source folder has another program's manifest here, so look for the app itself.
if (-not (Test-Path (Join-Path $PSScriptRoot 'AuraWave.App.exe'))) { $manifest = Join-Path $env:LOCALAPPDATA 'AuraWave\App\AppxManifest.xml' }
if (-not (Test-Path $manifest)) { Write-Host 'Run build.ps1 first.'; exit 1 }
try {
    Add-AppxPackage -Register $manifest -ForceUpdateFromAnyVersion -ErrorAction Stop
    Get-AppxPackage AuraWave.App | Select-Object PackageFullName, Status, InstallLocation | Format-List
    Write-Host 'Registered. Open "AuraWave" from the Start menu.'
} catch {
    Write-Host "Not registered: $($_.Exception.Message)"
    Write-Host 'If this mentions a developer license or sideloading (0x80073CFF), turn on Developer Mode in Settings, then run this again.'
    exit 1
}
