import React from 'react';
import {AbsoluteFill, Img, staticFile} from 'remotion';
import words from './words.json';
import {Pad, Rise, Shock, Stage, abs, flash, moment} from './stage';
import {H, W, body, display, ease, hit, mint, mix, muted, part, persian, settle, snow, violet} from './theme';

type Scene = React.FC<{t: number}>;
const FIRED = [31.2, 32.4, 33.0, 33.6, 34.8, 36.0, 36.6, 37.2];
const TICKS = [47.4, 47.9, 48.4, 48.9];

const big = (size: number): React.CSSProperties => ({fontFamily: display, fontWeight: 800, fontSize: size, lineHeight: 1.0, letterSpacing: -size * .035, color: snow, whiteSpace: 'nowrap'});
const small = (size: number, color = muted): React.CSSProperties => ({fontFamily: body, fontWeight: 500, fontSize: size, lineHeight: 1.35, letterSpacing: -size * .012, color, whiteSpace: 'nowrap'});

/** The narrator's own words, each at the moment it is said. */
const Said: React.FC<{line: string; t: number; rows: number[]; style: React.CSSProperties}> = ({line, t, rows, style}) => {
  const all = words.lines.find((l) => l.id === line)!.words;
  let i = 0;
  return <div style={style}>{rows.map((n, r) => <div key={r}>{all.slice(i, i += n).map((w, k) => {
    const a = settle(t, w.s - .06, w.s + .42);
    return <span key={k} style={{display: 'inline-block', marginRight: '.26em', opacity: part(t, w.s - .06, w.s + .1), transform: `translateY(${(1 - a) * 34}px)`}}>{w.w}</span>;
  })}</div>)}</div>;
};

/** A signal, drawn from left to right. */
const Signal: React.FC<{x: number; y: number; w: number; h: number; f: (u: number) => number; color: string; width?: number; opacity?: number; fade?: 'left' | 'right' | 'both'; id: string}> =
  ({x, y, w, h, f, color, width = 4, opacity = 1, fade = 'both', id}) => {
    const n = Math.ceil(w / 3);
    const d = Array.from({length: n + 1}, (_, i) => `${i ? 'L' : 'M'}${(i / n * w).toFixed(1)} ${(h / 2 - f(i / n) * h / 2).toFixed(1)}`).join('');
    return <svg width={w} height={h} style={{...abs, left: x, top: y - h / 2, overflow: 'visible', opacity}}>
      <defs><linearGradient id={id} gradientUnits="userSpaceOnUse" x1="0" x2={w}><stop offset="0" stopColor={color} stopOpacity={fade === 'right' ? 1 : 0}/><stop offset=".25" stopColor={color}/><stop offset=".75" stopColor={color}/><stop offset="1" stopColor={color} stopOpacity={fade === 'left' ? 1 : 0}/></linearGradient></defs>
      <path d={d} fill="none" stroke={`url(#${id})`} strokeWidth={width} strokeLinejoin="round" strokeLinecap="round"/>
    </svg>;
  };

// ---- 0.0  A dark room, and a heartbeat.
const Hook: Scene = ({t}) => {
  const beat = [1.05, 1.32, 2.25, 2.52].reduce((s, h) => s + hit(t, h, .05, .12), 0);
  return <AbsoluteFill style={{opacity: ease(t, 0, .7) * (1 - .9 * ease(t, 2.88, 3.08))}}>
    <Stage t={t} x={1180} y={420} ring={0}/>
    <Pad shot="hook" t={t} x={985} y={520} scale={mix(.86, .79, part(t, 0, 3.1)) + .006 * beat}/>
    <Said line="hook" t={t} rows={[2, 2, 3]} style={{...abs, left: 112, top: 590, ...big(124)}}/>
  </AbsoluteFill>;
};

// ---- 3.0  Basic rumble: a motor that is on, or off.
const Rumble: Scene = ({t}) => {
  const on = Math.floor(t * 1.9) % 2 === 0 ? 1 : .0;
  const gone = 1 - ease(t, 6.35, 7.05);
  return <AbsoluteFill style={{opacity: ease(t, 2.98, 3.35)}}>
    <Stage t={t} x={1330} y={540} rgb="112,128,160" glow={.42 * gone * moment(t).studio} ring={.35 * gone}/>
    <Pad shot="rumble" t={t} x={1330 + 2.2 * on * Math.sin(t * 190) * part(t, 3.8, 4.2) * gone} y={540} scale={.82}/>
    <div style={{opacity: gone}}>
      <Rise t={t} at={5.3} style={{left: 112, top: 350, ...big(132), color: '#A9B4C9'}}>Basic<br/>rumble.</Rise>
      <Signal id="motor" x={112} y={730} w={640} h={96} color="#66748F" width={5} opacity={ease(t, 3.7, 4.3)}
        f={(u) => { const k = u * 5.6 + t * 1.9; return k % 2 < 1 ? (Math.floor(k * 14) % 2 ? .9 : -.9) : 0; }}/>
    </div>
  </AbsoluteFill>;
};

