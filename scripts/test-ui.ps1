param([string]$Images = '', [switch]$ShowcaseOnly)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$qa = Join-Path $root ('artifacts\ui-' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $qa | Out-Null
try {
    Get-ChildItem -LiteralPath (Join-Path $root 'src\DualSenseStudio.App') -Force |
        Where-Object { $_.Name -notin 'bin','obj' } | Copy-Item -Destination $qa -Recurse
    Copy-Item -LiteralPath (Join-Path $root 'tests\StudioUi.cs'), (Join-Path $root 'tests\Showcase.cs') -Destination $qa
    if ($Images) { New-Item -ItemType Directory -Force $Images | Out-Null }
    dotnet run --project "$qa\DualSenseStudio.App.csproj" -c Release -p:StartupObject=DualSenseStudio.App.StudioUi -p:NuGetAudit=false -- "$Images" $(if ($ShowcaseOnly) { 'only' })
    if ($LASTEXITCODE -ne 0) { throw "WPF regression failed" }
}
finally {
    if (Test-Path $qa) { Remove-Item -Recurse -Force $qa -ErrorAction SilentlyContinue }
}
