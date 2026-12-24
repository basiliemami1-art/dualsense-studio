# Makes everything the film, the banners and the website need: the controller's pictures (about 3400, 4 GB), the
# interface pictures and the soundtrack. -Only <name...> makes just some of the shots again.
param([string]$Film = 'https://github.com/basiliemami1-art/dualsense-studio/releases/download/v2.3.0/dualsense-studio-tour.mp4', [string[]]$Only = @())
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$public = Join-Path $PSScriptRoot 'public'
$frames = Join-Path $root 'artifacts\frames'
$assets = Join-Path $root 'site\assets'
function Assert-Done([string]$What) { if ($LASTEXITCODE) { throw "Failed: $What" } }
New-Item -ItemType Directory -Force "$public\film", $frames, "$frames\spin" | Out-Null

# The controller, drawn by the app's own renderer with a finer skin.
python "$root\scripts\build-pad-model.py" --fine "$frames\pad.model"; Assert-Done 'the fine model'
dotnet build "$PSScriptRoot\frames\Frames.csproj" -c Release -v q --nologo; Assert-Done 'building the renderer'
$draw = "$frames\bin\Release\net10.0-windows10.0.19041.0\Frames.exe"
& $draw light "$PSScriptRoot\src\light.json"; Assert-Done 'the light'
& $draw film "$public\film" 1 @Only; Assert-Done 'the shots'
if ($Only) { return }

# Once round for the website, where the page gives the light bar its colour.
& $draw spin "$frames\spin" 72 880 690 119; Assert-Done 'the turning controller'
python "$PSScriptRoot\turn.py" "$frames\spin" $assets 800; Assert-Done 'packing the turning controller'

# The interface, drawn at twice its size and scaled down for smooth edges.
& "$root\scripts\test-ui.ps1" -Images "$frames\show" -ShowcaseOnly
foreach ($shot in Get-ChildItem "$frames\show" -File | Where-Object Name -match '^(en|fa)-(controls|accuracy|haptics|studio|smart)\.png$') {
    $lang, $page = $shot.BaseName -split '-'
    ffmpeg -nostdin -loglevel error -y -i $shot.FullName -vf 'scale=1540:900:flags=lanczos' -q:v 2 "$assets\screen-$page-$lang.jpg"
    Assert-Done $shot.Name
}
Copy-Item "$frames\show\en-controls.png", "$frames\show\fa-controls.png" $public -Force
Copy-Item "$root\src\DualSenseStudio.App\Assets\dualsense-pulse-app.png" "$public\icon.png" -Force
ffmpeg -nostdin -loglevel error -y -f lavfi -i "nullsrc=s=256x256,geq=lum='random(1)*255':cb=128:cr=128" -frames:v 1 "$public\noise.png"; Assert-Done 'the grain'
ffmpeg -nostdin -loglevel error -y -i $Film -map 0:a:0 -c copy "$public\tour.m4a"; Assert-Done 'the soundtrack'
