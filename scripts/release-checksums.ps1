<#
  Publishes SHA-256 checksums for a GitHub release and writes the "Before you run it" block of its notes.

  - Downloads the user-facing assets (Setup.exe, Portable.zip, full .nupkg), hashes them and uploads SHA256SUMS.txt.
  - Puts an honest note about signing, drivers and checking the file into the release notes, between
    <!-- verify --> markers (replacing an older one-line SmartScreen tip if present). Safe to run again.

  Needs the GitHub CLI with GH_TOKEN (contents: write). Used by release.yml and release-checksums.yml.
#>
param(
  [Parameter(Mandatory)] [string] $Tag,
  [string] $Repo = $env:GITHUB_REPOSITORY
)
$ErrorActionPreference = 'Stop'

$dir = Join-Path ([IO.Path]::GetTempPath()) "checksums-$Tag"
if (Test-Path $dir) { Remove-Item -Recurse -Force $dir }
New-Item -ItemType Directory -Force $dir | Out-Null

gh release download $Tag --repo $Repo --dir $dir --pattern '*-Setup.exe' --pattern '*-Portable.zip' --pattern '*-full.nupkg'
if ($LASTEXITCODE -ne 0) { throw "Could not download the assets of $Tag" }

$order = { if ($_.Name -like '*-Setup.exe') { 0 } elseif ($_.Name -like '*-Portable.zip') { 1 } else { 2 } }
$files = Get-ChildItem $dir -File | Sort-Object $order
$rows = foreach ($f in $files) { [pscustomobject]@{ Name = $f.Name; Hash = (Get-FileHash $f.FullName -Algorithm SHA256).Hash.ToLowerInvariant() } }

$sums = Join-Path $dir 'SHA256SUMS.txt'
($rows | ForEach-Object { "$($_.Hash)  $($_.Name)" }) -join "`n" | Set-Content -NoNewline -Encoding ascii $sums
gh release upload $Tag $sums --repo $Repo --clobber
if ($LASTEXITCODE -ne 0) { throw "Could not upload SHA256SUMS.txt" }

$setup = ($rows | Where-Object Name -like '*-Setup.exe' | Select-Object -First 1).Name
$table = ($rows | ForEach-Object { "| ``$($_.Name)`` | ``$($_.Hash)`` |" }) -join "`n"
$block = @"
<!-- verify -->
**Before you run it:** the installer is **not code-signed** and **installs no drivers** (ViGEmBus, usbip-win2 and HidHide are optional and come from their own pages). If you'd rather not run an unsigned installer, use the portable zip. Either way, you can check that your file is exactly the one published here:

``````powershell
Get-FileHash .\$setup -Algorithm SHA256
``````

| File | SHA-256 |
|---|---|
$table

Also in [SHA256SUMS.txt](https://github.com/$Repo/releases/download/$Tag/SHA256SUMS.txt). A matching checksum shows the file wasn't changed after publishing; it doesn't prove who built it the way a signature would. This release was built from the tagged source by the public [Release workflow](https://github.com/$Repo/actions/workflows/release.yml). If you decide to run it and SmartScreen warns, choose **More info &rsaquo; Run anyway**.
<!-- /verify -->
"@

$body = gh release view $Tag --repo $Repo --json body --jq .body
if ($LASTEXITCODE -ne 0) { throw "Could not read the notes of $Tag" }
$body = ($body -join "`n")
if ($body -match '(?s)<!-- verify -->.*?<!-- /verify -->') {
  $body = [regex]::Replace($body, '(?s)<!-- verify -->.*?<!-- /verify -->', [Text.RegularExpressions.MatchEvaluator] { param($m) $block })
} elseif ($body -match '(?m)^> The installer is not code-signed.*$') {
  $body = [regex]::Replace($body, '(?m)^> The installer is not code-signed.*$', [Text.RegularExpressions.MatchEvaluator] { param($m) $block })
} elseif ($body -match '(?m)^## What') {
  $body = ([regex]'(?m)^## What').Replace($body, [Text.RegularExpressions.MatchEvaluator] { param($m) "$block`n`n## What" }, 1)
} else {
  $body = "$block`n`n$body"
}
$notes = Join-Path $dir 'notes.md'
Set-Content -Encoding utf8 $notes $body
gh release edit $Tag --repo $Repo --notes-file $notes
if ($LASTEXITCODE -ne 0) { throw "Could not update the notes of $Tag" }
$rows | Format-Table -AutoSize | Out-String | Write-Host