const Usb = () => <svg width="44" height="44" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="1.7" strokeLinecap="round" strokeLinejoin="round"><path d="M12 20V4m0 0-2.4 3h4.8L12 4ZM12 16l-5-3v-2.4M12 13.4l5-3V8"/><circle cx="12" cy="20.4" r="1.7" fill="currentColor"/><circle cx="7" cy="9.4" r="1.2" fill="currentColor"/><path d="M15.9 5.9h2.2V8h-2.2z" fill="currentColor"/></svg>;
const Blue = () => <svg width="44" height="44" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="1.8" strokeLinecap="round" strokeLinejoin="round"><path d="m7 7.5 10 9-5 4.5V3l5 4.5-10 9"/></svg>;
const Link: React.FC<{t: number; at: number; x: number; icon: React.ReactNode; children: React.ReactNode}> = ({t, at, x, icon, children}) => {
  const m = moment(t);
  return <Rise t={t} at={at} style={{left: x, top: 800, display: 'flex', alignItems: 'center', gap: 14, ...small(42, snow), fontWeight: 600}}>
    <span style={{display: 'flex', color: `rgb(${m.rgb})`, filter: `drop-shadow(0 0 ${12 + 26 * hit(t, at, .1, .3)}px rgba(${m.rgb},.9))`}}>{icon}</span>{children}</Rise>;
};

// ---- 7.2  The light comes on.
const Intro: Scene = ({t}) => {
  const m = moment(t), x = 1330 + 80 * settle(t, 7.2, 8.6), s = mix(.82, .79, settle(t, 7.2, 8.6));
  return <AbsoluteFill>
    <Stage t={t} x={x} y={540} ring={settle(t, 7.2, 8.6)}/>
    <Shock t={t} at={7.2} x={x} y={540} strength={1.3}/>
    <Pad shot="rumble" t={t} x={x} y={540} scale={s}/>
    <Rise t={t} at={7.3} style={{left: 112, top: 196}}><Img src={staticFile('icon.png')} width={116} height={116}/></Rise>
    <Rise t={t} at={7.5} style={{left: 106, top: 350, ...big(144)}}>DualSense</Rise>
    <Rise t={t} at={8.02} style={{left: 106, top: 492, ...big(144)}}>Studio</Rise>
    <Signal id="hdl" x={112} y={724} w={640} h={104} color={mint} width={4} opacity={ease(t, 8.5, 9.1)}
      f={(u) => .55 * Math.sin(u * 21 - t * 9) * (.35 + .65 * Math.sin(u * 5 + t * 1.6) ** 2) + .22 * Math.sin(u * 96 - t * 23) * Math.sin(u * 9 - t * 2) ** 2}/>
    <Signal id="hdr" x={112} y={724} w={640} h={104} color={violet} width={3} opacity={.85 * ease(t, 8.7, 9.3)}
      f={(u) => .42 * Math.sin(u * 58 - t * 17) * (.2 + .8 * Math.sin(u * 7 - t * 2.1) ** 2)}/>
    <Link t={t} at={9.8} x={112} icon={<Usb/>}>USB</Link>
    <Link t={t} at={10.9} x={320} icon={<Blue/>}>Bluetooth</Link>
    <AbsoluteFill style={{background: `rgba(${m.rgb},1)`, mixBlendMode: 'screen', opacity: flash(t, 7.2, .55)}}/>
  </AbsoluteFill>;
};

