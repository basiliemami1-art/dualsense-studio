import React from 'react';
import {AbsoluteFill, Img, random, staticFile} from 'remotion';
import light from './light.json';
import {H, W, ease, hit, mix, part, settle} from './theme';

export const abs: React.CSSProperties = {position: 'absolute'};

/** What the light bar and the fingers do at this moment, as frames/Program.cs wrote it down. */
export const moment = (t: number) => {
  const [r, g, b, shine, studio, left, right, pull, lx, ly, rx, ry, l2, r2, yaw, pitch, roll, lean] =
    light[Math.min(light.length - 1, Math.max(0, Math.round(t * 60)))];
  return {rgb: `${r},${g},${b}`, shine, studio, left, right, pull, lx, ly, rx, ry, l2, r2, yaw, pitch, roll, lean};
};

/** The room: dark, and lit by nothing but the controller's own light bar. */
export const Stage: React.FC<{t: number; x: number; y: number; rgb?: string; glow?: number; ring?: number}> = ({t, x, y, rgb, glow, ring = 1}) => {
  const m = moment(t);
  const c = rgb ?? m.rgb;
  const g = glow ?? Math.min(2, m.shine) * (.2 + .8 * m.studio);
  const at = `${(x / W * 100).toFixed(2)}% ${(y / H * 100).toFixed(2)}%`;
  const turn = t * .11;
  return (
    <AbsoluteFill style={{background: [
      `radial-gradient(ellipse 34% 52% at ${at}, rgba(${c},${.34 * g}), transparent 100%)`,
      `radial-gradient(ellipse 78% 96% at ${at}, rgba(${c},${.25 * g}), rgba(${c},${.09 * g}) 48%, transparent 100%)`,
      `radial-gradient(ellipse 60% 58% at 92% 108%, rgba(112,72,240,${.10 + .16 * Math.min(1, g)}), transparent 100%)`,
      `radial-gradient(ellipse 52% 46% at 2% 104%, rgba(16,140,170,${.10 * Math.min(1, g)}), transparent 100%)`,
      'linear-gradient(180deg,#070C18,#03050B)'].join(',')}}>
      {ring > 0 && <svg width={W} height={H} style={{...abs, inset: 0, opacity: ring * Math.min(1, .15 + .85 * g)}}>
        <defs><linearGradient id="orbit"><stop offset="0" stopColor={`rgb(${c})`} stopOpacity="0"/><stop offset=".5" stopColor={`rgb(${c})`} stopOpacity=".5"/><stop offset="1" stopColor="#9C82FF" stopOpacity=".1"/></linearGradient></defs>
        <g transform={`translate(${x} ${y + 30}) rotate(-13)`}>
          <ellipse rx={760} ry={318} fill="none" stroke="url(#orbit)" strokeWidth={1.6}/>
          {[0, .9, 2.3, 3.6, 5.1].map((a, i) => <circle key={i} cx={760 * Math.cos(a + turn)} cy={318 * Math.sin(a + turn)} r={i % 2 ? 2.6 : 4} fill={`rgb(${c})`} opacity={.75}/>)}
        </g>
      </svg>}
    </AbsoluteFill>
  );
};

/** A little grain: smooth dark gradients turn into steps in a compressed film without it. */
export const Grain: React.FC<{frame: number}> = ({frame}) => (
  <AbsoluteFill style={{backgroundImage: `url(${staticFile('noise.png')})`, backgroundPosition: `${Math.floor(random('x' + frame) * 256)}px ${Math.floor(random('y' + frame) * 256)}px`,
    opacity: .035, mixBlendMode: 'screen'}}/>
);

/** A wave that runs out from the controller when something hits. */
export const Shock: React.FC<{t: number; at: number; x: number; y: number; strength?: number}> = ({t, at, x, y, strength = 1}) => {
  if (t < at || t > at + 1.1) return null;
  const m = moment(t), u = settle(t, at, at + 1.05), o = Math.pow(1 - part(t, at, at + 1.05), 1.6);
  return (
    <svg width={W} height={H} style={{...abs, inset: 0}}>
      {[0, 1].map((i) => <circle key={i} cx={x} cy={y} r={mix(210, 1080 - i * 220, u)} fill="none" stroke={`rgb(${m.rgb})`} strokeWidth={mix(i ? 5 : 14, 1, u)} opacity={o * (i ? .35 : .6) * strength}/>)}
    </svg>
  );
};

const SHOTS: Record<string, [from: number, to: number, w: number, h: number]> = {
  hook: [0, 3.1, 2560, 1440], rumble: [3, 12.1, 1920, 1200], keys: [12, 14.4, 1920, 1080], live: [14.4, 17.9, 2200, 1300], hands: [17.8, 23.5, 1920, 1200],
  smart: [23.4, 26.5, 2200, 1300], trigger: [26.4, 31.2, 1920, 1080], shots: [31.2, 37.9, 1920, 1200], native: [37.8, 45.7, 1920, 1200],
  extras: [45.6, 50.8, 1920, 1200], end: [54.9, 60, 1920, 1200],
};

/** The controller as the app draws it, one picture per frame; x and y are the middle of the controller. */
export const Pad: React.FC<{shot: string; t: number; x: number; y: number; scale?: number; opacity?: number; style?: React.CSSProperties}> = ({shot, t, x, y, scale = 1, opacity = 1, style}) => {
  const [from, to, w, h] = SHOTS[shot];
  const frame = Math.min(Math.ceil(to * 60 - .5) - 1, Math.max(Math.round(from * 60), Math.round(t * 60)));
  return <Img src={staticFile(`film/${shot}-${String(frame).padStart(4, '0')}.png`)}
    style={{...abs, left: x - w / 2, top: y - h / 2, width: w, height: h, maxWidth: 'none', transform: `scale(${scale})`, opacity, ...style}}/>;
};

/** Comes in from below and leaves without a fuss. */
export const Rise: React.FC<{t: number; at: number; out?: number; from?: number; style?: React.CSSProperties; children: React.ReactNode}> = ({t, at, out = 99, from = 46, style, children}) => {
  if (t < at || t > out + .3) return null;
  const a = settle(t, at, at + .6), z = ease(t, out, out + .28);
  return <div style={{...abs, ...style, opacity: Math.min(1, part(t, at, at + .22)) * (1 - z), transform: `translateY(${(1 - a) * from - z * 18}px)`}}>{children}</div>;
};

export const flash = (t: number, at: number, most: number) => most * hit(t, at, .03, .16);
