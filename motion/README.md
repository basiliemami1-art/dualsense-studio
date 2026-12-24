# Studio tour

One minute, 1080p at 60 pictures a second. The controller is not a video of the app and not a stock model: [frames](frames/) draws it with the app's own Direct3D renderer, its own model (with a finer skin for the close-ups) and synthetic inputs. [Film.cs](frames/Film.cs) is the script of its movement, its light bar and what the fingers do. [src](src/) puts the stage, the words and the captions around it with Remotion.

| File | What it holds |
|---|---|
| [src/scenes.tsx](src/scenes.tsx) | the scenes of the film |
| [src/stills.tsx](src/stills.tsx) | README banners, play covers and the share picture |
| [src/words.json](src/words.json) | the narration with the time of every word, for the English captions |
| [src/light.json](src/light.json) | light bar colour, haptics and inputs at every moment, written by `Frames.exe light` |
| [turn.py](turn.py) | packs the turning controller of the website |
| [promo-fa.vtt](../site/assets/promo-fa.vtt) | Persian subtitles |

From this directory, on Windows with .NET 10, Node, FFmpeg and Python (numpy, scipy, Pillow and contourpy):

    npm ci
    ./prepare.ps1
    npm run studio
    npm run render
    ./pictures.ps1

`prepare.ps1` draws about 3400 pictures (4 GB in `public/film`, some four minutes), the turning controller and the interface pictures for the website, and takes the soundtrack from the published film; `-Film <file>` uses a local copy instead, and `-Only trigger,shots` draws only those shots again. `npm run render` writes `out/dualsense-studio-tour.mp4`. `pictures.ps1` writes the banners, the covers, the share picture and the two README loops into `site/assets`.