// ---- 12.0  Every key in its own colour.
const KEYS: [number, string][] = [[12, '56,150,255'], [12.6, '255,82,96'], [13.2, '52,226,150'], [13.5, '255,120,200'], [13.8, '56,150,255'], [13.95, '255,82,96'], [14.1, '52,226,150'], [14.25, '255,120,200']];
const Keys: Scene = ({t}) => {
  const [at, rgb] = [...KEYS].reverse().find(([k]) => t >= k) ?? KEYS[0];
  const kick = hit(t, at, .06, .22);
  return <AbsoluteFill>
    <Stage t={t} x={1500} y={430} rgb={rgb} glow={.75 + 1.1 * kick} ring={0}/>
    <Pad shot="keys" t={t} x={960} y={540} scale={1.0 + .012 * hit(t, at, .02, .10)}/>
    <AbsoluteFill style={{background: `radial-gradient(circle at 70% 45%, rgba(${rgb},.5), transparent 60%)`, mixBlendMode: 'screen', opacity: .30 * kick}}/>
  </AbsoluteFill>;
};

const Bar: React.FC<{x: number; name: string; value: number; color: string; end?: boolean}> = ({x, name, value, color, end}) => (
  <div style={{...abs, left: x, top: 150, width: 470}}>
    <div style={{...small(34, color), fontWeight: 600, textAlign: end ? 'right' : 'left', fontVariantNumeric: 'tabular-nums'}}>{name}&nbsp; {Math.round(value * 100)}%</div>
    <div style={{marginTop: 12, height: 9, borderRadius: 9, background: 'rgba(120,145,190,.22)'}}><div style={{height: 9, borderRadius: 9, width: `${value * 100}%`, background: color, boxShadow: `0 0 22px ${color}`}}/></div>
  </div>
);
const Stick: React.FC<{x: number; y: number; dx: number; dy: number; color: string}> = ({x, y, dx, dy, color}) => (
  <svg width={300} height={300} viewBox="-150 -150 300 300" style={{...abs, left: x - 150, top: y - 150}}>
    <circle r={118} fill="rgba(9,16,32,.55)" stroke={color} strokeOpacity={.5} strokeWidth={2.5}/><path d="M-118 0H118M0-118V118" stroke={color} strokeOpacity={.16} strokeWidth={2}/>
    <path d={`M0 0L${dx * 118} ${-dy * 118}`} stroke={color} strokeWidth={5} strokeLinecap="round"/><circle cx={dx * 118} cy={-dy * 118} r={15} fill={color} style={{filter: `drop-shadow(0 0 14px ${color})`}}/>
  </svg>
);

// ---- 14.4  The live view.
const Live: Scene = ({t}) => {
  const m = moment(t), away = -1500 * Math.pow(part(t, 17.5, 17.84), 3), o = ease(t, 14.4, 14.75);
  return <AbsoluteFill style={{opacity: 1}}>
    <Stage t={t} x={960} y={560}/>
    <div style={{...abs, inset: 0, transform: `translateX(${away}px)`}}>
      <Pad shot="live" t={t} x={960} y={560} scale={.71}/>
      <div style={{opacity: o}}>
        <Bar x={112} name="L2" value={m.l2} color={mint}/><Bar x={W - 112 - 470} name="R2" value={m.r2} color={violet} end/>
        <Stick x={246} y={610} dx={m.lx} dy={m.ly} color={mint}/><Stick x={W - 246} y={610} dx={m.rx} dy={m.ry} color={violet}/>
      </div>
    </div>
  </AbsoluteFill>;
};

// ---- 17.8  One actuator in each hand.
const Hands: Scene = ({t}) => {
  const m = moment(t), come = 1500 * (1 - settle(t, 17.78, 18.5));
  const low = (u: number) => Math.sin(u * 14 - t * 13) * m.left * .8;
  const high = (u: number) => Math.sin(u * 44 + t * 30) * m.right * .55;
  return <AbsoluteFill>
    <Stage t={t} x={960} y={550}/>
    <div style={{...abs, inset: 0, transform: `translateX(${come}px)`}}>
      <Signal id="low" x={-20} y={720} w={640} h={190} color={mint} width={7} fade="left" f={low} opacity={.25 + .75 * m.left}/>
      <Signal id="low2" x={-20} y={720} w={640} h={190} color={mint} width={2.5} fade="left" f={(u) => low(u + .09) * .6} opacity={.5 * m.left}/>
      <Signal id="high" x={1300} y={720} w={640} h={190} color={violet} width={6} fade="right" f={high} opacity={.25 + .75 * m.right}/>
      <Signal id="high2" x={1300} y={720} w={640} h={190} color={violet} width={2.5} fade="right" f={(u) => high(u + .03) * .6} opacity={.5 * m.right}/>
      <Pad shot="hands" t={t} x={960} y={550} scale={.82}/>
    </div>
    <Rise t={t} at={18.3} style={{left: 112, top: 330}}><div style={{...big(104), color: mint, opacity: .45 + .55 * m.left}}>85 Hz</div><div style={{...small(36), marginTop: 14}}>left hand</div></Rise>
    <Rise t={t} at={20.3} style={{right: 112, top: 330, textAlign: 'right'}}><div style={{...big(104), color: '#BBA4FF', opacity: .45 + .55 * m.right}}>238 Hz</div><div style={{...small(36), marginTop: 14}}>right hand</div></Rise>
  </AbsoluteFill>;
};

