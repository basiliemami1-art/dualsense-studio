# Studio tour

The three compositions generate the film, README banners and play covers. The model frames are rendered by the app's WPF view using synthetic inputs. Timing and English captions live in [src](src/). The Persian track is [WebVTT](../site/assets/promo-fa.vtt).

From this directory on Windows with .NET 10, Node and FFmpeg, run the following. Preparation renders 216 model frames, copies the bilingual screenshots and extracts the existing AAC soundtrack from the published film. Pass a local MP4 as the first argument to prepare.ps1 for offline use.

    ./prepare.ps1
    npm ci
    npm run studio
    npm run render

The output is out/promo.mp4. To create the Persian light-mode banner, use a JSON props file with both fa and paper set to true and run npx remotion still Banner out/banner.jpg --props=props.json.
