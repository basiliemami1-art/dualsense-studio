param([string]$Film = 'https://github.com/basiliemami1-art/dualsense-studio/releases/download/v2.1.4/dualsense-studio-tour.mp4')
$ErrorActionPreference = 'Stop'
$public = Join-Path $PSScriptRoot 'public'
New-Item -ItemType Directory -Force "$public/orbit" | Out-Null
& "$PSScriptRoot/../scripts/test-ui.ps1" -Images $public
Copy-Item "$PSScriptRoot/../site/assets/screen-*.jpg" $public -Force
Copy-Item "$PSScriptRoot/../src/DualSenseStudio.App/Assets/dualsense-pulse-app.png" "$public/icon.png" -Force
ffmpeg -nostdin -loglevel error -y -i $Film -map 0:a:0 -c copy "$public/tour.m4a"
if ($LASTEXITCODE) { throw 'Failed to extract soundtrack' }