const Bolt: React.FC<{size: number}> = ({size}) => <svg width={size} height={size} viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="1.7" strokeLinejoin="round"><path d="M13.2 2.8 5.5 13.6h5.3l-1.3 7.6 8.9-11.6h-5.6l2.4-6.8z"/></svg>;

// ---- 23.4  Smart haptics, and the way down to the trigger.
const Smart: Scene = ({t}) => {
  const m = moment(t), on = ease(t, 25.86, 26.06), push = ease(t, 25.75, 26.5);
  // The next shot looks at a point up and to the right of the middle, one and a half times as near.
  const near = mix(.80, 400 / 262, push), x = mix(1440, 960 - 90, push), y = mix(560, 540 + 590, push);
  return <AbsoluteFill>
    <Stage t={t} x={mix(1390, 1500, push)} y={mix(550, 380, push)} ring={1 - push}/>
    <Pad shot="smart" t={t} x={x} y={y} scale={near}/>
    <Rise t={t} at={23.45} out={26.2} style={{left: 112, top: 356}}>
      <div style={{position: 'relative', width: 656, height: 132, borderRadius: 32, overflow: 'hidden', background: 'rgba(24,34,56,.92)', boxShadow: `0 0 ${90 * on}px rgba(${m.rgb},${.55 * on}), inset 0 0 0 2px rgba(255,255,255,.08)`}}>
        <div style={{...abs, inset: 0, background: 'linear-gradient(100deg,#FFA03D,#FF5A2E)', opacity: on}}/>
        <div style={{...abs, inset: 0, display: 'flex', alignItems: 'center', padding: '0 32px', gap: 20, color: snow}}>
          <Bolt size={54}/><span style={{...big(54), letterSpacing: -1.3, flex: 1}}>Smart haptics</span>
          <span style={{position: 'relative', width: 108, height: 60, borderRadius: 40, background: `rgba(255,255,255,${.16 + .30 * on})`}}><span style={{...abs, top: 7, left: 7 + 48 * on, width: 46, height: 46, borderRadius: 40, background: '#fff', boxShadow: '0 4px 14px #0006'}}/></span>
        </div>
      </div>
    </Rise>
    <Rise t={t} at={23.8} out={26.2} style={{left: 118, top: 522, ...small(35, '#D8C9BE')}}>One switch. Off until you turn it on.</Rise>
  </AbsoluteFill>;
};

