import React from 'react';
import {AbsoluteFill, Composition, Sequence, getInputProps, interpolate, useCurrentFrame} from 'remotion';
import {C, FPS, H, W, body} from './theme';
const clamp = {extrapolateLeft:'clamp',extrapolateRight:'clamp'} as const;
import {Shot, Banner, Cover} from './Signal';
import words from './words.json';

// ------------------------------------------------------------------ captions (word by word)
type Word = {w: string; s: number; e: number};
type Chunk = {words: Word[]; start: number; end: number};
const chunks: Chunk[] = (() => {
  const out: Chunk[] = [];
  for (const line of words.lines as {words: Word[]; end: number}[]) {
    let cur: Word[] = [];
    line.words.forEach((w, i) => {
      cur.push(w);
      const last = i === line.words.length - 1;
      const brk = /[,.]$/.test(w.w) && cur.length >= 3;
      if (last || brk || cur.length >= 8) {
        out.push({words: cur, start: cur[0].s - 0.12, end: last ? line.end + 0.35 : w.e + 0.05});
        cur = [];
      }
    });
  }
  for (let i = 0; i < out.length - 1; i++) out[i].end = Math.min(out[i].end, out[i + 1].start);
  return out;
})();

const CAPTIONS_UNTIL = 54.6;

const Captions: React.FC = () => {
  const frame = useCurrentFrame();
  const t = frame / FPS;
  if (t > CAPTIONS_UNTIL || (getInputProps() as {noCaptions?: boolean}).noCaptions) return null;
  const c = chunks.find((k) => t >= k.start && t < k.end);
  if (!c) return null;
  const o = interpolate(t, [c.start, c.start + 0.12, c.end - 0.1, c.end], [0, 1, 1, 0], clamp);
  return (
    <div style={{position: 'absolute', left: 0, right: 0, bottom: 39, display: 'flex', justifyContent: 'center', opacity: o}}>
      <div style={{padding: '12px 28px', borderRadius: 18, background: 'rgba(5, 10, 20, 0.62)', backdropFilter: 'blur(10px)', border: `1px solid rgba(110,204,255,0.12)`,
        fontFamily: body, fontWeight: 600, fontSize: 38, letterSpacing: -0.2, color: C.text, maxWidth: 1500, textAlign: 'center'}}>
        {c.words.map((w, i) => {
          const shown = t >= w.s - 0.04;
          const now = t >= w.s - 0.04 && t < w.e + 0.08;
          return (
            <span key={i} style={{color: now ? C.mint : C.text, opacity: shown ? 1 : 0.82, marginRight: 11, display: 'inline-block'}}>
              {w.w}
            </span>
          );
        })}
      </div>
    </div>
  );
};


export const Promo: React.FC = () => <AbsoluteFill style={{background:C.night}}>
  <Sequence from={0} durationInFrames={103} name="Impulse"><Shot id={0}/></Sequence>
  <Sequence from={94} durationInFrames={131} name="Rumble"><Shot id={1}/></Sequence>
  <Sequence from={216} durationInFrames={149} name="Studio"><Shot id={2}/></Sequence>
  <Sequence from={356} durationInFrames={251} name="Compatibility"><Shot id={3}/></Sequence>
  <Sequence from={598} durationInFrames={221} name="Waveforms"><Shot id={4}/></Sequence>
  <Sequence from={810} durationInFrames={138} name="Direct USB"><Shot id={5}/></Sequence>
  <Sequence from={939} durationInFrames={363} name="Wireless bridge"><Shot id={6}/></Sequence>
  <Sequence from={1293} durationInFrames={240} name="Motion"><Shot id={7}/></Sequence>
  <Sequence from={1524} durationInFrames={123} name="Edge"><Shot id={8}/></Sequence>
  <Sequence from={1638} durationInFrames={162} name="Download"><Shot id={9}/></Sequence>
  <Captions/>
</AbsoluteFill>;
export const Root: React.FC = () => <>
  <Composition id="Promo" component={Promo} durationInFrames={1800} fps={FPS} width={W} height={H} />
  <Composition id="Banner" component={Banner} durationInFrames={1} fps={FPS} width={1600} height={460} />
  <Composition id="Cover" component={Cover} durationInFrames={1} fps={FPS} width={W} height={H} />
</>;
