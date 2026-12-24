param([string]$Output = 'artifacts/bench.json')
$ErrorActionPreference = 'Stop'
# The app runs only once per user, so the benchmark's own copy would just bring this one forward and measure nothing.
if (Get-Process DualSenseStudio -ErrorAction SilentlyContinue) { throw 'Close DualSense Studio (also in the notification area) before running the benchmark.' }
$root = Split-Path $PSScriptRoot -Parent
$qa = Join-Path $root ('artifacts\bench-' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $qa | Out-Null
try {
    Get-ChildItem -LiteralPath (Join-Path $root 'src\DualSenseStudio.App') -Force |
        Where-Object { $_.Name -notin 'bin','obj' } | Copy-Item -Destination $qa -Recurse
    Copy-Item -LiteralPath (Join-Path $root 'tests\Bench.cs') -Destination $qa
    # The benchmark constructs one window with explicit settings.
    $xaml = Join-Path $qa 'App.xaml'
    $body = Get-Content -LiteralPath $xaml -Raw -Encoding UTF8
    if (!$body.Contains(' StartupUri="MainWindow.xaml"')) { throw 'Cannot isolate benchmark window' }
    $body.Replace(' StartupUri="MainWindow.xaml"', '') |
        Set-Content -Encoding UTF8 -LiteralPath $xaml
    # Keep all settings and legacy migration out of the user profile.
    $paths = Join-Path $qa 'Services/AppPaths.cs'
    $body = Get-Content -LiteralPath $paths -Raw -Encoding UTF8
    if (!$body.Contains('= InitializeDefault();')) { throw 'Cannot isolate benchmark settings' }
    $body.Replace('= InitializeDefault();','= Path.Combine(AppContext.BaseDirectory, "bench-data");') |
        Set-Content -Encoding UTF8 -LiteralPath $paths
    $Output = [IO.Path]::GetFullPath((Join-Path $root $Output))
    New-Item -ItemType Directory -Force (Split-Path $Output) | Out-Null
    $started = Get-Date
    dotnet run --project "$qa\DualSenseStudio.App.csproj" -c Release -p:StartupObject=DualSenseStudio.App.Bench -p:NuGetAudit=false -- "$Output"
    if ($LASTEXITCODE -ne 0 -or !(Test-Path $Output) -or (Get-Item $Output).LastWriteTime -lt $started) { throw "Benchmark failed" }
}
finally {
    if (Test-Path $qa) { Remove-Item -Recurse -Force $qa -ErrorAction SilentlyContinue }
}
