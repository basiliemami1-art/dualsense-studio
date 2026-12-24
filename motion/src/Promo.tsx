import React from 'react';
import {AbsoluteFill, Composition, getInputProps, useCurrentFrame} from 'remotion';
import {SCENES} from './scenes';
import {Banner, Cover, Social} from './stills';
import {Grain, moment} from './stage';
import {FPS, H, LENGTH, W, body, part, snow} from './theme';
import words from './words.json';

// ------------------------------------------------------------------ captions (word by word)
type Word = {w: string; s: number; e: number};
type Chunk = {words: Word[]; start: number; end: number};
// The first and the last line stand in the picture itself.
const chunks: Chunk[] = (() => {
  const out: Chunk[] = [];
  for (const line of words.lines.filter((l) => l.id !== 'hook' && l.id !== 'cta') as {words: Word[]; end: number}[]) {
    let cur: Word[] = [];
    line.words.forEach((w, i) => {
      cur.push(w);
      const last = i === line.words.length - 1;
      const sentence = /[.]$/.test(w.w), pause = /,$/.test(w.w) && cur.length >= 3;
      // "… you touch / lights up in 3D." breaks where a speaker would.
      if (last || sentence || pause || w.w === 'touch' || cur.length >= 9) {
        out.push({words: cur, start: cur[0].s - .10, end: last ? line.end + .35 : Math.max(w.e, w.s + .3) + .15});
        cur = [];
      }
    });
  }
  for (let i = 0; i < out.length - 1; i++) out[i].end = Math.min(out[i].end, out[i + 1].start);
  return out;
})();

const Captions: React.FC<{t: number}> = ({t}) => {
  const c = chunks.find((k) => t >= k.start && t < k.end);
  if (!c) return null;
  // The word being said takes the colour of the light bar, lightened until it reads well.
  const now = moment(t).rgb.split(',').map((v) => Math.round(Number(v) + (255 - Number(v)) * .42)).join(',');
  return (
    <div style={{position: 'absolute', left: 0, right: 0, bottom: 44, display: 'flex', justifyContent: 'center', opacity: Math.min(part(t, c.start, c.start + .1), 1 - part(t, c.end - .08, c.end))}}>
      <div style={{padding: '13px 30px 14px', borderRadius: 20, background: 'rgba(3,7,16,.66)', fontFamily: body, fontWeight: 600, fontSize: 39, letterSpacing: -.4, whiteSpace: 'nowrap'}}>
        {c.words.map((w, i) => <span key={i} style={{color: t >= w.s - .04 && t < Math.max(w.e, w.s + .18) + .05 ? `rgb(${now})` : snow, opacity: t >= w.s - .04 ? 1 : .72, marginRight: i < c.words.length - 1 ? 11 : 0}}>{w.w}</span>)}
      </div>
    </div>
  );
};

/** For the short loops in the README: --props={"bare":true} leaves out the captions and the film grain. */
const bare = Boolean((getInputProps() as {bare?: boolean}).bare);

export const Promo: React.FC = () => {
  const frame = useCurrentFrame(), t = frame / FPS;
  return <AbsoluteFill style={{background: '#03050B', overflow: 'hidden'}}>
    {SCENES.map(([from, to, Scene], i) => t >= from - 1e-6 && t < to - 1e-6 ? <Scene key={i} t={t}/> : null)}
    {!bare && <Grain frame={frame}/>}
    {!bare && <Captions t={t}/>}
  </AbsoluteFill>;
};

export const Root: React.FC = () => <>
  <Composition id="Promo" component={Promo} durationInFrames={LENGTH * FPS} fps={FPS} width={W} height={H}/>
  <Composition id="Banner" component={Banner} durationInFrames={1} fps={FPS} width={1600} height={460} defaultProps={{paper: false, fa: false}}/>
  <Composition id="Cover" component={Cover} durationInFrames={1} fps={FPS} width={W} height={H} defaultProps={{fa: false, play: true}}/>
  <Composition id="Social" component={Social} durationInFrames={1} fps={FPS} width={1280} height={640}/>
</>;
