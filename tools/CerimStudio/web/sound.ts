import { defaults, type Channel, type Cue, type Levels } from './score.ts';

type Samples = Map<string, AudioBuffer>;
type Output = Record<Channel, GainNode>;
const channels = ['voice','ball'] as const;

async function load(ctx: BaseAudioContext, cues: Cue[], samples: Samples) {
  const keys = [...new Set(cues.map(c => c.sample))].filter(k => !samples.has(k));
  await Promise.all(keys.map(async key => {
    const res = await fetch('/sound/'+key+'.wav');
    if (!res.ok || res.headers.get('content-type')?.includes('text/html'))
      throw new Error('缺少本地音效，请运行 npm run studio:sound。');
    samples.set(key, await ctx.decodeAudioData(await res.arrayBuffer()));
  }));
}

function buses(ctx: BaseAudioContext, destination: AudioNode, levels: Levels) {
  const out = { voice: ctx.createGain(), ball: ctx.createGain() };
  for (const key of channels) {
    out[key].gain.value = levels[key];
    out[key].connect(destination);
  }
  return out;
}

function emit(ctx: BaseAudioContext, output: Output, buffer: AudioBuffer, cue: Cue, when: number, limit: number) {
  const src = ctx.createBufferSource(), env = ctx.createGain(), pan = ctx.createStereoPanner();
  src.buffer = buffer;
  // Adjust event spacing, not the actor's vocal pitch. Trim overlapping tails at high speeds.
  src.playbackRate.value = cue.pitch;
  pan.pan.value = cue.pan;
  const length = Math.min(buffer.duration/cue.pitch, Math.max(.01,limit));
  env.gain.setValueAtTime(cue.gain,when);
  env.gain.setValueAtTime(cue.gain,when+length*.73);
  env.gain.linearRampToValueAtTime(0,when+length);
  src.connect(env).connect(pan).connect(output[cue.channel]);
  src.start(when,0,length*cue.pitch);
  src.onended = () => { src.disconnect(); env.disconnect(); pan.disconnect(); };
  return { when, stop() {
    const now = ctx.currentTime;
    if (when > now) src.stop();
    else {
      env.gain.cancelScheduledValues(now);
      env.gain.setTargetAtTime(0,now,.003);
      src.stop(now+.012);
    }
  }};
}

function space(cues: Cue[], i: number, duration: number) {
  const cue = cues[i];
  for (let j=i+1;j<cues.length;j++) if (cue.channel===cues[j].channel) return cues[j].time-cue.time;
  return duration-cue.time;
}

export class SoundDesk {
  private ctx?: AudioContext;
  private samples: Samples = new Map();
  private output?: Output;
  private capture?: MediaStreamAudioDestinationNode;
  private silence?: ConstantSourceNode;
  private loading?: Promise<void>;
  private voices = new Map<Cue,ReturnType<typeof emit>>();
  private prev = -1;
  private startAt = 0;
  private speed = 1;
  private anchor = 0;
  private levels = defaults;
  private muted = false;
  private cues: Cue[] = [];
  private duration = 0;

  setTake(cues: Cue[], duration: number) {
    this.stop();
    this.cues = cues;
    this.duration = duration;
    if (!cues.length) return;
    if (!this.ctx) {
      this.ctx = new AudioContext({latencyHint:'interactive'});
      this.output = buses(this.ctx,this.ctx.destination,this.levels);
    }
    this.loading = load(this.ctx,cues,this.samples);
    return this.loading;
  }

  get running() { return this.ctx?.state === 'running'; }
  async unlock() {
    if (!this.ctx) return;
    if (!this.running) await this.ctx.resume();
    await this.loading;
  }

  setLevels(levels: Levels, muted: boolean) {
    this.levels = levels;
    this.muted = muted;
    if (muted) this.stop();
    if (!this.ctx || !this.output) return;
    for (const key of channels) this.output[key].gain.setTargetAtTime(muted ? 0 : levels[key], this.ctx.currentTime,.009);
  }

