import { useEffect, useMemo, useRef, useState } from 'react';
import { createRoot } from 'react-dom/client';
import {
  Activity, Check, ChevronDown, Crosshair, Diamond, Download,
  FileJson, Film, Footprints, Hand, LoaderCircle, Maximize, Move3D, Orbit, Pause, PersonStanding,
  Play, Repeat2, RotateCcw, ScanLine, Shirt, SkipBack, SkipForward, SlidersHorizontal, Trash2, Upload, Volume2, VolumeX, X,
} from 'lucide-react';
import type { AnimationClip } from 'three';
import { loadStage, type Stage } from './stage.ts';
import { correct, download, joints, readClip, saveClip, type Correction } from './clips.ts';
import { defaults, retarget, type Pose, type Settings } from './motion.ts';
import { rehearsal } from './sample.ts';
import { timingOf } from './paths.ts';
import { capture } from './capture.ts';
import { defaults as defaultLevels, score, type Channel } from './score.ts';
import { SoundDesk } from './sound.ts';
import './style.css';

type Take = {
  title: string; detail: string; frames?: Pose[]; video?: string; original?: AnimationClip;
  settings: Settings; edits: Correction[];
};
const names: Record<string, string> = { idle: '待机', combatIdle: '戒备', walk: '行走', run: '奔跑' };
const options = { settings: defaults, edits: [] };
const clock = (t: number) => String(Math.floor(t / 60)).padStart(2, '0') + ':' + (t % 60).toFixed(2).padStart(5, '0');
const errorText = (e: unknown) => e instanceof Error ? e.message : String(e);
function savedTake(original: AnimationClip, title: string): Take {
  const timing = timingOf(original);
  return { ...options, original, title: timing ? original.name : title,
    detail: timing ? '篮球轨迹 · ' + timing.fps + ' 帧/秒' : '已保存动作' };
}

const minRate = .1, maxRate = 4;
const requestedRate = Number(new URLSearchParams(location.search).get('speed'));
const startRate = requestedRate>=minRate && requestedRate<=maxRate ? Math.round(requestedRate*100)/100 : 1;

// A cold Chromium WebM encoder can drop frames while it initializes. Wait
// for actual encoded video from this canvas before starting the take. No
// audio, downloads or saved chunks during this one-time preparation.
async function prepareRecorder(stream: MediaStream) {
  const probe = new MediaRecorder(stream,{mimeType:'video/webm'});
  await new Promise<void>((resolve,reject) => {
    const finish = () => { if (probe.state==='recording') probe.stop(); };
    const timer = window.setTimeout(finish,4000);
    probe.ondataavailable = e => { if (e.data.size>128) finish(); };
    probe.onstop = () => { clearTimeout(timer); resolve(); };
    probe.onerror = () => { clearTimeout(timer); reject(new Error('录制初始化失败')); };
    probe.start(100);
  });
}
function SpeedControl({ disabled, onChange }: { disabled: boolean; onChange: (speed: number) => void }) {
  const [speed, setSpeed] = useState(startRate);
  const [draft, setDraft] = useState<string>();
  const value = speed.toFixed(2);
  function apply(n: number) {
    const next = Number.isFinite(n) ? Math.max(minRate, Math.min(maxRate, Math.round(n * 100) / 100)) : speed;
    setDraft(undefined);
    setSpeed(next);
    onChange(next);
  }
  return <div className="speed">
    <label htmlFor="playback-rate">倍速</label>
    <input id="playback-rate" type="range" aria-label="播放速度" aria-valuetext={value + ' 倍'}
      min={minRate} max={maxRate} step={.01} value={speed} disabled={disabled}
      title="拖动调整倍速，方向键微调 0.01×" onChange={e => apply(e.currentTarget.valueAsNumber)}/>
    <label className="multiplier">
      <input type="number" inputMode="decimal" min={minRate} max={maxRate} step={.01} disabled={disabled}
        aria-label="输入倍速" title="输入 0.10 至 4.00，回车确认" value={draft ?? value}
        onFocus={e => e.currentTarget.select()} onChange={e => setDraft(e.currentTarget.value)}
        onBlur={e => apply(e.currentTarget.valueAsNumber)}
        onKeyDown={e => {
          if (e.key === 'Escape') e.currentTarget.value = value;
          if (e.key === 'Enter' || e.key === 'Escape') e.currentTarget.blur();
          if (e.key === 'ArrowUp' || e.key === 'ArrowDown') {
            e.preventDefault();
            apply((e.currentTarget.valueAsNumber || speed) + (e.key === 'ArrowUp' ? .01 : -.01));
          }
        }}/>×
    </label>
    <button title="恢复原速 1×" aria-label="恢复原速" disabled={disabled} onClick={() => apply(1)}><RotateCcw/></button>
  </div>;
}

