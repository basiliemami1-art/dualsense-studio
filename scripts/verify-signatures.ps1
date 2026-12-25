# Inspect the files people actually receive, including the executable inside the ZIP.
[CmdletBinding()]
param([Parameter(Mandatory)][string]$Directory, [switch]$RequireSigned)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.IO.Compression.FileSystem # Windows PowerShell 5.1 does not load it by itself
$setup = Join-Path $Directory 'DualSenseStudio-win-Setup.exe'
$archive = Join-Path $Directory 'DualSenseStudio-win-Portable.zip'
$work = New-Item -ItemType Directory -Path (Join-Path ([IO.Path]::GetTempPath()) ([guid]::NewGuid()))
$app = Join-Path $work.FullName 'DualSenseStudio.exe'
try {
    $zip = [IO.Compression.ZipFile]::OpenRead((Resolve-Path -LiteralPath $archive).Path)
    try {
        $entry = $zip.GetEntry('current/DualSenseStudio.exe')
        if (!$entry -or !$zip.GetEntry('DualSense Studio.exe')) { throw 'Missing portable application or launcher' }
        [IO.Compression.ZipFileExtensions]::ExtractToFile($entry, $app)
    } finally { $zip.Dispose() }

    $results = foreach ($path in @($setup, $app)) {
        $sig = Get-AuthenticodeSignature -LiteralPath $path
        if ($sig.Status -eq 'NotSigned' -and !$RequireSigned) { 'unsigned'; continue }
        if ($sig.Status -ne 'Valid' -or !$sig.TimeStamperCertificate) {
            throw "Invalid or missing timestamped signature on $(Split-Path $path -Leaf) ($($sig.Status))"
        }
        $sig.SignerCertificate.Thumbprint
    }
    if ($results[0] -ne $results[1]) { throw 'Different signing identities in Setup and ZIP' }
    if ($results[0] -eq 'unsigned') { return 'unsigned' }
    return 'signed'
} finally {
    if (Test-Path -LiteralPath $app) { Remove-Item -LiteralPath $app -Force }
    Remove-Item -LiteralPath $work.FullName
}