  record() {
    if (!this.ctx || !this.output || !this.cues.length || this.muted) return;
    this.capture = this.ctx.createMediaStreamDestination();
    // Keep the muxer clocked even before the first impact and in long rests.
    // Without a live input Chromium can leave gaps in both WebM tracks.
    this.silence = this.ctx.createConstantSource();
    this.silence.offset.value = 0;
    this.silence.connect(this.capture);
    this.silence.start();
    for (const key of channels) this.output[key].connect(this.capture);
    return this.capture.stream.getAudioTracks()[0];
  }

  endRecording() {
    if (!this.capture || !this.output) return;
    this.silence?.stop();
    this.silence?.disconnect();
    this.silence = undefined;
    for (const key of channels) this.output[key].disconnect(this.capture);
    this.capture.stream.getTracks().forEach(track => track.stop());
    this.capture = undefined;
  }

  tick(t: number, speed: number) {
    const ctx = this.ctx;
    if (!ctx || !this.output || this.muted || ctx.state!=='running' || !this.cues.length) return;
    const now = ctx.currentTime;
    if (t<this.prev) this.stop(); // loop wrap
    const origin = now-t/speed;
    // Reset future starts after a rate change or a gap in the animation clock.
    // Keep attacks already heard in this pass, even on rapid slider movement.
    if (this.prev<0 || speed!==this.speed || Math.abs(origin-this.anchor)>.055) {
      this.speed = speed;
      this.anchor = origin;
      for (const [cue,voice] of this.voices) if (voice.when>now) {
        voice.stop();
        this.voices.delete(cue);
      }
    }
    for (let i=0;i<this.cues.length;i++) {
      const cue=this.cues[i];
      if (cue.time>t+.2*speed) break;
      if (cue.time < this.startAt || cue.time < t-.085*speed || this.voices.has(cue)) continue;
      const sample = this.samples.get(cue.sample);
      if (!sample) continue;
      const at = Math.max(now,this.anchor+cue.time/speed);
      this.voices.set(cue,emit(ctx,this.output,sample,cue,at,space(this.cues,i,this.duration)/speed));
    }
    this.prev=t;
  }

  stop(startAt = 0) {
    for (const v of this.voices.values()) v.stop();
    this.voices.clear();
    this.prev=-1;
    this.startAt=startAt;
  }

  dispose() {
    this.stop();
    this.endRecording();
    void this.ctx?.close();
  }
}

// Render precisely the same events for frame-by-frame exports, independent of wall time.
export async function offlineMix(cues: Cue[], duration: number, levels: Levels = defaults) {
  const ctx = new OfflineAudioContext(2,Math.round(duration*48000),48000);
  const samples: Samples = new Map();
  await load(ctx,cues,samples);
  const out=buses(ctx,ctx.destination,levels);
  cues.forEach((cue,i) => emit(ctx,out,samples.get(cue.sample)!,cue,cue.time,space(cues,i,duration)));
  return ctx.startRendering();
}

export function stereoWav(buffer: AudioBuffer) {
  const left=buffer.getChannelData(0), right=buffer.getChannelData(1);
  const bytes=new ArrayBuffer(44+left.length*4);
  const data=new DataView(bytes);
  function tag(offset:number, value:string) {
    for(let i=0;i<value.length;i++) data.setUint8(offset+i,value.charCodeAt(i));
  }
  tag(0,'RIFF'); data.setUint32(4,bytes.byteLength-8,true); tag(8,'WAVEfmt ');
  data.setUint32(16,16,true); data.setUint16(20,1,true); data.setUint16(22,2,true);
  data.setUint32(24,buffer.sampleRate,true); data.setUint32(28,buffer.sampleRate*4,true);
  data.setUint16(32,4,true); data.setUint16(34,16,true);
  tag(36,'data'); data.setUint32(40,bytes.byteLength-44,true);
  const pcm=(x:number) => Math.round(32767*Math.max(-1,Math.min(1,x)));
  for(let i=0;i<left.length;i++) {
    data.setInt16(44+i*4,pcm(left[i]),true);
    data.setInt16(46+i*4,pcm(right[i]),true);
  }
  return new Blob([bytes],{type:'audio/wav'});
}
