# Builds the portable zip for a release in %LOCALAPPDATA%\AuraWave\release and checks that nothing personal is in it.
$ErrorActionPreference = 'Stop'
$env:DOTNET_ROOT = Join-Path $env:LOCALAPPDATA 'Microsoft\dotnet'
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$root = Split-Path $PSScriptRoot
$out = Join-Path $env:LOCALAPPDATA ('AuraWave\release\' + (Get-Date -Format 'yyyyMMdd-HHmmss'))
$app = Join-Path $out 'AuraWave'
& "$env:DOTNET_ROOT\dotnet.exe" publish (Join-Path $root 'src\AuraWave.App') -c Release -o $app --nologo
if ($LASTEXITCODE) { throw 'Build failed.' }
Copy-Item (Join-Path $root 'packaging\app\AppxManifest.xml'), (Join-Path $root 'packaging\Assets'), (Join-Path $root 'packaging\Public'), (Join-Path $root 'packaging\register-app.ps1') $app -Recurse
Copy-Item (Join-Path $app 'AuraWave.App.pri') (Join-Path $app 'resources.pri')
Get-ChildItem $app -Recurse -Include *.pdb | Remove-Item

$latin = [Text.Encoding]::GetEncoding(28591)
$found = foreach ($file in Get-ChildItem $app -Recurse -File) {
    $text = $latin.GetString([IO.File]::ReadAllBytes($file.FullName))
    foreach ($word in "\Users\$env:USERNAME", "/Users/$env:USERNAME", $env:COMPUTERNAME) {
        $wide = $latin.GetString([Text.Encoding]::Unicode.GetBytes($word))
        if ($text.IndexOf($word, [StringComparison]::OrdinalIgnoreCase) -ge 0 -or $text.IndexOf($wide, [StringComparison]::OrdinalIgnoreCase) -ge 0) { "$($file.Name) contains a personal name or path" }
    }
}
if ($found) { $found; throw 'Not packed.' }
[xml]$props = Get-Content (Join-Path $root 'Directory.Build.props')
$version = "$($props.Project.PropertyGroup.Version)".Trim()
$zip = Join-Path $out "AuraWave-$version-win-x64.zip"
Compress-Archive $app $zip
"Ready: $zip ($([math]::Round((Get-Item $zip).Length / 1MB)) MB), SHA256 $((Get-FileHash $zip).Hash)"
