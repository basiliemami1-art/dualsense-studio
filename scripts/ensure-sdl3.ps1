param(
    [string]$OutDir = ''
)
$ErrorActionPreference = 'Stop'
$repoRoot = Split-Path $PSScriptRoot -Parent
if (-not $OutDir) { $OutDir = Join-Path $repoRoot 'artifacts\native\win-x64' }
$dllPath = Join-Path $OutDir 'SDL3.dll'
$licPath = Join-Path $OutDir 'SDL3-LICENSE.txt'
$expectedDllHash = '66844f10251cc1c10619ed5d8e4e3224f564900ee6d69ba87d63de782addae40'
$expectedZipHash = '368bed8b24e44ad9ea372990814f2343fcfb9e468abb7f8f4a3bc146c7304752'
$url = 'https://github.com/libsdl-org/SDL/releases/download/release-3.4.20/SDL3-3.4.20-win32-x64.zip'

if ((Test-Path $dllPath) -and (Test-Path $licPath)) {
    $actual = (Get-FileHash $dllPath -Algorithm SHA256).Hash.ToLowerInvariant()
    if ($actual -eq $expectedDllHash) { return }
}

New-Item -ItemType Directory -Force $OutDir | Out-Null
$tmpZip = Join-Path $OutDir 'SDL3-3.4.20-win32-x64.zip'
$tmpExtract = Join-Path $OutDir '_extract'
if (Test-Path $tmpExtract) { Remove-Item -Recurse -Force $tmpExtract }

Write-Host "Downloading SDL 3.4.20 (win-x64) from official release..."
Invoke-WebRequest -Uri $url -OutFile $tmpZip -UseBasicParsing
$zipHash = (Get-FileHash $tmpZip -Algorithm SHA256).Hash.ToLowerInvariant()
if ($zipHash -ne $expectedZipHash) {
    Remove-Item -Force $tmpZip -ErrorAction SilentlyContinue
    throw "SDL3 archive SHA-256 mismatch: expected $expectedZipHash, got $zipHash"
}

Expand-Archive -LiteralPath $tmpZip -DestinationPath $tmpExtract -Force
$extractedDll = Get-ChildItem -Path $tmpExtract -Recurse -Filter 'SDL3.dll' | Select-Object -First 1
$extractedLic = Get-ChildItem -Path $tmpExtract -Recurse -Filter 'LICENSE.txt' | Select-Object -First 1
if (-not $extractedDll) { throw 'SDL3.dll not found in downloaded archive.' }

$dllHash = (Get-FileHash $extractedDll.FullName -Algorithm SHA256).Hash.ToLowerInvariant()
if ($dllHash -ne $expectedDllHash) {
    throw "SDL3.dll SHA-256 mismatch: expected $expectedDllHash, got $dllHash"
}

Copy-Item $extractedDll.FullName $dllPath -Force
if ($extractedLic) { Copy-Item $extractedLic.FullName $licPath -Force }
Remove-Item -Force $tmpZip -ErrorAction SilentlyContinue
Remove-Item -Recurse -Force $tmpExtract -ErrorAction SilentlyContinue
Write-Host "Verified SDL3.dll ($expectedDllHash)"
