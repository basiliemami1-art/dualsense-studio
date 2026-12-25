# The window without a controller: its checks, the keyboard, and the layout at every size, in both languages.
# It all happens on a desktop of its own: nothing appears on the screen, and the keyboard stays where it is.
# -LayoutOnly lists what is cut off, covered, unnamed or hard to read, and nothing else.
param([string]$Images = '', [switch]$ShowcaseOnly, [switch]$LayoutOnly)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$qa = Join-Path $root ('artifacts\ui-' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $qa | Out-Null
$running = @()
try {
    Get-ChildItem -LiteralPath (Join-Path $root 'src\DualSenseStudio.App') -Force |
        Where-Object { $_.Name -notin 'bin','obj' } | Copy-Item -Destination $qa -Recurse
    Copy-Item -LiteralPath (Join-Path $root 'tests\StudioUi.cs'), (Join-Path $root 'tests\Showcase.cs'), (Join-Path $root 'tests\LayoutAudit.cs'), (Join-Path $root 'tests\HiddenDesktop.cs'), (Join-Path $root 'tests\OwnFolder.cs') -Destination $qa
    # The checks open their own windows; the app's would come with the settings and the controller of whoever runs this.
    $xaml = Join-Path $qa 'App.xaml'
    $body = Get-Content -LiteralPath $xaml -Raw -Encoding UTF8
    if (!$body.Contains(' StartupUri="MainWindow.xaml"')) { throw 'Cannot keep the app from opening its own window' }
    $body.Replace(' StartupUri="MainWindow.xaml"', '') | Set-Content -Encoding UTF8 -LiteralPath $xaml
    if ($Images) { New-Item -ItemType Directory -Force $Images | Out-Null; $Images = (Resolve-Path -LiteralPath $Images).Path }
    dotnet build "$qa\DualSenseStudio.App.csproj" -c Release -v q -clp:ErrorsOnly -o "$qa\out" -p:StartupObject=DualSenseStudio.App.StudioUi -p:NuGetAudit=false | Out-Host
    if ($LASTEXITCODE -ne 0) { throw "WPF regression did not build" }
    # Independent parts, so they run side by side.
    $parts = if ($ShowcaseOnly) { ,@('only') } elseif ($LayoutOnly) { @('layout','fa'), @('layout','en') }
        else { ,@('checks') + ,@('keyboard') + ,@('layout','fa') + ,@('layout','en') }
    $running = foreach ($part in $parts) {
        $log = Join-Path $qa (($part -join '-') + '.log')
        $line = '"' + $Images.TrimEnd('\') + '" ' + ($part -join ' ')
        $process = Start-Process -FilePath "$qa\out\DualSenseStudio.exe" -ArgumentList $line -PassThru -NoNewWindow -RedirectStandardOutput $log -RedirectStandardError "$log.err"
        $null = $process.Handle # or its exit code is lost
        [pscustomobject]@{ Name = $part -join ' '; Process = $process; Log = $log }
    }
    $failed = @()
    foreach ($part in $running) {
        if (-not $part.Process.WaitForExit(300000)) { taskkill /t /f /pid $part.Process.Id | Out-Null; $failed += "$($part.Name) (no end after 5 minutes)" }
        elseif ($part.Process.ExitCode -ne 0) { $failed += $part.Name }
        Get-Content -LiteralPath $part.Log -Encoding UTF8
        Get-Content -LiteralPath "$($part.Log).err" -Encoding UTF8
    }
    if ($failed) { throw "WPF regression failed: $($failed -join ', ')" }
}
finally {
    foreach ($part in $running) { if (-not $part.Process.HasExited) { taskkill /t /f /pid $part.Process.Id | Out-Null } }
    if (Test-Path $qa) { Remove-Item -Recurse -Force $qa -ErrorAction SilentlyContinue }
}
