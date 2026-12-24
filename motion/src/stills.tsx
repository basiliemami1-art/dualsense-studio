import React from 'react';
import {AbsoluteFill, Img, staticFile} from 'remotion';
import {Pad, Stage, abs} from './stage';
import {body, display, mint, muted, persian, snow, violet} from './theme';

const ink = '#0B1330';
// Vazirmatn is loaded for its Persian letters only; Latin ones come from the text face.
const farsi = `${persian}, ${body}`;
const name = (size: number, color: string): React.CSSProperties => ({fontFamily: display, fontWeight: 800, fontSize: size, lineHeight: 1, letterSpacing: -size * .035, color, whiteSpace: 'nowrap'});

/** The picture at the top of the README, for light and dark pages. */
export const Banner: React.FC<{paper?: boolean; fa?: boolean}> = ({paper = false, fa = false}) => {
  const orbit = fa ? 294 : 440; // the Persian lines end at the controller
  return (
  <AbsoluteFill style={{overflow: 'hidden', background: paper
    ? 'radial-gradient(ellipse 46% 120% at 76% 50%,rgba(56,123,255,.38),transparent 100%),radial-gradient(ellipse 40% 90% at 100% 100%,rgba(130,100,255,.35),transparent 100%),linear-gradient(120deg,#FAFCFF,#E3ECFC)'
    : 'radial-gradient(ellipse 28% 74% at 76% 50%,rgba(56,123,255,.55),transparent 100%),radial-gradient(ellipse 60% 140% at 76% 50%,rgba(56,123,255,.30),transparent 100%),radial-gradient(ellipse 40% 90% at 100% 110%,rgba(124,82,255,.42),transparent 100%),linear-gradient(180deg,#0A1122,#050914)'}}>
    <svg width={1600} height={460} style={{...abs, inset: 0}}><g transform="translate(1240 250) rotate(-13)"><ellipse rx={orbit} ry={176} fill="none" stroke={paper ? '#3F6BE0' : '#5E92FF'} strokeOpacity={.45} strokeWidth={1.5}/>{[.4, 1.9, 3.1, 4.6].map((a) => <circle key={a} cx={orbit * Math.cos(a)} cy={176 * Math.sin(a)} r={3.5} fill={paper ? '#3F6BE0' : '#8FB4FF'}/>)}</g></svg>
    <Pad shot="hands" t={22.75} x={1236} y={236} scale={.45}/>
    <div style={{...abs, left: 84, top: 118, display: 'flex', alignItems: 'center', gap: 26}}><Img src={staticFile('icon.png')} width={92} height={92}/><span style={name(90, paper ? ink : snow)}>DualSense Studio</span></div>
    <div dir={fa ? 'rtl' : 'ltr'} style={{...abs, ...(fa ? {right: 664} : {left: 88}), top: 250, fontFamily: fa ? farsi : body, fontWeight: 500, fontSize: fa ? 37 : 36, lineHeight: 1.5, letterSpacing: fa ? 0 : -.9, color: paper ? '#33436B' : '#C3D2F0', whiteSpace: 'nowrap'}}>
      {fa ? <>هپتیک PS5، تریگر تطبیقی و ژیروسکوپ<br/>روی ویندوز، با کابل یا بلوتوث</> : <>PS5 haptics, adaptive triggers and gyro<br/>on Windows, over USB or Bluetooth</>}</div>
  </AbsoluteFill>
);
};

/** The still that stands for the film. */
export const Cover: React.FC<{fa?: boolean; play?: boolean}> = ({fa = false, play = true}) => (
  <AbsoluteFill style={{overflow: 'hidden'}}>
    <Stage t={22.75} x={1310} y={550} rgb="70,116,255"/>
    <Pad shot="hands" t={22.75} x={1310} y={545} scale={.92}/>
    <div style={{...abs, left: 104, top: 96, display: 'flex', alignItems: 'center', gap: 20, ...name(44, snow), letterSpacing: -1}}><Img src={staticFile('icon.png')} width={76} height={76}/>DualSense Studio</div>
    <div dir={fa ? 'rtl' : 'ltr'} style={{...abs, left: 100, top: play ? 330 : 390, ...(fa ? {fontFamily: farsi, fontWeight: 700, fontSize: 104, lineHeight: 1.5, color: snow} : name(150, snow))}}>
      {fa ? <>ساخته شده<br/>برای حس کردن</> : <>Built to<br/>be felt.</>}</div>
    {play && <div dir={fa ? 'rtl' : 'ltr'} style={{...abs, left: 104, top: 730, background: snow, color: ink, borderRadius: 90, padding: '24px 46px', display: 'flex', alignItems: 'center', gap: 22, fontSize: 38, fontFamily: fa ? farsi : body, fontWeight: 700}}>
      <svg width="32" height="36" viewBox="0 0 32 36"><path fill={ink} d="M3 2.5 30 18 3 33.500Z"/></svg>{fa ? 'تماشای فیلم' : 'Watch the film'}<span style={{fontFamily: body, color: '#4B61A4', fontWeight: 600}}>1:00</span></div>}
  </AbsoluteFill>
);

/** What a link to the repository looks like when it is shared. */
export const Social: React.FC = () => (
  <AbsoluteFill style={{overflow: 'hidden', background: 'radial-gradient(ellipse 36% 60% at 72% 50%,rgba(56,123,255,.55),transparent 100%),radial-gradient(ellipse 70% 110% at 72% 50%,rgba(56,123,255,.30),transparent 100%),radial-gradient(ellipse 50% 70% at 100% 110%,rgba(124,82,255,.40),transparent 100%),linear-gradient(180deg,#0A1122,#050914)'}}>
    <Pad shot="hands" t={22.75} x={915} y={322} scale={.585}/>
    <Img src={staticFile('icon.png')} width={84} height={84} style={{...abs, left: 66, top: 92}}/>
    <div style={{...abs, left: 62, top: 204, ...name(92, snow)}}>DualSense<br/>Studio</div>
    <div style={{...abs, left: 66, top: 420, fontFamily: body, fontWeight: 500, fontSize: 30, lineHeight: 1.5, letterSpacing: -.6, color: muted}}><span style={{color: mint}}>HD haptics</span> and <span style={{color: violet}}>adaptive triggers</span><br/>on Windows, USB or Bluetooth</div>
  </AbsoluteFill>
);