// ---- 26.4  The trigger: free, stiff, and then it breaks.
const force = (p: number) => p < .4 ? .10 + .10 * p / .4 : p < .62 ? .20 + .72 * Math.pow((p - .4) / .22, 1.35) : p < .655 ? mix(.92, .07, (p - .62) / .035) : .07 + .05 * (p - .655) / .345;
const Trigger: Scene = ({t}) => {
  const m = moment(t), w = 800, h = 380, p = Math.max(.004, m.pull);
  const curve = (to: number) => Array.from({length: 161}, (_, i) => i / 160 * to).map((u, i) => `${i ? 'L' : 'M'}${(u * w).toFixed(1)} ${(h - force(u) * h).toFixed(1)}`).join('');
  const tense = part(p, .4, .62) * (p < .625 ? 1 : 0);
  const shake = tense * 2.2 * Math.sin(t * 75);
  return <AbsoluteFill>
    <Stage t={t} x={1500} y={380} ring={0}/>
    <Pad shot="trigger" t={t} x={960 + shake} y={540 - shake * .5}/>
    <AbsoluteFill style={{background: 'linear-gradient(100deg,rgba(4,6,12,.80),rgba(4,6,12,.45) 42%,transparent 62%)'}}/>
    <Rise t={t} at={26.75} style={{left: 112, top: 150, width: w, height: h + 90}}>
      <svg width={w} height={h + 80} style={{overflow: 'visible'}}>
        <defs><linearGradient id="under" x1="0" y1="0" x2="0" y2="1"><stop offset="0" stopColor={`rgb(${m.rgb})`} stopOpacity=".45"/><stop offset="1" stopColor={`rgb(${m.rgb})`} stopOpacity="0"/></linearGradient></defs>
        {[.25, .5, .75, 1].map((k) => <path key={k} d={`M0 ${h - k * h}H${w}`} stroke="rgba(160,180,220,.10)" strokeWidth={2}/>)}
        <path d={`M0 ${h}H${w}`} stroke="rgba(160,180,220,.35)" strokeWidth={2.5}/>
        <path d={curve(1)} fill="none" stroke="rgba(200,214,240,.55)" strokeWidth={4} strokeDasharray="2 13" strokeLinecap="round"/>
        <path d={`${curve(p)}L${(p * w).toFixed(1)} ${h}L0 ${h}Z`} fill="url(#under)"/>
        <path d={curve(p)} fill="none" stroke={`rgb(${m.rgb})`} strokeWidth={8} strokeLinecap="round" strokeLinejoin="round" style={{filter: `drop-shadow(0 0 ${10 + 18 * tense}px rgba(${m.rgb},.9))`}}/>
        <circle cx={p * w} cy={h - force(p) * h} r={17 + 5 * tense} fill="#FFF4EA" style={{filter: `drop-shadow(0 0 22px rgb(${m.rgb}))`}}/>
        <text x={0} y={h + 52} fill={muted} fontFamily={body} fontSize={32} fontWeight={500}>Trigger travel</text>
        <text x={w} y={h + 52} fill={snow} fontFamily={body} fontSize={32} fontWeight={600} textAnchor="end" style={{fontVariantNumeric: 'tabular-nums'}}>{Math.round(p * 100)}%</text>
        <text x={0} y={-28} fill={muted} fontFamily={body} fontSize={32} fontWeight={500}>Resistance</text>
      </svg>
    </Rise>
  </AbsoluteFill>;
};

const Icon: React.FC<{kind: number}> = ({kind}) => <svg width={52} height={52} viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="1.7" strokeLinecap="round" strokeLinejoin="round">
  {kind === 0 ? <><rect x="2.5" y="5" width="19" height="14" rx="5"/><text x="12" y="15.4" textAnchor="middle" fontFamily={body} fontSize="9.4" fontWeight={700} fill="currentColor" stroke="none">R2</text></> : kind === 1 ? <path d="M9 4h6a2 2 0 0 1 2 2v12a2 2 0 0 1-2 2H9a2 2 0 0 1-2-2V6a2 2 0 0 1 2-2ZM3.8 8.500v7M1.5 10v4M20.2 8.500v7M22.5 10v4"/> : <path d="M4 9.500v5h3.500L12 18.500v-13L7.5 9.500zM15.5 9a4.2 4.2 0 0 1 0 6M18.2 6.500a8 8 0 0 1 0 11"/>}
</svg>;