function App() {
  const host = useRef<HTMLDivElement>(null);
  const [stage, setStage] = useState<Stage>();
  const [library, setLibrary] = useState<Take[]>([]);
  const [index, setIndex] = useState(0);
  const [tab, setTab] = useState(0);
  const [error, setError] = useState('');
  const [progress, setProgress] = useState('');
  const [overlay, setOverlay] = useState(false);
  const [playing, setPlaying] = useState(true);
  const [loop, setLoop] = useState(true);
  // Keep the animation clock running while the slider streams input events.
  const rate = useRef(startRate);
  const desk = useMemo(() => new SoundDesk(), []);
  const [levels,setLevels] = useState(defaultLevels);
  const [muted,setMuted] = useState(false);
  const [unlocked,setUnlocked] = useState(false);
  const [time, setTime] = useState(0);
  const [showSave, setShowSave] = useState(false);
  const [bone, setBone] = useState('armR1_mainJoint2_JNT');
  const [recording, setRecording] = useState(false);
  const recorder = useRef<MediaRecorder | null>(null);
  const prepared = useRef(false);
  const cancel = useRef<AbortController | null>(null);
  const current = useRef(0);
  const video = useRef<HTMLVideoElement>(null);
  const urls = useRef(new Set<string>());
  const fileInput = useRef<HTMLInputElement>(null);
  const take = library[index];
  const source = useMemo(() => {
    if (!stage || !take) return;
    return take.original ?? retarget(stage.rest, take.frames!, take.settings, take.title);
  }, [stage, take?.original, take?.frames, take?.settings, take?.title]);
  const clip = useMemo(() => stage && source ? correct(source, take.edits, stage.rest) : undefined,
    [stage, source, take?.edits]);
  const duration = clip?.duration ?? 0;
  const timeline = timingOf(clip);
  const cues = useMemo(() => clip ? score(clip) : [], [clip]);
  const audible = unlocked && !muted;
  const fps = timeline?.fps ?? 24;
  const chapter = timeline?.chapters.filter(c => c.time <= time + .00001).at(-1);
  const cursor = take?.edits.find(k => k.bone === bone && Math.abs(k.time - time) < .001);
  const angles = cursor?.angles ?? [0, 0, 0];

  useEffect(() => () => desk.dispose(), [desk]);
  useEffect(() => {
    let active = true;
    desk.setTake(cues,duration)?.then(() => {
      if (active) setUnlocked(desk.running);
    }).catch(e => { if (active) setError(errorText(e)); });
    return () => { active=false; desk.stop(); };
  },[desk,cues,duration]);
  useEffect(() => desk.setLevels(levels,muted), [desk,levels,muted]);
  useEffect(() => {
    if (!playing) desk.stop(current.current);
  }, [desk,playing]);
  async function enableSound() {
    setMuted(false);
    try {
      await desk.unlock();
      setUnlocked(desk.running);
    } catch (e) { setError(errorText(e)); }
  }
  useEffect(() => {
    if (!cues.length || muted || unlocked) return;
    // Browsers can block audio on the initial autoplay. A normal studio
    // interaction unlocks the current take without rewinding it.
    function activate(e: Event) {
      if (!(e.target as Element)?.closest?.('.soundToggle')) void enableSound();
    }
    window.addEventListener('pointerdown',activate);
    window.addEventListener('keydown',activate);
    return () => {
      window.removeEventListener('pointerdown',activate);
      window.removeEventListener('keydown',activate);
    };
  }, [desk,cues,muted,unlocked]);
  function volume(channel: Channel, value: number) {
    setLevels(prev => ({...prev,[channel]:value}));
    if (!audible) void enableSound();
  }

  useEffect(() => {
    let active = true;
    let view: Stage | undefined;
    loadStage(host.current!).then(async s => {
      if (!active) return s.dispose();
      view = s;
      const library: Take[] = [
        { ...options, title: '挥手致意', detail: '演播室示范', frames: rehearsal() },
        ...s.clips.map(original => ({ ...options, title: names[original.name] ?? original.name, detail: '共用骨架参考', original })),
      ];
      try {
        const res = await fetch('/performance.json', { cache: 'no-store' });
        if (res.ok && res.headers.get('content-type')?.includes('application/json')) {
          const local = readClip(await res.text(), s.rest);
          library.unshift(savedTake(local, local.name));
        }
      } catch (e) { if (active) setError('预载动作失败。' + errorText(e)); }
      if (!active) return;
      setLibrary(library);
      setStage(s);
    }).catch(e => setError('载入角色失败。请检查本机运行包，或重新启动示范模式。' + errorText(e)));
    return () => {
      active = false;
      cancel.current?.abort();
      view?.dispose();
      urls.current.forEach(url => URL.revokeObjectURL(url));
    };
  }, []);

  useEffect(() => {
    if (!stage || !clip) return;
    stage.setClip(clip);
    stage.draw(current.current);
  }, [stage, clip]);

  useEffect(() => {
    if (!stage || !duration) return;
    let raf = 0, last = performance.now(), lastDisplay = 0;
    stage.bones.visible = overlay;
    const paint = (now: number) => {
      if (playing) {
        current.current += Math.max(0, now - last) * rate.current / 1000;
        if (current.current >= duration) {
          if (loop && !recording) current.current %= duration;
          else {
            current.current = duration;
            setPlaying(false);
          }
        }
      }
      last = now;
      if (playing && current.current < duration) desk.tick(current.current,rate.current);
      stage.draw(current.current);
      const v = video.current;
      if (v && v.readyState >= 1) {
        if (Math.abs(v.currentTime - current.current) > (playing ? .1 : .008)) v.currentTime = current.current;
        if (Math.abs(v.playbackRate - rate.current) > .00001) v.playbackRate = rate.current;
        if (playing && v.paused) void v.play().catch(() => {});
        if (!playing && !v.paused) v.pause();
      }
      if (now - lastDisplay > 32 || !playing) {
        setTime(current.current);
        lastDisplay = now;
      }
      if (recording && current.current >= duration && recorder.current?.state === 'recording') recorder.current.stop();
      raf = requestAnimationFrame(paint);
    };
    raf = requestAnimationFrame(paint);
    return () => cancelAnimationFrame(raf);
  }, [stage, playing, loop, duration, overlay, recording, desk]);

  function seek(t: number, play = false) {
    current.current = Math.max(0, Math.min(duration, t));
    desk.stop(current.current);
    setTime(current.current);
    setPlaying(play);
  }
  function toggle() {
    if (current.current >= duration) seek(0, true);
    else setPlaying(v => !v);
  }
  function step(frames: number) {
    seek((Math.round(current.current * fps) + frames) / fps);
  }
  useEffect(() => {
    function key(e: KeyboardEvent) {
      if (progress || recording) return;
      const target = e.target as HTMLElement;
      if (e.code === 'Space' && target.id === 'playback-rate') { e.preventDefault(); toggle(); return; }
      if (/INPUT|SELECT|TEXTAREA|BUTTON/.test(target.tagName)) return;
      if (e.code === 'Space') { e.preventDefault(); toggle(); }
      if (e.key === 'ArrowLeft' || e.key === 'ArrowRight') { e.preventDefault(); step(e.key === 'ArrowLeft' ? -1 : 1); }
      if (e.key === 'Escape') setShowSave(false);
    }
    window.addEventListener('keydown', key);
    return () => window.removeEventListener('keydown', key);
  });

  function patch(data: Partial<Take>) {
    setLibrary(list => list.map((v, j) => j === index ? { ...v, ...data } : v));
  }
  function select(i: number) {
    setIndex(i);
    seek(0, true);
    setError('');
    setShowSave(false);
  }
  function edit(axis?: number, angle = 0) {
    const next: Correction = { time, bone, angles: [...angles] };
    if (axis !== undefined) next.angles[axis] = angle;
    seek(time);
    patch({ edits: [...take.edits.filter(k => k !== cursor), next].sort((a, b) => a.time - b.time) });
  }
  async function add(files: FileList | null) {
    const [file, other, extra] = Array.from(files ?? []);
    if (!file || !stage || progress || recording) return;
    if (extra || (other && ![file, other].every(f => /\.json$/i.test(f.name)))) {
      setError('请一次导入一段视频、一个动作，或一组人体和篮球 JSON。');
      return;
    }
    setPlaying(false);
    setError('');
    setShowSave(false);
    const job = new AbortController();
    cancel.current = job;
    try {
      let added: Take;
      const title = file.name.replace(/\.[^.]+$/, '') || '我的动作';
      if (/\.json$/i.test(file.name)) {
        const original = readClip(await file.text(), stage.rest, title, await other?.text());
        added = savedTake(original, title);
      } else {
        setProgress('正在读取视频…');
        const { frames, hits, count } = await capture(file, job.signal, setProgress);
        job.signal.throwIfAborted();
        retarget(stage.rest, frames, defaults, title);
        const url = URL.createObjectURL(file);
        urls.current.add(url);
        added = { ...options, title, frames, video: url, detail: '识别 ' + hits + ' / ' + count + ' 帧' };
      }
      setLibrary(list => [added, ...list]);
      select(0);
      setTab(0);
    } catch (e) { if (!job.signal.aborted) setError(errorText(e)); }
    finally { setProgress(''); cancel.current = null; }
  }
  async function save(format: 'json' | 'glb' | 'webm') {
    if (!stage || !clip) return;
    setShowSave(false);
    setError('');
    let stream: MediaStream | undefined;
    try {
      if (format !== 'webm') {
        setProgress('正在导出…');
        await saveClip(clip, format);
        return;
      }
      setProgress('正在准备录制…');
      seek(0);
      if (cues.length && !muted) await desk.unlock();
      stage.draw(0);
      const captureStream = stream = stage.canvas.captureStream(30);
      if (!prepared.current) {
        await prepareRecorder(captureStream);
        prepared.current = true;
      }
      if (!host.current) {
        captureStream.getTracks().forEach(t => t.stop());
        return;
      }
      const sound = desk.record();
      if (sound) captureStream.addTrack(sound);
      const rec = new MediaRecorder(captureStream, { mimeType: 'video/webm', videoBitsPerSecond: 10000000 });
      const chunks: Blob[] = [];
      recorder.current = rec;
      rec.ondataavailable = e => chunks.push(e.data);
      rec.onstop = () => {
        desk.endRecording();
        captureStream.getTracks().forEach(t => t.stop());
        recorder.current = null;
        setRecording(false);
        if (chunks.length) download(new Blob(chunks, { type: 'video/webm' }), 'cerim-' + take.title + '.webm');
      };
      seek(0, true);
      setRecording(true);
      rec.start();
    } catch (e) {
      desk.endRecording();
      stream?.getTracks().forEach(t => t.stop());
      setError(errorText(e)); setRecording(false);
    }
    finally { setProgress(''); }
  }

  const busy = !!progress || recording;
  return <main className={busy ? 'busy' : ''} onDragOver={e => e.preventDefault()}
    onDrop={e => { e.preventDefault(); void add(e.dataTransfer.files); }}>
    <header>
      <div className="brand">
        <svg width="35" height="40" viewBox="0 0 36 42" fill="none" stroke="currentColor" aria-hidden="true">
          <path d="M18 1 34 21 18 41 2 21Z M18 7 28 21 18 35 8 21Z M18 1V41 M2 21H34"/>
          <path d="M18 9 21 18 29 21 21 24 18 33 15 24 7 21 15 18Z" fill="currentColor"/>
        </svg>
        <h1>塞利姆<span>骨骼演播室</span></h1>
      </div>
      <div className="local"><i/>本机运行</div>
      {recording ? <button className="primary" onClick={() => recorder.current?.stop()}>结束录制</button> :
      <div className="export">
        <button className="primary" disabled={busy || !clip} onClick={() => setShowSave(!showSave)}>
          <Download/> 导出 <ChevronDown/></button>
        {showSave && <><button className="backdrop" aria-label="关闭导出" onClick={() => setShowSave(false)}/>
          <div className="saveMenu">
            <button onClick={() => save('webm')}><Film/>录制当前视角 <small>WebM</small></button>
            <button onClick={() => save('glb')}><Move3D/>角色与动画 <small>GLB</small></button>
            <button onClick={() => save('json')}><FileJson/>保存动作 <small>JSON</small></button>
          </div></>}
      </div>}
    </header>
    <section className="workspace">
      <div className="view">
        <div className="canvas" ref={host}/>
        <div className="viewbar">
          <div className="identity"><b>{stage?.profile.name ?? 'Cerim'}</b><span>塞利姆</span></div>
          {!!cues.length && <button className={'soundToggle'+(audible ? ' active':'')} disabled={busy}
            aria-pressed={audible} aria-label={audible ? '静音' : '开启音效'} title={audible ? '静音' : '开启动作音效'}
            onClick={() => audible ? setMuted(true) : void enableSound()}>
            {audible ? <Volume2/> : <VolumeX/>}{!audible && '开启音效'}
          </button>}
          <button className={overlay ? 'active' : ''} aria-pressed={overlay} onClick={() => setOverlay(!overlay)}><ScanLine/>骨架</button>
          <button title="正面" aria-label="正面" onClick={() => stage?.home(0)}><Crosshair/></button>
          <button title="还原视角" aria-label="还原视角" onClick={() => stage?.home()}><Maximize/></button>
        </div>
        {take?.video && <div className="mini"><video key={take.video} ref={video} muted playsInline src={take.video}/><small>参考视频</small></div>}
        <div className="tip"><Orbit/>拖动旋转 · 滚轮缩放 · 右键平移</div>
        {(!stage || progress) && !error && <div className="loading"><LoaderCircle className="spin"/>
          {progress || '正在装配角色…'}
          {cancel.current && <button onClick={() => cancel.current?.abort()}>取消</button>}</div>}
        {error && <div className="message" role="alert">{error}<button aria-label="关闭提示" onClick={() => setError('')}><X/></button></div>}
        {recording && <div className="rec">● 录制中</div>}
      </div>
      <aside>
        <nav>{['动作','校正','造型'].map((title, i) => {
          const Icon = [Activity, SlidersHorizontal, Shirt][i];
          return <button key={title} onClick={() => setTab(i)} className={tab === i ? 'chosen' : ''}><Icon/>{title}</button>;
        })}</nav>
        {stage && take && <div className="panel">
          {tab === 0 && <>
            <input ref={fileInput} hidden type="file" multiple accept="video/*,.json" onChange={e => {
              void add(e.target.files); e.target.value = '';
            }}/>
            <button className="import" onClick={() => fileInput.current?.click()}>
              <Upload/><strong>导入视频或动作</strong>
              <small>可同时拖入人体和篮球两份 JSON</small>
            </button>
            {!!cues.length && <div className="soundMix">
              <div className="sectionTitle">动作音效<small>{muted ? '已静音' : unlocked ? '同步播放' : '点击开启'}</small></div>
              {([['voice','角色喘息'],['ball','篮球触地']] as const).map(([key,label]) =>
                cues.some(c=>c.channel===key) && <label className="line" key={key}>{label}
                  <input aria-label={label+'音量'} type="range" min="0" max="100" value={Math.round(levels[key]*100)}
                    onChange={e=>volume(key, e.currentTarget.valueAsNumber/100)}/>
                  <small>{Math.round(levels[key]*100)}%</small>
                </label>)}
            </div>}
            {!!timeline?.chapters.length && <>
              <div className="sectionTitle">动作分段<small className="legend">{timeline.bounces.length} 次触地</small></div>
              <div className="chapters">{timeline.chapters.map(c =>
                <button key={c.time} aria-current={chapter === c} onClick={() => seek(c.time, playing)}>
                  <small>{clock(c.time)}</small>{c.name}{chapter === c && <Activity/>}
                </button>)}</div>
            </>}
            <div className="sectionTitle">动作片段<small>{String(library.length).padStart(2, '0')}</small></div>
            <div className="library">
              {library.map((v, i) => {
                const Icon = v.video ? Film : v.frames ? Hand : v.original?.name === 'walk' || v.original?.name === 'run' ? Footprints : PersonStanding;
                return <button key={i} className={'take ' + (i === index ? 'chosen' : '')} onClick={() => select(i)}>
                  <Icon/><div><strong>{v.title}</strong><small>{v.detail}{v.edits.length ? ' · 已校正' : ''}</small></div>
                  {i === index && <Activity/>}<small>{(v.original?.duration ?? v.frames!.at(-1)!.time).toFixed(2)}s</small></button>;
              })}
            </div>
            {take.frames && <>
              <div className="sectionTitle">动作适配</div>
              <label className="line">平滑半径 <input type="range" aria-label="平滑半径" min="0" max="6" value={take.settings.smooth}
                onChange={e => patch({ settings: { ...take.settings, smooth: +e.target.value } })}/><small>{take.settings.smooth} 帧</small></label>
              {([['mirror', '左右镜像'], ['plant', '稳定支撑脚'], ['travel', '保留横向移动']] as const).map(([key, label]) =>
                <button key={key} className="line" role="switch" aria-checked={take.settings[key]}
                  onClick={() => patch({ settings: { ...take.settings, [key]: !take.settings[key] } })}>
                  {label}<span className={'switch ' + (take.settings[key] ? 'on' : '')}/></button>)}
            </>}
          </>}
          {tab === 1 && <>
            <div className="sectionTitle">关节微调<small>{clock(time)}</small></div>
            <select value={bone} aria-label="选择关节" onChange={e => setBone(e.target.value)}>
              {[...joints].map(([k, v]) => <option value={k} key={k}>{v}</option>)}</select>
            <p>暂停到目标帧，调节局部旋转。改动会自动写入关键帧，并向前后平滑过渡。</p>
            {['X', 'Y', 'Z'].map((axis, i) => <label className="line" key={axis}>{axis} 轴
              <input type="range" aria-label={axis + ' 轴'} min="-120" max="120" value={angles[i]}
                onChange={e => edit(i, Number(e.target.value))}/><small>{angles[i]}°</small></label>)}
            <button className="wide" onClick={() => edit()}><RotateCcw/>本帧回到原动作</button>
            <div className="sectionTitle">校正关键帧<small>{take.edits.length}</small></div>
            {!take.edits.length && <p>当前片段还没有校正。</p>}
            {take.edits.map(k => <div className="key" key={k.bone + k.time}>
              <button onClick={() => { setBone(k.bone); seek(k.time); }}><Diamond/>{joints.get(k.bone)} <small>{clock(k.time)}</small></button>
              <button aria-label="删除关键帧" onClick={() => patch({ edits: take.edits.filter(v => v !== k) })}><Trash2/></button></div>)}
          </>}
          {tab === 2 && <>
            <div className="sectionTitle">{stage.profile.name} 的穿戴<Check/></div>
            {!stage.profile.outfit.length && <p>示范人偶使用独立的关节。导入本机角色后可以查看实际服饰和蒙皮。</p>}
            {stage.profile.outfit.map((item, i) => <div className="piece" key={item.slot}>
              <img src={'/' + item.slot + '.png'} alt=""/><div><small>{['头部','上身','手部','腿部'][i]}</small>{item.label}</div>
            </div>)}
            <div className="sectionTitle">玩家骨架</div>
            <p className="path">{stage.profile.source}</p>
            <div className="line">骨架节点<small>{stage.profile.transforms}</small></div>
            <div className="line">关节映射<small>{stage.profile.mapped}</small></div>
            <div className="line">蒙皮槽<small>{stage.profile.slots}</small></div>
            <button className="wide" onClick={() => setOverlay(!overlay)}><ScanLine/>{overlay ? '隐藏' : '显示'}主关节</button>
          </>}
        </div>}
      </aside>
      <footer>
        <div className="controls">
          <button title="上一帧" aria-label="上一帧" onClick={() => step(-1)}><SkipBack/></button>
          <button className="play" title="空格键" aria-label={playing ? '暂停' : '播放'} onClick={toggle}>{playing ? <Pause/> : <Play/>}</button>
          <button title="下一帧" aria-label="下一帧" onClick={() => step(1)}><SkipForward/></button>
          <button title="循环" aria-label="循环" aria-pressed={loop} className={loop ? 'gold' : ''} onClick={() => setLoop(!loop)}><Repeat2/></button>
          <b>{take?.title}</b><span className="time">{clock(time)}<em> / {clock(duration)}</em></span>
          <SpeedControl disabled={busy} onChange={speed => { rate.current = speed; }}/>
        </div>
        <div className="timeline">
          <div className="ruler">{Array.from({ length: 11 }, (_, i) => <span key={i}>{(i * duration / 10).toFixed(2)}</span>)}</div>
          <div className="track"><span style={{ width: (time / (duration || 1) * 100) + '%' }}/>
            {timeline?.bounces.map(t => <i key={t} style={{ left: t * 100 / duration + '%' }}/>)}
            {take?.edits.map((k, i) => <Diamond key={i} style={{ left: k.time * 100 / duration + '%' }}/>)}</div>
          <input type="range" aria-label="时间轴" min={0} step="any" max={duration || 1} value={time} onChange={e => seek(+e.target.value)}/>
        </div>
      </footer>
    </section>
  </main>;
}
createRoot(document.getElementById('app')!).render(<App/>);
