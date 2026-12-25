# Measures the app in a window of its own, with settings of its own. About 75 seconds a run; the window comes to the front
# for some 20 of them, because pictures are drawn twice as often there. Leave the PC alone meanwhile.
# The app's own one-time request for a smaller working set is left out, so that the numbers are what the app really needs;
# -Saver measures with it. -Runs 5 builds once and writes bench-1.json to bench-5.json for -Output bench.json.
param([string]$Output = 'artifacts/bench.json', [ValidateRange(1,50)][int]$Runs = 1, [ValidateSet('', 'auto', 'low', 'high')][string]$Quality = '', [switch]$Saver)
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
    dotnet build "$qa\DualSenseStudio.App.csproj" -c Release -p:StartupObject=DualSenseStudio.App.Bench -p:NuGetAudit=false -v q -nologo
    if ($LASTEXITCODE -ne 0) { throw 'The benchmark does not build' }
    $exe = Get-ChildItem -LiteralPath (Join-Path $qa 'bin') -Recurse -Filter DualSenseStudio.exe | Select-Object -First 1
    for ($run = 1; $run -le $Runs; $run++) {
        $file = if ($Runs -eq 1) { $Output } else { Join-Path (Split-Path $Output) ('{0}-{1}.json' -f [IO.Path]::GetFileNameWithoutExtension($Output), $run) }
        $started = Get-Date
        $process = Start-Process -FilePath $exe.FullName -ArgumentList "`"$file`" $Quality $(if ($Saver) { 'saver' })" -PassThru -Wait
        if ($process.ExitCode -ne 0 -or !(Test-Path -LiteralPath $file) -or (Get-Item -LiteralPath $file).LastWriteTime -lt $started) { throw "Benchmark run $run failed" }
        Write-Output $file
    }
}
finally {
    if (Test-Path $qa) { Remove-Item -Recurse -Force $qa -ErrorAction SilentlyContinue }
}
