# Registers the light test as a local package for this user, so Windows lets it control the lights in the background.
# Changes no Windows settings. Undo with unregister.ps1.
$manifest = Join-Path $env:LOCALAPPDATA 'AuraWave\LightTest\AppxManifest.xml'
if (-not (Test-Path $manifest)) { Write-Host 'Run build.ps1 first.'; exit 1 }
try {
    Add-AppxPackage -Register $manifest -ErrorAction Stop
    Get-AppxPackage AuraWave.LightTest | Select-Object PackageFullName, Status, InstallLocation | Format-List
    Write-Host 'Registered. Open "AuraWave Light Test" from the Start menu.'
} catch {
    Write-Host "Not registered: $($_.Exception.Message)"
    Write-Host 'If this mentions a developer license or sideloading (0x80073CFF), turn on Developer Mode in Settings, then run this again.'
    exit 1
}
