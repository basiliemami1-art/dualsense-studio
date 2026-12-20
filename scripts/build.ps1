# -UpdateFeed: where the installed app looks for updates. Default: the GitHub repository of the 'origin'
# remote (its Releases), else the local artifacts\releases folder. -SignParams: passed to vpk (signtool
# arguments, e.g. '/fd SHA256 /f cert.pfx /p ... /tr http://timestamp.digicert.com'); unsigned without it.
param([switch]$SkipInstaller, [string]$UpdateFeed = '', [string]$SignParams = '')
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$env:APPDATA = Join-Path $root '.appdata'
New-Item -ItemType Directory -Force (Join-Path $env:APPDATA 'NuGet') | Out-Null
Copy-Item (Join-Path $root 'NuGet.Config') (Join-Path $env:APPDATA 'NuGet\NuGet.Config') -Force
$project = Join-Path $root 'src\DualSenseStudio.App\DualSenseStudio.App.csproj'
$publish = Join-Path $root 'artifacts\publish'
$releases = Join-Path $root 'artifacts\releases'
$build = (Join-Path $root 'artifacts\build') + '/'
if ($UpdateFeed -eq '') {
    $origin = try { $ErrorActionPreference = 'Continue'; git -C $root remote get-url origin 2>$null } catch { $null }
    if ($origin -and $origin -match 'github\.com[:/](?<repo>[^/]+/[^/]+?)(\.git)?$') { $UpdateFeed = "https://github.com/$($Matches.repo)" }
    else { $UpdateFeed = $releases }
}
Write-Host "Update feed: $UpdateFeed"
if (Test-Path $publish) { Remove-Item -Recurse -Force $publish }
New-Item -ItemType Directory -Force $publish, $releases, $build | Out-Null
& (Join-Path $PSScriptRoot 'ensure-sdl3.ps1')
dotnet publish $project -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:PublishDir=$publish -p:BaseOutputPath=$build "-p:UpdateFeed=$UpdateFeed" --configfile (Join-Path $root 'NuGet.Config')
if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed ($LASTEXITCODE)" }
Copy-Item (Join-Path $root 'README.md') $publish -Force
Copy-Item (Join-Path $root 'README.fa.md') $publish -Force
Copy-Item (Join-Path $root 'LICENSE') $publish -Force
Copy-Item (Join-Path $root 'THIRD-PARTY-NOTICES.md') $publish -Force
if ($SkipInstaller) { return }

$version = ([xml](Get-Content $project -Raw)).Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1
Push-Location $root
try {
    dotnet tool restore --configfile (Join-Path $root 'NuGet.Config')
    if ($LASTEXITCODE -ne 0) { throw "dotnet tool restore failed ($LASTEXITCODE)" }
    $sign = @(); if ($SignParams -ne '') { $sign = @('--signParams', $SignParams) }
    dotnet vpk pack --packId DualSenseStudio --packVersion $version --runtime win-x64 --packDir $publish --mainExe DualSenseStudio.exe `
        --packTitle 'DualSense Studio' --packAuthors 'DualSense Studio contributors' `
        --icon (Join-Path $root 'src\DualSenseStudio.App\Assets\dualsense-pulse.ico') --outputDir $releases @sign
    if ($LASTEXITCODE -ne 0) { throw "vpk pack failed ($LASTEXITCODE)" }
}
finally { Pop-Location }
Write-Host "Installer: $(Join-Path $releases 'DualSenseStudio-win-Setup.exe')"