// ---- 31.2  One shot, one push; and the three things it is told from.
const CLUES: [string, number][] = [['Your fire button', 34.6], ['The game’s rumble', 35.6], ['The game’s sound', 36.5]];
const PULSES: [number, number][] = [[0, 34.8], [1, 36.0], [0, 36.6], [1, 36.6], [0, 37.2], [1, 37.2], [2, 37.2]];
const Shots: Scene = ({t}) => {
  const m = moment(t), x = 1330, y = 550, kick = FIRED.reduce((s, f) => s + hit(t, f, .02, .09), 0);
  const lineY = (i: number) => 372 + i * 128;
  const path = (i: number) => [[640, lineY(i)], [860, lineY(i)], [900, mix(lineY(i), y, .8)], [1110, y - 20]];
  const along = (i: number, u: number) => { const [a, b, c, d] = path(i), v = 1 - u; return [0, 1].map((k) => v * v * v * a[k] + 3 * v * v * u * b[k] + 3 * v * u * u * c[k] + u * u * u * d[k]); };
  const out = part(t, 34.0, 34.2);
  return <AbsoluteFill style={{transform: `translate(${-9 * kick}px,${5 * kick}px) scale(${1 + .006 * kick})`}}>
    <Stage t={t} x={x} y={y}/>
    {FIRED.map((f) => <Shock key={f} t={t} at={f} x={x} y={y} strength={f === 31.2 || f === 37.2 ? 1.25 : .8}/>)}
    {out > 0 && <svg width={W} height={H} style={{...abs, inset: 0}}>
      {CLUES.map(([, at], i) => { const [a, b, c, d] = path(i); return <path key={i} d={`M${a}C${b} ${c} ${d}`} fill="none" stroke={`rgb(${m.rgb})`} strokeWidth={3} opacity={.12 + .38 * part(t, at, at + .3)} pathLength={1} strokeDasharray={1} strokeDashoffset={1 - ease(t, 34.1, 34.7)}/>; })}
      {PULSES.map(([i, at], k) => { const u = part(t, at - .34, at); if (u <= 0 || u >= 1) return null; const [px, py] = along(i, u * u * (3 - 2 * u)); return <circle key={k} cx={px} cy={py} r={13} fill="#FFF3E8" style={{filter: `drop-shadow(0 0 18px rgb(${m.rgb}))`}}/>; })}
    </svg>}
    <Pad shot="shots" t={t} x={x} y={y} scale={.82}/>
    <Rise t={t} at={31.95} out={33.75} style={{left: 108, top: 382, ...big(146)}}>One shot.</Rise>
    <Rise t={t} at={32.55} out={33.75} style={{left: 108, top: 530, ...big(146), color: `rgb(${m.rgb})`}}>One push.</Rise>
    {CLUES.map(([name, at], i) => { const lit = part(t, at, at + .16); return <Rise key={name} t={t} at={34.05 + i * .1} style={{left: 112, top: lineY(i) - 46, height: 92, width: 520, borderRadius: 26, display: 'flex', alignItems: 'center', gap: 22, paddingLeft: 28, boxSizing: 'border-box',
      background: `rgba(${lit > 0 ? m.rgb : '30,42,68'},${.55 + .1 * (1 - lit) - .25 * lit})`, boxShadow: `inset 0 0 0 2px rgba(${m.rgb},${.12 + .7 * lit})`, color: snow}}>
      <Icon kind={i}/><span style={{...small(40, snow), fontWeight: 600, opacity: .55 + .45 * lit}}>{name}</span></Rise>; })}
    <Rise t={t} at={34.5} style={{left: 116, top: 742, ...small(30)}}>It guesses, so now and then it can miss a shot.</Rise>
    <AbsoluteFill style={{background: `rgb(${m.rgb})`, mixBlendMode: 'screen', opacity: flash(t, 31.2, .5) + flash(t, 37.2, .16)}}/>
  </AbsoluteFill>;
};

