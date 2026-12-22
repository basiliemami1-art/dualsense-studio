param([string]$Film = 'https://github.com/basiliemami1-art/dualsense-studio/releases/download/v2.1.4/dualsense-studio-tour.mp4')
$ErrorActionPreference = 'Stop'
$public = Join-Path $PSScriptRoot 'public'
New-Item -ItemType Directory -Force "$public/orbit" | Out-Null
& "$PSScriptRoot/../scripts/test-ui.ps1" -Images $public
# The interface pictures are drawn at 2x and scaled down for smooth edges.
foreach ($shot in Get-ChildItem $public -File | Where-Object Name -match '^(en|fa)-(controls|accuracy|haptics|studio)\.png$') {
    $lang, $page = $shot.BaseName -split '-'
    ffmpeg -nostdin -loglevel error -y -i $shot.FullName -vf 'scale=1540:900:flags=lanczos' -q:v 2 "$PSScriptRoot/../site/assets/screen-$page-$lang.jpg"
    if ($LASTEXITCODE) { throw "Failed to convert $($shot.Name)" }
}
Copy-Item "$PSScriptRoot/../site/assets/screen-*.jpg" $public -Force
Copy-Item "$PSScriptRoot/../src/DualSenseStudio.App/Assets/dualsense-pulse-app.png" "$public/icon.png" -Force
ffmpeg -nostdin -loglevel error -y -i $Film -map 0:a:0 -c copy "$public/tour.m4a"
if ($LASTEXITCODE) { throw 'Failed to extract soundtrack' }
