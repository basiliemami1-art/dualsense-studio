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
if ($Tag -notmatch '^v[0-9]+\.[0-9]+\.[0-9]+$') { throw 'Expected a stable vX.Y.Z tag' }
$dir = Join-Path ([IO.Path]::GetTempPath()) "checksums-$Tag-$([guid]::NewGuid())"
New-Item -ItemType Directory -Force $dir | Out-Null

gh release download $Tag --repo $Repo --dir $dir --pattern '*-Setup.exe' --pattern '*-Portable.zip' --pattern '*-full.nupkg'
if ($LASTEXITCODE -ne 0) { throw "Could not download the assets of $Tag" }

$order = { if ($_.Name -like '*-Setup.exe') { 0 } elseif ($_.Name -like '*-Portable.zip') { 1 } else { 2 } }
$files = Get-ChildItem $dir -File | Sort-Object $order
$rows = foreach ($f in $files) { [pscustomobject]@{ Name = $f.Name; Hash = (Get-FileHash $f.FullName -Algorithm SHA256).Hash.ToLowerInvariant() } }

$sums = Join-Path $dir 'SHA256SUMS.txt'
($rows | ForEach-Object { "$($_.Hash)  $($_.Name)" }) -join "`n" | Set-Content -NoNewline -Encoding ascii $sums
gh release upload $Tag $sums --repo $Repo --clobber
if ($LASTEXITCODE -ne 0) { throw 'Could not upload SHA256SUMS.txt' }

$ver = $Tag -replace '^v', ''
$changelogPath = Join-Path $root 'CHANGELOG.md'
$changelogBlock = ''
if (Test-Path $changelogPath) {
  $rawChangelog = (Get-Content $changelogPath -Raw -Encoding utf8) -replace "`r`n", "`n"
  $escapedVer = [regex]::Escape($ver)
  $pattern = '(?ms)^##\s+v?' + $escapedVer + '(?:\s+[^\n]*)?\n(.*?)(?=^##\s+|\z)'
  $m = [regex]::Match($rawChangelog, $pattern)
  if ($m.Success) {
    $changes = $m.Groups[1].Value.Trim()
    if ($changes) {
      $changelogBlock = "<!-- changelog -->`n## What's Changed in $Tag`n`n" + $changes + "`n`nFull history: [CHANGELOG.md](https://github.com/$Repo/blob/main/CHANGELOG.md)`n<!-- /changelog -->"
    }
  }
}

$setup = ($rows | Where-Object Name -like '*-Setup.exe' | Select-Object -First 1).Name
$table = ($rows | ForEach-Object { '| `' + $_.Name + '` | `' + $_.Hash + '` |' }) -join "`n"
$signature = if ([version]$ver -ge [version]'2.1.3') {
  & "$PSScriptRoot/verify-signatures.ps1" -Directory $dir
} else { 'unsigned' }
$notice = if ($signature -eq 'signed') {
  'Setup and the packaged application have verified timestamped Authenticode signatures.'
} else { 'The installer is **not Authenticode signed**. Check the verification information before running it.' }
$template = @'
<!-- verify -->
### Verification & Checksums

__NOTICE__ No drivers are installed. ViGEmBus, usbip-win2 and HidHide are separate optional components. See the [code signing policy](https://github.com/__REPO__/blob/main/docs/CODE_SIGNING.md).

1. **Verify SHA-256 integrity** (also published in [`SHA256SUMS.txt`](https://github.com/__REPO__/releases/download/__TAG__/SHA256SUMS.txt)):

```powershell
Get-FileHash .\__SETUP__ -Algorithm SHA256
```

| File | SHA-256 |
|---|---|
__TABLE__

2. **Verify cryptographic SLSA build provenance** ([GitHub Artifact Attestations](https://github.com/__REPO__/attestations) — proves the binary was built unaltered from tagged source on GitHub-hosted runners by the public [`Release` workflow](https://github.com/__REPO__/actions/workflows/release.yml)):

```powershell
gh attestation verify .\__SETUP__ --repo __REPO__
```

<!-- /verify -->
'@
$block = ($template -replace "`r`n", "`n").Replace('__REPO__', $Repo).Replace('__TAG__', $Tag).Replace('__SETUP__', $setup).Replace('__TABLE__', $table).Replace('__NOTICE__', $notice)
if ([version]$ver -lt [version]'2.1.3') {
    $block = $block.Substring(0, $block.IndexOf('2. **Verify')) + '<!-- /verify -->'
}

$rawBody = gh release view $Tag --repo $Repo --json body --jq '.body // ""'
if ($LASTEXITCODE -ne 0) { throw "Could not read the notes of $Tag" }
$body = (($rawBody -join "`n") -replace "`r`n", "`n").Trim()
if ($body -eq 'null') { $body = '' }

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
