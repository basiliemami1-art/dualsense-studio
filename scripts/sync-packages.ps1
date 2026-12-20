# Match local Scoop and WinGet manifests to the latest stable release.
[CmdletBinding()]
param([switch]$Check)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$repo = 'basiliemami1-art/dualsense-studio'
$release = Invoke-RestMethod "https://api.github.com/repos/$repo/releases/latest"
if ($release.draft -or $release.prerelease -or $release.tag_name -notmatch '^v(\d+\.\d+\.\d+)$') {
    throw 'Expected a published stable release'
}
$version = $Matches[1]
$tag = $release.tag_name
$base = "https://github.com/$repo/releases/download/$tag"
$sums = Invoke-RestMethod "$base/SHA256SUMS.txt"
if ($sums -is [byte[]]) { $sums = [Text.Encoding]::ASCII.GetString($sums) }
function Get-ReleaseDigest([string]$Name) {
    $asset = @($release.assets | Where-Object name -eq $Name)
    if ($asset.Count -ne 1 -or $asset[0].digest -notmatch '^sha256:([a-f0-9]{64})$') { throw "Missing digest for $Name" }
    $hash = $Matches[1].ToLowerInvariant()
    if (($sums -split '\r?\n') -cnotcontains "$hash  $Name") { throw "Checksum mismatch for $Name" }
    return $hash
}
$zip = Get-ReleaseDigest 'DualSenseStudio-win-Portable.zip'
$exe = Get-ReleaseDigest 'DualSenseStudio-win-Setup.exe'
$day = ([DateTimeOffset]$release.published_at).UtcDateTime.ToString('yyyy-MM-dd')
function Write-Manifest([string]$File, [string]$Text) {
    $existing = [IO.File]::ReadAllText($File)
    $Text = $Text.Replace("`r`n","`n")
    if ($existing.Replace("`r`n","`n") -ceq $Text) { return }
    if ($Check) { throw "Outdated manifest $File" }
    if ($existing.Contains("`r`n")) { $Text = $Text.Replace("`n","`r`n") }
    [IO.File]::WriteAllText($File, $Text)
}
$path = Join-Path $root 'packaging/scoop/dualsense-studio.json'
$content = [IO.File]::ReadAllText($path)
$content = $content -replace '"version": "[0-9.]+"', ('"version": "' + $version + '"')
$content = $content -replace '/download/v[0-9.]+/', "/download/$tag/"
$content = $content -replace '"hash": "[0-9a-f]{64}"', ('"hash": "' + $zip + '"')
$pkg = $content | ConvertFrom-Json
if ($pkg.version -ne $version -or $pkg.architecture.'64bit'.hash -ne $zip -or
    $pkg.architecture.'64bit'.url -ne "$base/DualSenseStudio-win-Portable.zip") { throw 'Invalid Scoop manifest' }
Write-Manifest $path $content
$files = Get-ChildItem (Join-Path $root 'packaging/winget') -Filter '*.yaml'
if ($files.Count -ne 4) { throw 'Expected four WinGet manifests' }
foreach ($file in $files) {
    $content = [IO.File]::ReadAllText($file.FullName)
    $content = $content -replace 'PackageVersion: [0-9.]+', "PackageVersion: $version"
    $content = $content -replace '/download/v[0-9.]+/', "/download/$tag/"
    $content = $content -replace '/tag/v[0-9.]+', "/tag/$tag"
    $content = $content -replace 'InstallerSha256: [0-9a-f]{64}', "InstallerSha256: $($exe.ToUpperInvariant())"
    $content = $content -replace 'ReleaseDate: [0-9-]+', "ReleaseDate: $day"
    if (!$content.Contains("PackageVersion: $version")) { throw "Invalid $file" }
    if ($file.Name.EndsWith('.installer.yaml') -and
        (!$content.Contains("$base/DualSenseStudio-win-Setup.exe") -or !$content.Contains($exe.ToUpperInvariant()))) {
        throw 'Invalid installer manifest'
    }
    Write-Manifest $file.FullName $content
}
Write-Host "Scoop and WinGet match $tag"
