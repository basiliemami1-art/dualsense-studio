# -UpdateFeed: where the installed app looks for updates. Default: the GitHub repository of the 'origin'
# remote (its Releases), else the local artifacts\releases folder. -SignParams: passed to vpk (signtool
# arguments, e.g. '/fd SHA256 /f cert.pfx /p ... /tr http://timestamp.digicert.com'); unsigned without it.
param([switch]$SkipInstaller, [string]$UpdateFeed = '', [string]$SignParams = '')
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$env:APPDATA = Join-Path $root '.appdata'
New-Item -ItemType Directory -Force (Join-Path $env:APPDATA 'NuGet') | Out-Null
Copy-Item (Join-Path $root 'NuGet.Config') (Join-Path $env:APPDATA 'NuGet\NuGet.Config') -Force
$project = Join-Path $root 'src\GenericPad.App\GenericPad.App.csproj'
$publish = Join-Path $root 'artifacts\publish'
$releases = Join-Path $root 'artifacts\releases'
# Ends in "/", not "\": a backslash before the closing quote would escape it and merge the next arguments.
$build = (Join-Path $root 'artifacts\build') + '/'
# The installed app looks for updates here unless its "UpdateSource" setting names another folder or URL.
if ($UpdateFeed -eq '') {
    # git writes to stderr when there is no remote; with ErrorActionPreference Stop that would abort the build.
    $origin = try { & { $ErrorActionPreference = 'Continue'; git -C $root remote get-url origin 2>$null } } catch { $null }
    if ($origin -and $origin -match 'github\.com[:/](?<repo>[^/]+/[^/]+?)(\.git)?$') { $UpdateFeed = "https://github.com/$($Matches.repo)" }
    else { $UpdateFeed = $releases }
}
Write-Host "Update feed: $UpdateFeed"
# Velopack packs the whole folder, so nothing from an older build may be left in it.
if (Test-Path $publish) { Remove-Item -Recurse -Force $publish }
New-Item -ItemType Directory -Force $publish, $releases, $build | Out-Null
dotnet publish $project -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:PublishDir=$publish -p:BaseOutputPath=$build "-p:UpdateFeed=$UpdateFeed" --configfile (Join-Path $root 'NuGet.Config')
if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed ($LASTEXITCODE)" }
Copy-Item (Join-Path $root 'README.md') $publish -Force
Copy-Item (Join-Path $root 'README.fa.md') $publish -Force
Copy-Item (Join-Path $root 'LICENSE') $publish -Force
Copy-Item (Join-Path $root 'THIRD-PARTY-NOTICES.md') $publish -Force
Copy-Item (Join-Path $root 'third_party\vigem\ViGEmBus_1.22.0_x64_x86_arm64.exe') $publish -Force
if ($SkipInstaller) { return }

# Velopack: Setup.exe, a portable zip and the full/delta packages the app updates from.
$version = ([xml](Get-Content $project -Raw)).Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1
Push-Location $root
try {
    dotnet tool restore --configfile (Join-Path $root 'NuGet.Config')
    if ($LASTEXITCODE -ne 0) { throw "dotnet tool restore failed ($LASTEXITCODE)" }
    $sign = @(); if ($SignParams -ne '') { $sign = @('--signParams', $SignParams) }
    dotnet vpk pack --packId DualSenseStudio --packVersion $version --runtime win-x64 --packDir $publish --mainExe GenericPad.exe `
        --packTitle 'DualSense Studio' --packAuthors 'GenericPad contributors' `
        --icon (Join-Path $root 'src\GenericPad.App\Assets\dualsense-pulse.ico') --outputDir $releases @sign
    if ($LASTEXITCODE -ne 0) { throw "vpk pack failed ($LASTEXITCODE)" }
}
finally { Pop-Location }
Write-Host "Installer: $(Join-Path $releases 'DualSenseStudio-win-Setup.exe')"