// ---- 37.8  Native mode: a cable, or a virtual one.
const Cable: React.FC<{x: number; y: number}> = ({x, y}) => (
  <svg width={260} height={Math.max(1, y + 40)} style={{...abs, left: x - 130, top: 0, overflow: 'hidden'}}>
    <defs><linearGradient id="plug" x1="0" x2="1"><stop offset="0" stopColor="#1B2233"/><stop offset=".3" stopColor="#4A556E"/><stop offset=".55" stopColor="#2A3347"/><stop offset="1" stopColor="#0E1320"/></linearGradient>
      <linearGradient id="metal" x1="0" x2="1"><stop offset="0" stopColor="#7C8798"/><stop offset=".35" stopColor="#F2F5FA"/><stop offset="1" stopColor="#8792A5"/></linearGradient></defs>
    <path d={`M130 ${y - 150}C130 ${y - 330} 178 ${y - 470} 148 ${y - 900}`} stroke="url(#plug)" strokeWidth={25} fill="none"/>
    <path d={`M130 ${y - 150}V${y - 190}`} stroke="#232C40" strokeWidth={38} strokeLinecap="round"/>
    <rect x={83} y={y - 150} width={94} height={124} rx={20} fill="url(#plug)"/>
    <rect x={99} y={y - 28} width={62} height={34} rx={7} fill="url(#metal)"/>
  </svg>
);
const Native: Scene = ({t}) => {
  const m = moment(t), split = ease(t, 42.45, 43.6), x = mix(1370, 1400, split), y = 555;
  const port = y - 283, plug = t < 41.77 ? mix(-420, port, Math.pow(part(t, 40.9, 41.77), 2.2)) : port - 900 * Math.pow(part(t, 42.33, 42.85), 2);
  const jolt = 9 * hit(t, 41.78, .02, .08);
  const ghost = ease(t, 43.2, 44.3), gx = 545;
  return <AbsoluteFill>
    <Stage t={t} x={mix(1370, 1180, split)} y={y} ring={1 - split}/>
    <Shock t={t} at={41.78} x={x} y={port + 60} strength={.6}/>
    <Pad shot="native" t={t} x={x} y={y + jolt} scale={.82}/>
    {t > 40.8 && t < 42.9 && <div style={{...abs, left: 0, top: 0, width: W, height: port + 4 + jolt, overflow: 'hidden'}}><Cable x={x} y={plug + jolt}/></div>}
    <Rise t={t} at={38.2} out={42.3} style={{left: 108, top: 370, ...big(146)}}>Native<br/>mode</Rise>
    <Rise t={t} at={39.1} out={42.3} style={{left: 116, top: 690, ...small(40)}}>The game itself drives<br/>the triggers and haptics.</Rise>
    {ghost > 0 && <>
      <Pad shot="native" t={t} x={gx} y={y} scale={.82} style={{opacity: .62, filter: `grayscale(1) brightness(1.25) drop-shadow(0 0 26px rgba(${m.rgb},.8))`,
        maskImage: `repeating-linear-gradient(0deg,#000 0 5px,rgba(0,0,0,.35) 5px 8px),linear-gradient(0deg,#000 ${ghost * 104 - 4}%,transparent ${ghost * 104}%)`, maskComposite: 'intersect', WebkitMaskComposite: 'source-in'}}/>
      <svg width={W} height={H} style={{...abs, inset: 0}}>
        {Array.from({length: 7}, (_, i) => { const u = (t * .85 + i / 7) % 1; return <circle key={i} cx={mix(905, 1050, u)} cy={y - 34 - 26 * Math.sin(u * Math.PI)} r={8} fill={i % 2 ? violet : mint} opacity={ghost * Math.sin(u * Math.PI)}/>; })}
        {Array.from({length: 5}, (_, i) => { const u = (t * .7 + i / 5) % 1; return <circle key={i} cx={mix(1050, 905, u)} cy={y + 34 + 26 * Math.sin(u * Math.PI)} r={6} fill={snow} opacity={.8 * ghost * Math.sin(u * Math.PI)}/>; })}
      </svg>
      <Rise t={t} at={43.5} style={{left: gx - 400, width: 800, textAlign: 'center', top: 132}}><div style={{...big(60), letterSpacing: -1.5}}>Virtual USB controller</div><div style={{...small(36), marginTop: 12}}>what the game sees</div></Rise>
      <Rise t={t} at={43.1} style={{left: 1000, width: 800, textAlign: 'center', top: 132}}><div style={{...big(60), letterSpacing: -1.5}}>Your DualSense</div><div style={{...small(36), marginTop: 12}}>over Bluetooth</div></Rise>
    </>}
  </AbsoluteFill>;
};

// ---- 45.6  Gyro, Edge profiles, emulators.
const Extras: Scene = ({t}) => {
  const m = moment(t), x = 1370, y = 550, n = TICKS.filter((k) => t >= k).length, kick = TICKS.reduce((s, k) => s + hit(t, k, .03, .14), 0);
  const ax = m.roll * 9 + m.yaw * 4, ay = -m.lean * 11;
  return <AbsoluteFill>
    <Stage t={t} x={x} y={y}/>
    {TICKS.map((k) => <Shock key={k} t={t} at={k} x={x} y={y} strength={.5}/>)}
    <Pad shot="extras" t={t} x={x} y={y} scale={.82}/>
    {t < 47.7 && <>
      <Rise t={t} at={45.75} out={47.15} style={{left: 108, top: 210, ...big(118)}}>Gyro aiming</Rise>
      <Rise t={t} at={45.8} out={47.15} from={20} style={{left: 180, top: 400}}>
        <svg width={520} height={440} viewBox="-260 -220 520 440">
          <circle r={196} fill="rgba(8,14,28,.5)" stroke={`rgba(${m.rgb},.45)`} strokeWidth={2.5}/><circle r={104} fill="none" stroke={`rgba(${m.rgb},.25)`} strokeWidth={2}/>
          <g transform={`translate(${ax} ${ay})`} stroke={snow} strokeWidth={5} strokeLinecap="round"><circle r={34} fill="none"/><path d="M0-58V-22M0 22V58M-58 0H-22M22 0H58"/><circle r={4} fill={snow}/></g>
        </svg>
      </Rise></>}
    {n > 0 && t < 49.2 && <>
      <Rise t={t} at={47.38} out={48.98} from={20} style={{left: 108, top: 280, ...small(46, snow), fontWeight: 600}}>DualSense Edge profile</Rise>
      <div style={{...abs, left: 100, top: 330, ...big(430), letterSpacing: -10, color: `rgb(${m.rgb})`, opacity: 1 - ease(t, 48.98, 49.18), transform: `scale(${1 + .05 * kick})`, transformOrigin: '10% 60%'}}>{n}</div>
    </>}
    <Rise t={t} at={49.12} style={{left: 108, top: 280, ...big(126)}}>Motion for<br/>emulators</Rise>
    {t > 49.1 && [0, 1, 2].map((i) => <Signal key={i} id={'axis' + i} x={112} y={640 + i * 74} w={700} h={84} color={[mint, snow, violet][i]} width={4} opacity={ease(t, 49.2, 49.6) * (i === 1 ? .7 : 1)}
      f={(u) => .8 * Math.sin(u * (8 + 3 * i) + t * (6 + i) + i * 1.7) * (.5 + .5 * Math.sin(u * 3.1 + t * 1.3 + i))}/>)}
  </AbsoluteFill>;
};

