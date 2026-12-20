<#
  Publishes SHA-256 checksums, CHANGELOG release notes and provenance verification instructions for a GitHub release.

  - Downloads the user-facing assets (Setup.exe, Portable.zip, full .nupkg), hashes them and uploads SHA256SUMS.txt.
  - Extracts the matching version section from CHANGELOG.md between <!-- changelog --> markers.
  - Writes an honest verification guide (signing status, driver-free guarantee, SHA-256 checksums and SLSA
    GitHub Artifact Attestation verification) between <!-- verify --> markers. Safe to run repeatedly.

  Needs the GitHub CLI with GH_TOKEN (contents: write). Used by release.yml and release-checksums.yml.
#>
param(
  [Parameter(Mandatory)] [string] $Tag,
  [string] $Repo = $env:GITHUB_REPOSITORY
)
$ErrorActionPreference = 'Stop'

$root = Split-Path $PSScriptRoot -Parent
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

$ver = $Tag -replace '^v', ''
$changelogPath = Join-Path $root 'CHANGELOG.md'
$changelogBlock = ''
if (Test-Path $changelogPath) {
  $rawChangelog = (Get-Content $changelogPath -Raw -Encoding utf8) -replace "`r`n", "`n"
  $pattern = "(?ms)^##\s+v?$([regex]::Escape($ver))(?:\s+[^`n]*)?`n(.*?)(?=^##\s+|\z)"
  $m = [regex]::Match($rawChangelog, $pattern)
  if ($m.Success) {
    $changes = $m.Groups[1].Value.Trim()
    if ($changes) {
      $changelogBlock = @"
<!-- changelog -->
## What's Changed in $Tag

$changes

Full history: [CHANGELOG.md](https://github.com/$Repo/blob/main/CHANGELOG.md)
<!-- /changelog -->
"@
    }
  }
}

$setup = ($rows | Where-Object Name -like '*-Setup.exe' | Select-Object -First 1).Name
$table = ($rows | ForEach-Object { "| ``$($_.Name)`` | ``$($_.Hash)`` |" }) -join "`n"
$block = @"
<!-- verify -->
### Verification & Checksums

**Before you run it:** the installer is **not yet Authenticode code-signed** and **installs no drivers** (`ViGEmBus`, `usbip-win2` and `HidHide` are optional external prerequisites). If you prefer not to run an unsigned installer, extract the portable zip instead.

1. **Verify SHA-256 integrity** (also published in [`SHA256SUMS.txt`](https://github.com/$Repo/releases/download/$Tag/SHA256SUMS.txt)):

``````powershell
Get-FileHash .\$setup -Algorithm SHA256
``````

| File | SHA-256 |
|---|---|
$table

2. **Verify cryptographic SLSA build provenance** ([GitHub Artifact Attestations](https://github.com/$Repo/attestations) — proves the binary was built unaltered from tagged source on GitHub-hosted runners by the public [`Release` workflow](https://github.com/$Repo/actions/workflows/release.yml)):

``````powershell
gh attestation verify .\$setup --repo $Repo
``````

If Windows SmartScreen warns on an unsigned build, choose **More info &rsaquo; Run anyway**.
<!-- /verify -->
"@

$body = gh release view $Tag --repo $Repo --json body --jq .body
if ($LASTEXITCODE -ne 0) { throw "Could not read the notes of $Tag" }
$body = (($body -join "`n") -replace "`r`n", "`n").Trim()

if ($body -match '(?s)<!-- verify -->.*?<!-- /verify -->') {
  $body = [regex]::Replace($body, '(?s)<!-- verify -->.*?<!-- /verify -->', [Text.RegularExpressions.MatchEvaluator] { param($m) $block })
} elseif ($body -match '(?m)^> The installer is not code-signed.*$') {
  $body = [regex]::Replace($body, '(?m)^> The installer is not code-signed.*$', [Text.RegularExpressions.MatchEvaluator] { param($m) $block })
} elseif ($body) {
  $body = "$body`n`n$block"
} else {
  $body = $block
}

if ($changelogBlock) {
  if ($body -match '(?s)<!-- changelog -->.*?<!-- /changelog -->') {
    $body = [regex]::Replace($body, '(?s)<!-- changelog -->.*?<!-- /changelog -->', [Text.RegularExpressions.MatchEvaluator] { param($m) $changelogBlock })
  } elseif ($body -notmatch '(?m)^##\s+What') {
    $body = "$changelogBlock`n`n$body"
  }
}

$notes = Join-Path $dir 'notes.md'
Set-Content -Encoding utf8 $notes $body
gh release edit $Tag --repo $Repo --notes-file $notes
if ($LASTEXITCODE -ne 0) { throw "Could not update the notes of $Tag" }
$rows | Format-Table -AutoSize | Out-String | Write-Host
