import {loadFont as loadBricolage} from '@remotion/google-fonts/BricolageGrotesque';
import {loadFont as loadInter} from '@remotion/google-fonts/Inter';
import {loadFont as loadVazir} from '@remotion/google-fonts/Vazirmatn';

export const display = loadBricolage('normal', {weights: ['500', '700', '800'], subsets: ['latin']}).fontFamily;
export const body = loadInter('normal', {weights: ['400', '500', '600', '700'], subsets: ['latin']}).fontFamily;
export const persian = loadVazir('normal', {weights: ['500', '700'], subsets: ['arabic']}).fontFamily;

export const C = {
  night: '#060B16',
  navy: '#101827',
  panel: 'rgba(19, 30, 50, 0.78)',
  panelEdge: 'rgba(127, 216, 255, 0.16)',
  mint: '#48E9E6',
  cyan: '#6ECCFF',
  violet: '#B18AFF',
  coral: '#FF7D8E',
  text: '#EEF4FF',
  muted: '#8FA3C2',
};

export const FPS = 30;
export const W = 1920;
export const H = 1080;
export const f = (sec: number) => Math.round(sec * FPS);
