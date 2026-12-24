import {loadFont as loadBricolage} from '@remotion/google-fonts/BricolageGrotesque';
import {loadFont as loadInter} from '@remotion/google-fonts/Inter';
import {loadFont as loadVazir} from '@remotion/google-fonts/Vazirmatn';

export const display = loadBricolage('normal', {weights: ['500', '700', '800'], subsets: ['latin']}).fontFamily;
export const body = loadInter('normal', {weights: ['400', '500', '600', '700'], subsets: ['latin']}).fontFamily;
export const persian = loadVazir('normal', {weights: ['500', '700'], subsets: ['arabic']}).fontFamily;

export const snow = '#F1F5FF';
export const muted = '#93A4C4';
export const mint = '#31E6D2';
export const violet = '#A98BFF';

export const FPS = 60;
export const LENGTH = 60;
export const W = 1920;
export const H = 1080;

// The same curves as in frames/Film.cs, so that words and stage move with the controller.
export const part = (t: number, a: number, b: number) => Math.min(1, Math.max(0, (t - a) / (b - a)));
export const ease = (t: number, a: number, b: number) => { const x = part(t, a, b); return x * x * x * (x * (x * 6 - 15) + 10); };
export const settle = (t: number, a: number, b: number) => 1 - Math.pow(1 - part(t, a, b), 4);
export const mix = (a: number, b: number, x: number) => a + (b - a) * x;
export const hit = (t: number, at: number, hold = .05, fade = .18) => t < at ? 0 : t < at + hold ? 1 : Math.exp(-(t - at - hold) / fade);