// ---- 50.6  The same window, both ways round.
const Window: React.FC<{name: string; x: number; y: number; w: number; tilt: number; o: number}> = ({name, x, y, w, tilt, o}) => (
  <Img src={staticFile(name + '.png')} style={{...abs, left: x, top: y, width: w, borderRadius: 16, opacity: o, transform: `perspective(2600px) rotateY(${tilt}deg)`, boxShadow: '0 0 0 1.5px rgba(150,180,255,.22), 0 50px 110px rgba(0,0,0,.6)'}}/>
);
const Languages: Scene = ({t}) => {
  const a = settle(t, 50.6, 51.6), b = settle(t, 50.85, 51.85), slow = part(t, 50.6, 55);
  return <AbsoluteFill>
    <Stage t={t} x={960} y={600} rgb="70,120,255" glow={.95} ring={0}/>
    <Window name="en-controls" x={mix(-700, 18, a) + 12 * slow} y={278} w={934} tilt={mix(26, 9, a) - 3 * slow} o={part(t, 50.6, 50.8)}/>
    <Window name="fa-controls" x={mix(1720, 968, b) - 12 * slow} y={278} w={934} tilt={-mix(26, 9, b) + 3 * slow} o={part(t, 50.85, 51.05)}/>
    <Rise t={t} at={51.98} style={{left: 74, top: 132, width: 860, textAlign: 'center', ...big(92)}}>English</Rise>
    <Rise t={t} at={52.64} style={{left: 986, top: 112, width: 860, textAlign: 'center', ...big(88), fontFamily: persian, fontWeight: 700, letterSpacing: 0, lineHeight: 1.4}}><span dir="rtl">فارسی</span></Rise>
  </AbsoluteFill>;
};

// ---- 54.9  Where to get it.
const End: Scene = ({t}) => {
  const m = moment(t), x = 1420, y = 540;
  return <AbsoluteFill style={{opacity: 1 - ease(t, 59.55, 59.98)}}>
    <Stage t={t} x={x} y={y}/>
    <Shock t={t} at={55.2} x={x} y={y} strength={1.2}/>
    <Pad shot="end" t={t} x={x} y={y} scale={.78} opacity={part(t, 54.9, 55.1)}/>
    <Rise t={t} at={55.2} style={{left: 112, top: 176}}><Img src={staticFile('icon.png')} width={116} height={116}/></Rise>
    <Rise t={t} at={55.5} style={{left: 106, top: 330, ...big(144)}}>DualSense</Rise>
    <Rise t={t} at={56.0} style={{left: 106, top: 472, ...big(144)}}>Studio</Rise>
    <Rise t={t} at={57.05} style={{left: 114, top: 664, ...small(42, snow), fontWeight: 600}}>Free and open source, for Windows</Rise>
    <Rise t={t} at={57.95} style={{left: 114, top: 740, ...small(32, `rgb(${m.rgb.split(',').map((v) => Math.round(mix(Number(v), 255, .45))).join(',')})`), fontWeight: 600}}>github.com/basiliemami1-art/dualsense-studio</Rise>
    <AbsoluteFill style={{background: `rgb(${m.rgb})`, mixBlendMode: 'screen', opacity: flash(t, 55.2, .35)}}/>
  </AbsoluteFill>;
};

export const SCENES: [from: number, to: number, scene: Scene][] = [
  [0, 3.1, Hook], [2.98, 7.2, Rumble], [7.2, 12, Intro], [12, 14.4, Keys], [14.4, 17.84, Live], [17.78, 23.4, Hands], [23.4, 26.48, Smart], [26.4, 31.2, Trigger],
  [31.2, 37.8, Shots], [37.8, 45.6, Native], [45.6, 50.6, Extras], [50.6, 54.9, Languages], [54.9, 60, End],
];
