param([string]$Images = '')
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$qa = Join-Path $root ('artifacts\ui-' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $qa | Out-Null
Get-ChildItem -LiteralPath (Join-Path $root 'src\GenericPad.App') -Force |
    Where-Object { $_.Name -notin 'bin','obj' } | Copy-Item -Destination $qa -Recurse
Copy-Item -LiteralPath (Join-Path $root 'tests\StudioUi.cs') -Destination $qa
if ($Images) { New-Item -ItemType Directory -Force $Images | Out-Null }
dotnet run --project "$qa\GenericPad.App.csproj" -c Release -p:StartupObject=GenericPad.App.StudioUi -p:NuGetAudit=false -- "$Images"
if ($LASTEXITCODE -ne 0) { throw "WPF regression failed" }
