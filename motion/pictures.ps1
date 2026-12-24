# Draws the banners, the covers, the share picture and the two README loops into site/assets. Run prepare.ps1 first.
$ErrorActionPreference = 'Stop'
$assets = Join-Path (Split-Path $PSScriptRoot -Parent) 'site\assets'
$out = Join-Path $PSScriptRoot 'out'
$bundle = Join-Path $out 'bundle'
New-Item -ItemType Directory -Force "$out\none" | Out-Null
function Assert-Done([string]$What) { if ($LASTEXITCODE) { throw "Failed: $What" } }
Push-Location $PSScriptRoot
try {
    # The pictures are linked into the bundle instead of copied. The link goes first, so that nothing can delete through it.
    if (Test-Path "$bundle\public") { [IO.Directory]::Delete("$bundle\public") }
    npx remotion bundle src/index.ts --public-dir="$out\none" --out-dir="$bundle" --log=error; Assert-Done 'bundling'
    if (Test-Path "$bundle\public") { [IO.Directory]::Delete("$bundle\public") }
    New-Item -ItemType Junction -Path "$bundle\public" -Target "$PSScriptRoot\public" | Out-Null

    $stills = [ordered]@{
        'banner-dark'     = 'Banner', '{"fa":false,"paper":false}'
        'banner-light'    = 'Banner', '{"fa":false,"paper":true}'
        'banner-fa-dark'  = 'Banner', '{"fa":true,"paper":false}'
        'banner-fa-light' = 'Banner', '{"fa":true,"paper":true}'
        'promo-readme'    = 'Cover', '{"fa":false,"play":true}'
        'promo-fa'        = 'Cover', '{"fa":true,"play":true}'
        'promo-poster'    = 'Cover', '{"fa":false,"play":false}'
        'promo-fa-poster' = 'Cover', '{"fa":true,"play":false}'
        'social-preview'  = 'Social', '{}'
    }
    foreach ($name in $stills.Keys) {
        [IO.File]::WriteAllText("$out\props.json", $stills[$name][1])
        npx remotion still $bundle $stills[$name][0] "$assets\$name.jpg" --image-format=jpeg --jpeg-quality=88 --props="$out\props.json" --log=error; Assert-Done $name
    }
    # Every third picture of the film, without captions and grain, at 20 a second.
    [IO.File]::WriteAllText("$out\props.json", '{"bare":true}')
    foreach ($loop in ('studio', '1092-1379'), ('smart', '1674-2033')) {
        npx remotion render $bundle Promo "$out\$($loop[0]).mp4" --frames=$($loop[1]) --every-nth-frame=3 --crf=10 --muted --props="$out\props.json" --log=error; Assert-Done $loop[0]
        ffmpeg -nostdin -loglevel error -y -r 20 -i "$out\$($loop[0]).mp4" -vf 'scale=960:540:flags=lanczos' -c:v libwebp_anim -quality 68 -compression_level 5 -loop 0 "$assets\$($loop[0]).webp"; Assert-Done $loop[0]
    }
}
finally {
    if (Test-Path "$bundle\public") { [IO.Directory]::Delete("$bundle\public") }
    Pop-Location
}
