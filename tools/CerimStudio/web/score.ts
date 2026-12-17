import type { AnimationClip } from 'three';
import { timingOf } from './paths.ts';

export type Channel = 'voice' | 'ball';
export type Cue = { time: number; channel: Channel; sample: string; gain: number; pan: number; pitch: number };
export type Levels = Record<Channel, number>;
export const defaults: Levels = { voice: .74, ball: .83 };

// Source frame and intensity. The pose authoring tool uses these exact peaks.
export const shoulderBeats = [[700,.78], [725,.90], [751,1], [785,.94]] as const;
const ballTakes = ['ball1','ball2','ball4','ball3','ball2','ball1','ball3','ball4'];
const clamp = (v: number, min: number, max: number) => Math.max(min, Math.min(max, v));

export function score(clip: AnimationClip): Cue[] {
  const timeline = timingOf(clip);
  if (!timeline) return [];
  const cues: Cue[] = [];
  const track = clip.tracks.find(t => t.name === 'Basketball.position');
  const scale = clip.tracks.find(t => t.name === 'Basketball.scale');
  // Use real contact events. At a long ground hold, only the first frame hits.
  let last = -Infinity, k = 0, s = 0;
  if (track) for (const t of [...timeline.bounces].sort((a,b) => a-b)) {
    const gap = t-last;
    last = t;
    if (gap < .065 || t >= clip.duration) continue;
    while (scale && s+1 < scale.times.length && scale.times[s+1] <= t+.00001) s++;
    if (scale && scale.values[s*3] === 0) continue;
    while (k+1 < track.times.length && track.times[k+1] <= t+.0001) k++;
    const before = Math.max(0,k-2);
    const dt = track.times[k]-track.times[before];
    const speed = dt>0 ? (track.values[before*3+1]-track.values[k*3+1])/dt : 4;
    // Strength follows the incoming vertical velocity. Keep panning subtle,
    // so viewing the take from another angle still sounds natural.
    cues.push({time:t, channel:'ball', sample:ballTakes[cues.length % ballTakes.length],
      gain:clamp(.39 + .082*speed,.50,.90), pan:clamp(track.values[k*3]*.48,-.32,.32),
      pitch:clamp(.97+.009*speed,.966,1.038)});
  }
  // The same authored beats work on both the 15 s source and a baked 12 s take.
  // Generic basketball clips only get contacts, never this character's vocals.
  if (timeline.chapters.some(c => c.name === '铁山靠') || clip.name === '铁山靠') {
    const vocal = (frame:number, sample:string, gain:number) => {
      cues.push({time:frame*clip.duration/900, sample, channel:'voice', gain, pan:0, pitch:1});
    };
    // Pairs on the upward weight transfers, leaving the downbeats to the ball.
    vocal(41,'light',.44);
    vocal(91,'short',.43);
    vocal(143,'lift',.50);
    vocal(209,'low',.45);
    vocal(267,'turn',.56);
    vocal(317,'return',.59);
    vocal(403,'toss',.59);
    vocal(451,'double',.46);
    vocal(510,'catch',.54);
    vocal(581,'gather',.53);
    vocal(631,'lift',.59);
    vocal(657,'inhale',.28);
    // Begin just ahead of contact to put each syllable's attack on the shoulder.
    shoulderBeats.forEach(([frame, gain],i) => vocal(frame-[7,4,4,5][i], 'hitClosed'+(i+1), gain*.90));
    vocal(814,'release',.52);
    vocal(852,'exhale',.23);
  }
  return cues.sort((a,b) => a.time-b.time);
}
