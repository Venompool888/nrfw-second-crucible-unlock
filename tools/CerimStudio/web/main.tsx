import { useEffect, useMemo, useRef, useState } from 'react';
import { createRoot } from 'react-dom/client';
import {
  Activity, Check, ChevronDown, Columns2, Crosshair, Diamond, Download,
  FileJson, Film, Footprints, Grid3x3, Hand, LoaderCircle, Maximize, Move3D, Navigation, Orbit, Pause, PersonStanding,
  PictureInPicture2, Play, Repeat2, Undo2, Redo2, Expand, Minimize2, RotateCcw, ScanLine, Shirt, SkipBack, SkipForward, SlidersHorizontal, Swords, Trash2, Upload, Volume2, VolumeX, X,
} from 'lucide-react';
import type { AnimationClip } from 'three';
import { loadStage, type CameraPreset, type Stage } from './stage.ts';
import { loadMk11RefStage, type Mk11RefStage } from './mk11Ref.ts';
import { correct, download, joints, readClip, saveClip, type Correction } from './clips.ts';
import { defaults, retarget, type Pose, type Settings } from './motion.ts';
import { rehearsal } from './sample.ts';
import { timingOf } from './paths.ts';
import { capture } from './capture.ts';
import { defaults as defaultLevels, score, type Channel } from './score.ts';
import { SoundDesk } from './sound.ts';
import {
  advanceClip, buildChainTimeline, defaultAttachment, parseBlueprint, sampleChainSegment, serializeBlueprint,
  type ChainTimeline, type Mk11Catalog, type Mk11CharacterIndex, type Mk11MotionInfo,
  type Mk11MotionMeta, type SlotAssignment, type WeaponAttachment, type WeaponBlueprint, type WeaponSlotId,
} from './weapon.ts';
import { FrameEditor, FrameNumber, FrameTimeline } from './FrameEditor.tsx';
import { MotionLibrary } from './MotionLibrary.tsx';
import { WorkshopPanel } from './WorkshopPanel.tsx';
import { autoLoadout, extendPreview, outdatedPreview } from './loadout.ts';
import { commandList, motionKey, motionTitle, remember, slotMotion, stored } from './library.ts';
import { bakeMotion, initialTiming, type Timing } from './timing.ts';
import { makeGripSpan } from './grip.ts';
import { composeKombo, describeMove, expandSlot, type LoadedMove } from './kombo.ts';
import './style.css';
import './workshop.css';

type Take = {
  title: string; detail: string; frames?: Pose[]; video?: string; original?: AnimationClip;
  settings: Settings; edits: Correction[];
  workshop?: boolean; motionId?: string; mk11?: Mk11MotionMeta;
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
const startInWorkshop = new URLSearchParams(location.search).has('workshop');
const requestedMove = startInWorkshop ? new URLSearchParams(location.search).get('move') : null;
const startRate = requestedRate>=minRate && requestedRate<=maxRate ? Math.round(requestedRate*100)/100 : 1;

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
        onFocus={e => e.currentTarget.select()} onChange={e => setDraft(e.target.value)}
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
  const [tab, setTab] = useState(startInWorkshop ? 3 : 0);
  const [focus, setFocus] = useState(false);
  const [error, setError] = useState('');
  const [progress, setProgress] = useState('');
  const [overlay, setOverlay] = useState(false);
  const [combatGrid, setCombatGrid] = useState(startInWorkshop);
  const [applyTravel, setApplyTravel] = useState(true);
  const [camPreset, setCamPreset] = useState<CameraPreset>(startInWorkshop?'isometric':'studio');
  const [playing, setPlaying] = useState(true);
  const [loop, setLoop] = useState(true);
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


  // Weapon workshop state
  const refHost = useRef<HTMLDivElement>(null);
  const [refStage, setRefStage] = useState<Mk11RefStage>();
  const [showRef2D, setShowRef2D] = useState(true);
  const [refLayout, setRefLayout] = useState<'split' | 'pip'>('split');
  const [refHasClip, setRefHasClip] = useState(true);
  const [refError, setRefError] = useState(false);
  const [pending, setPending] = useState('');
  const job = useRef<AbortController | null>(null);
  function startJob(key:string) {
    job.current?.abort();
    setPending(key);
    job.current=new AbortController();
    return job.current.signal;
  }
  function finishJob(signal:AbortSignal) { if (!signal.aborted) setPending(''); }
  const [saved, setSaved] = useState(false);
  const [takeInfo,setTakeInfo] = useState<Mk11MotionInfo|null>(null);
  const [chainInfo, setChainInfo] = useState<Mk11MotionInfo | null>(null);
  const [mk11Index, setMk11Index] = useState<Mk11CharacterIndex>();
  const [selectedChar, setSelectedChar] = useState('');
  const [catalog, setCatalog] = useState<Mk11Catalog>();
  const [activeSlot, setActiveSlot] = useState<WeaponSlotId>('normal1');
  const [primaryWep, setPrimaryWep] = useState<WeaponAttachment>(() => defaultAttachment('', 'hidden', 10));
  const [secondaryWep, setSecondaryWep] = useState<WeaponAttachment>(() => defaultAttachment('', 'hidden', 10));
  const [showHitBox, setShowHitBox] = useState(true);
  const [timing,setTiming] = useState<Timing>(()=>initialTiming(0,0,60));
  const {trimStart,trimEnd,hitStart,hitEnd,cancelTime,timeScaleRegions}=timing;
  const history=useRef<{past:Timing[];future:Timing[];group?:string}>({past:[],future:[]});
  function changeTiming(next:Timing,group?:string) {
    const h=history.current;
    if (!group || group!==h.group) h.past=[...h.past.slice(-49),timing];
    h.group=group;
    h.future=[];
    setTiming(next);
  }
  function restoreTiming(redo=false) {
    if (activeChain || !take?.workshop) return;
    const h=history.current;
    const from=redo?h.future:h.past;
    const to=redo?h.past:h.future;
    if (!from.length) return;
    h.group=undefined;
    to.push(timing); setTiming(from.pop()!);
    seek(time);
  }
  const [blueprint, setBlueprint] = useState<WeaponBlueprint>({
    format: 'cerim.weapon-blueprint/1',
    charCode: '',
    name: '新武器蓝图',
    slots: {},
  });
  const [activeChain, setActiveChain] = useState<{ label: string; timeline: ChainTimeline; clips:Map<string,LoadedMove> } | null>(null);
  const chainClipRef = useRef<{ key: string; clip: AnimationClip; meta?: Mk11MotionMeta } | null>(null);
  const motionCache = useRef(new Map<string, LoadedMove>());

  const take = library[index];
  const editing=tab===3;
  const activeMotionInfo=activeChain?chainInfo:take?.workshop?takeInfo:null;
  const ready=!!take?.workshop && take.mk11?.char===selectedChar;
  const peaks=take?.mk11?.peaks ?? [];
  const source = useMemo(() => {
    if (!stage || !take) return;
    return take.original ?? retarget(stage.rest, take.frames!, take.settings, take.title);
  }, [stage, take?.original, take?.frames, take?.settings, take?.title]);
  const clip = useMemo(() => stage && source ? correct(source, take.edits, stage.rest) : undefined,
    [stage, source, take?.edits]);
  const rawDuration = clip?.duration ?? 0;
  const duration = activeChain ? activeChain.timeline.totalDuration : rawDuration;
  const timeline = timingOf(clip);
  const cues = useMemo(() => (clip && !take?.workshop && !activeChain) ? score(clip) : [], [clip, take?.workshop, activeChain]);
  const audible = unlocked && !muted;
  const fps = activeChain ? 60 : take?.mk11?.fps ?? timeline?.fps ?? 24;
  const sequence = !activeChain ? take?.mk11?.sequence : undefined;
  const currentPart = sequence?.filter(s=>s.startFrame<=Math.round(time*fps)).length;
  const chapter = timeline?.chapters.filter(c => c.time <= time + .00001).at(-1);
  const cursor = take?.edits.find(k => k.bone === bone && Math.abs(k.time - time) < .001);
  const angles = cursor?.angles ?? [0, 0, 0];

  const models = useMemo(() => new Map(catalog?.weapons.map(w=>[w.id,w])), [catalog]);
  const gearLabel = [primaryWep,secondaryWep].filter(a=>a.mode!=='hidden')
    .map(a=>models.get(a.gearId)?.name.replace(/ #\d+$/,'')).filter(Boolean);
  const equipped=gearLabel.length===2 && gearLabel[0]===gearLabel[1] ? gearLabel[0]+' ×2' : gearLabel.join(' + ');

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

      for (const url of ['/__studio/index.json','/mk11/index.json']) {
        try {
          const res = await fetch(url, { cache:'no-store' });
          if (!res.ok || !res.headers.get('content-type')?.includes('application/json')) continue;
          const data = await res.json() as Mk11CharacterIndex;
          if (active && data.format==='cerim.mk11-index/1' && data.characters.length) {
            setMk11Index(data);
            const last=stored('character');
            const requested=data.characters.find(c=>requestedMove?.startsWith(c.code.toLowerCase()+'_'));
            setSelectedChar(requested?.code ?? data.characters.find(c=>c.code===last)?.code ?? data.characters[0].code);
            break;
          }
        } catch { /* the archive and standalone packs are optional */ }
      }

      if (!active) return;
      setLibrary(library);
      setStage(s);
    }).catch(e => setError('载入角色失败。请检查本机运行包，或重新启动示范模式。' + errorText(e)));
    return () => {
      active = false;
      job.current?.abort();
      cancel.current?.abort();
      view?.dispose();
      urls.current.forEach(url => URL.revokeObjectURL(url));
    };
  }, []);

  // A single request owns the preview. Changing character invalidates even
  // already cached, asynchronously resolved move or combo requests.
  const sessionBlueprints=useRef(new Map<string,WeaponBlueprint>());
  useEffect(()=>{
    if (!catalog || blueprint.charCode!==catalog.charCode) return;
    sessionBlueprints.current.set(blueprint.charCode,blueprint);
    setSaved(remember('blueprint.'+blueprint.charCode,serializeBlueprint(blueprint)));
  },[blueprint,catalog]);
  async function chooseCharacter(code:string, imported?:WeaponBlueprint) {
    const entry=mk11Index?.characters.find(c=>c.code===code);
    if (!entry || !stage) return;
    const signal=startJob('catalog');
    setError('');
    setPlaying(false);
    try {
      const res=await fetch(entry.catalogUrl,{cache:'no-store',signal});
      if (!res.ok) throw Error('无法读取角色目录');
      const cat=await res.json() as Mk11Catalog;
      if (signal.aborted) return;
      if (cat.format!=='cerim.mk11-workshop/1' || cat.charCode!==code || !cat.motions?.length) throw Error('角色目录为空或不可用');
      let bp=imported ?? sessionBlueprints.current.get(code);
      const previous=stored('blueprint.'+code);
      if (!bp && previous) {
        try {
          const data=parseBlueprint(previous);
          if (data.charCode===code) bp=data;
        } catch { /* older, incompatible drafts cannot become live settings */ }
      }
      bp ??= {format:'cerim.weapon-blueprint/1',charCode:code,name:entry.nameZh+' · 动作蓝图',slots:{}};
      const commands=commandList(cat);
      bp={...bp,slots:{...bp.slots}};
      for (const s of Object.values(bp.slots)) {
        let m=slotMotion(cat,s);
        const cmd=s.moveListId && commands.find(v=>v.moveListId===s.moveListId);
        if (cmd && cmd.parts && m && !m.parts && cmd.name===m.name &&
            s.sourceAnim===m.sourceAnim && s.trimStart===0 && Math.abs(s.trimEnd-m.duration)<.001) {
          const data=await ensureMotionLoaded(cmd,code,signal);
          bp.slots[s.slot]=expandSlot(s,cmd,data);
          m=describeMove(cmd,data);
        } else if (m?.parts && (imported || outdatedPreview(s,m))) {
          const loaded=await ensureMotionLoaded(m,code,signal);
          bp.slots[s.slot]=extendPreview(cat,s,m,loaded.meta,loaded.clip.duration);
          m=describeMove(m,loaded);
        }
        const slot=bp.slots[s.slot]!;
        if (imported) {
          const trackKeys=m?.weaponTrackKeys ?? [];
          const missingAttachment=[slot.primaryWeapon,slot.secondaryWeapon].some(a=>a && a.mode!=='hidden' && (
            !cat.weapons.some(w=>w.id===a.gearId) ||
            (a.mode==='track6dof' && !trackKeys.includes(a.companionKey ?? ''))));
          if (!m || slot.sourceAnim!==m.sourceAnim || slot.trimEnd>m.duration+.001 || missingAttachment)
            throw Error('蓝图引用了缺失的动作、挂件或轨道，已保留原配置');
        }
      }
      const preview=!catalog && !imported && requestedMove && commands.find(m=>!m.missingPart && m.moveListId===requestedMove);
      const preset=preview ? undefined : Object.values(bp.slots).find(s=>!!slotMotion(cat,s));
      const last=stored('move.'+code);
      const motion=preview || (preset && slotMotion(cat,preset)) || commands.find(m=>!m.missingPart && motionKey(m)===last) ||
        cat.motions.find(m=>motionKey(m)===last) || commands[0] || cat.motions[0];
      // Do not swap out the previous character until the next clip is readable.
      await selectWorkshopMotion(motion,preset,{cat,bp,signal});
    } catch (e) { if(!signal.aborted) setError('载入角色失败。'+errorText(e)); }
    finally { finishJob(signal); }
  }
  useEffect(()=>{
    if (editing && selectedChar && stage && !ready) void chooseCharacter(selectedChar);
  },[editing,selectedChar,stage,ready,mk11Index]);

  async function importBlueprint(file:File) {
    try {
      const bp=parseBlueprint(await file.text());
      if (!mk11Index?.characters.some(c=>c.code===bp.charCode)) throw Error('本机没有蓝图对应的角色包');
      if (Object.keys(sessionBlueprints.current.get(bp.charCode)?.slots ?? {}).length &&
        !window.confirm('导入会替换此角色已保存的槽位，继续导入？')) return;
      await chooseCharacter(bp.charCode,bp);
    } catch(e) {setError(errorText(e));}
  }

  useEffect(() => {
    if (!stage) return;
    stage.setCombatGrid(combatGrid);
  }, [stage, combatGrid]);

  const showRefView = !!(catalog?.reference && showRef2D && (ready || activeChain));

  useEffect(() => {
    if (!showRefView || !catalog?.reference || !refHost.current) {
      setRefStage(undefined);
      return;
    }
    let active = true;
    let instance: Mk11RefStage | undefined;
    const controller=new AbortController();
    setRefError(false);
    setRefHasClip(true);
    loadMk11RefStage(refHost.current, catalog.reference, controller.signal).then(s => {
      if (!active) return s.dispose();
      instance = s;
      setRefStage(s);
    }).catch(() => { if (active) setRefError(true); });
    return () => {
      active = false;
      controller.abort();
      instance?.dispose();
      setRefStage(undefined);
    };
  }, [showRefView, catalog?.reference]);

  useEffect(() => {
    if (!refStage || activeChain) return;
    const animKey = activeMotionInfo?.name ?? catalog?.motions.find(m => m.inMoveList)?.name ?? catalog?.motions[0]?.name;
    if (animKey) {
      setRefHasClip(refStage.setMove(animKey,take?.mk11));
      refStage.draw(current.current);
    }
  }, [refStage, activeMotionInfo, catalog, activeChain, take?.mk11]);

  useEffect(() => {
    if (!stage || !clip || activeChain) return;
    stage.setClip(clip);
    stage.setRootMotion(take?.mk11?.rootMotion ?? null, applyTravel);
    stage.draw(current.current);
    refStage?.draw(current.current);
  }, [stage, refStage, clip, take?.mk11, applyTravel, activeChain]);

  // Entering a non-ball clip from a ball performance resets the stage camera.
  // Restore the selected preset after setClip, without overriding manual orbit
  // on every subsequent frame or move change.
  useEffect(()=>{
    if (ready && camPreset!=='studio') stage?.setCamera(camPreset);
  },[stage,ready,camPreset]);

  useEffect(() => {
    if (!stage || activeChain) return;
    const showWeapon = !!take?.workshop;
    const config = {
      primary: showWeapon ? primaryWep : undefined,
      secondary: showWeapon ? secondaryWep : undefined,
      models, attachmentBones:catalog?.attachmentBones,
      weaponTracks: take?.mk11?.weaponTracks,
      grips: take?.mk11?.grips,
    };
    refStage?.setWeaponConfig(config);
    stage.setWeaponConfig({...config,
      hitWindow: showWeapon && take?.workshop ? { start: hitStart, end: hitEnd, show: showHitBox } : undefined,
    });
    stage.draw(current.current);
    refStage?.draw(current.current);
  }, [stage, refStage, catalog, tab, take?.workshop, take?.mk11, primaryWep, secondaryWep, models, hitStart, hitEnd, showHitBox, activeChain]);

  useEffect(() => {
    if (!stage || !duration) return;
    let raf = 0, last = performance.now(), lastDisplay = 0;
    stage.bones.visible = overlay;
    if (activeChain) chainClipRef.current = null;
    const paint = (now: number) => {
      const dt = Math.max(0, now - last) / 1000;
      last = now;

      if (activeChain) {
        if (playing) {
          current.current += dt * rate.current;
          if (current.current >= activeChain.timeline.totalDuration) {
            if (loop && !recording) current.current %= activeChain.timeline.totalDuration;
            else {
              current.current = activeChain.timeline.totalDuration;
              setPlaying(false);
            }
          }
        }
        const { segment, localClipTime } = sampleChainSegment(activeChain.timeline, current.current);
        if (segment) {
          const segMeta = catalog && slotMotion(catalog,segment.assignment);
          const cached = segMeta && activeChain.clips.get(segMeta.url);
          if (cached) {
            const segKey = `${segment.assignment.slot}:${segment.assignment.clipId}`;
            if (chainClipRef.current?.key !== segKey) {
              const corrected = correct(cached.clip, segment.assignment.edits, stage.rest);
              chainClipRef.current = { key: segKey, clip: corrected, meta: cached.meta };
              stage.setClip(corrected);
              stage.setRootMotion(cached.meta?.rootMotion ?? null, applyTravel);
              setChainInfo(describeMove(segMeta,cached));
              if (refStage) {
                setRefHasClip(refStage.setMove(segMeta.name,cached.meta));
              }
              const config = {
                primary: segment.assignment.primaryWeapon,
                secondary: segment.assignment.secondaryWeapon,
                models, attachmentBones: catalog?.attachmentBones,
                weaponTracks: cached.meta?.weaponTracks,
                grips: cached.meta?.grips,
              };
              refStage?.setWeaponConfig(config);
              stage.setWeaponConfig({...config,
                hitWindow: { start: segment.assignment.hitStart, end: segment.assignment.hitEnd, show: showHitBox },
              });
            }
            stage.draw(localClipTime);
            refStage?.draw(localClipTime);
          }
        }
      } else {
        const minT = take?.workshop ? Math.max(0, trimStart) : 0;
        const maxT = take?.workshop && trimEnd > minT ? Math.min(duration, trimEnd) : duration;
        if (playing) {
          current.current = advanceClip(current.current,dt*rate.current,minT,maxT,take?.workshop ? timeScaleRegions : [],loop && !recording);
          if (current.current >= maxT && (!loop || recording)) {
            setPlaying(false);
            if (recording && recorder.current?.state === 'recording') recorder.current.stop();
          }
        }
        if (playing && current.current < duration) desk.tick(current.current,rate.current);
        stage.draw(current.current);
        refStage?.draw(current.current);
      }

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
  }, [stage, refStage, catalog, playing, loop, duration, overlay, recording, desk, activeChain, take?.workshop, trimStart, trimEnd, timeScaleRegions, applyTravel, models, showHitBox]);

  function seek(t: number, play = false) {
    current.current = Math.max(0, Math.min(duration, t));
    desk.stop(current.current);
    setTime(current.current);
    setPlaying(play);
  }
  function toggle() {
    if (take?.workshop && !activeChain && (current.current >= trimEnd || current.current < trimStart)) seek(trimStart,true);
    else if (current.current >= duration) seek(0, true);
    else setPlaying(v => !v);
  }
  function step(frames: number) {
    seek((Math.round(current.current * fps) + frames) / fps);
  }
  useEffect(() => {
    function key(e: KeyboardEvent) {
      if (progress || recording || document.querySelector('dialog[open]')) return;
      const target = e.target as HTMLElement;
      if (e.key==='Escape') { setShowSave(false); setFocus(false); }
      if (editing && !/INPUT|TEXTAREA|SELECT/.test(target.tagName)) {
        if (e.code==='KeyZ' && (e.ctrlKey || e.metaKey)) { e.preventDefault();restoreTiming(e.shiftKey);return; }
        if (e.code==='KeyF' && !e.ctrlKey && !e.metaKey) {setFocus(v=>!v);return;}
        if (e.shiftKey && (e.key==='ArrowLeft' || e.key==='ArrowRight') && !activeChain) {
          e.preventDefault();
          const stops=[0,trimStart,trimEnd,hitStart,hitEnd,cancelTime,...peaks,
            ...(sequence?.map(s=>s.startFrame/fps) ?? []),duration].sort((a,b)=>a-b);
          const mark=e.key==='ArrowLeft' ? stops.filter(n=>n<current.current-.001).at(-1) : stops.find(n=>n>current.current+.001);
          if(mark!==undefined) seek(mark);return;
        }
      }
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
  function stopChain() {
    setActiveChain(null);chainClipRef.current=null;setChainInfo(null);
    seek(take?.workshop?trimStart:0);
  }
  function select(i: number) {
    job.current?.abort();setPending('');
    setActiveChain(null);
    chainClipRef.current = null;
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

  async function ensureMotionLoaded(m:Mk11MotionInfo, code:string, signal:AbortSignal):Promise<LoadedMove> {
    if(m.missingPart) throw Error(m.missingPart);
    if (!stage) throw new Error('角色尚未载入');
    signal.throwIfAborted();
    const cache=motionCache.current;
    const cached=cache.get(m.url);
    if (cached?.meta.char===code) {
      cache.delete(m.url);
      cache.set(m.url,cached);
      return cached;
    }
    let entry:LoadedMove;
    if (m.parts) {
      const parts=await Promise.all(m.parts.map(p=>ensureMotionLoaded(p,code,signal)));
      signal.throwIfAborted();
      entry=composeKombo(m,parts);
    } else {
      const [res,props]=await Promise.all([
        fetch(m.url,{cache:'no-store',signal}),
        m.gripUrl ? fetch(m.gripUrl,{cache:'no-store',signal}).then(r=>r.ok?r.json():undefined)
          .catch(()=>undefined) : undefined,
      ]);
      if (!res.ok) throw new Error('读取动作失败。'+m.sourceAnim);
      const text=await res.text();
      signal.throwIfAborted();
      const meta=(JSON.parse(text) as {mk11?:Mk11MotionMeta}).mk11;
      if (!meta || meta.char!==code) throw Error('动作来源与当前角色不符');
      entry={clip:readClip(text,stage.rest,m.name),meta};
      if(props && Object.keys(props).length) {
        meta.grips=[makeGripSpan(m.name,props,entry.clip.duration)];
      }
    }
    // Keep a whole combo resident, evicting older previews first.
    cache.set(m.url,entry);
    if (cache.size>40) cache.delete(cache.keys().next().value!);
    return entry;
  }

  async function selectWorkshopMotion(m:Mk11MotionInfo, preset?:SlotAssignment,
    context?:{cat:Mk11Catalog;bp:WeaponBlueprint;signal:AbortSignal}) {
    const cat=context?.cat ?? catalog;
    if (!stage || !cat) return;
    const bp=context?.bp ?? blueprint;
    const signal=context?.signal ?? startJob(motionKey(m));
    setError('');
    try {
      const {clip:loaded,meta}=await ensureMotionLoaded(m,cat.charCode,signal);
      if (signal.aborted || !meta) return;
      setActiveChain(null); chainClipRef.current=null;
      if (context) {
        setSelectedChar(cat.charCode);setCatalog(cat);setBlueprint(bp);
        setActiveSlot(preset?.slot ?? 'normal1');
        remember('character',cat.charCode);
      }
      remember('move.'+cat.charCode,motionKey(m));
      const info=describeMove(m,{clip:loaded,meta});
      setTakeInfo(info);
      const dur=loaded.duration;
      const next:Take={settings:defaults,edits:preset?.edits ?? [],original:loaded,
        title:motionTitle(m),detail:cat.charNameZh+' · '+meta.frames+' F · 位移 '+meta.rootDisplacementZ.toFixed(2)+' m',
        workshop:true,motionId:m.id,mk11:meta};
      setLibrary(prev=>[next,...prev.filter(v=>!v.workshop)]);
      setIndex(0);
      history.current={past:[],future:[]};
      if (preset) {
        const {trimStart,trimEnd,hitStart,hitEnd,cancelTime,timeScaleRegions}=preset;
        setTiming({trimStart,trimEnd:Math.min(dur,trimEnd),hitStart,hitEnd,cancelTime,timeScaleRegions});
        setPrimaryWep(preset.primaryWeapon);
        setSecondaryWep(preset.secondaryWeapon ?? defaultAttachment('','hidden',dur));
      } else {
        setTiming(initialTiming(dur,meta.peaks?.[0],meta.fps));
        const {primary,secondary}=autoLoadout(cat,m,meta,dur,bp.defaultPrimaryGear);
        setPrimaryWep(primary);
        setSecondaryWep(secondary);
      }
      current.current=preset?.trimStart ?? 0;
      setTime(current.current);setPlaying(true);
    } catch (e) { if (!signal.aborted) setError(errorText(e)); }
    finally { finishJob(signal); }
  }

  function assignCurrentToSlot(slotId: WeaponSlotId) {
    if (!ready || !take.motionId || activeChain || pending) {
      setError('请先从动作列表选择一个 MK11 招式。');
      return;
    }
    const assignment: SlotAssignment = {
      slot: slotId,
      clipId: take.motionId,
      moveListId: takeInfo?.moveCategory==='kombo' && !takeInfo.parts ? undefined : takeInfo?.moveListId ?? undefined,
      sourceAnim: take.mk11?.sourceAnim ?? take.title,
      trimStart,
      trimEnd: trimEnd > trimStart ? trimEnd : duration,
      hitStart,
      hitEnd,
      cancelTime,
      timeScaleRegions: [...timeScaleRegions],
      primaryWeapon: { ...primaryWep },
      secondaryWeapon: secondaryWep.mode !== 'hidden' ? { ...secondaryWep } : undefined,
      edits: [...take.edits],
    };
    setActiveSlot(slotId);
    setBlueprint(bp => ({
      ...bp,
      charCode: selectedChar || bp.charCode,
      defaultPrimaryGear: primaryWep.gearId || bp.defaultPrimaryGear,
      defaultSecondaryGear: secondaryWep.gearId || bp.defaultSecondaryGear,
      slots: { ...bp.slots, [slotId]: assignment },
    }));
  }

  async function playComboChain(slotIds: WeaponSlotId[], label: string) {
    const seq = slotIds.map(id => blueprint.slots[id]).filter((s): s is SlotAssignment => !!s);
    if (!seq.length) {
      setError('该连段对应的槽位尚未指派动作。');
      return;
    }
    if (!catalog) return;
    const signal=startJob('chain');
    setError('');
    try {
      // Keep the selected slots independent of eviction by their raw component clips.
      const clips=new Map<string,LoadedMove>();
      for (const s of seq) {
        const info=slotMotion(catalog,s);
        if (!info) throw Error('连段动作未在当前角色目录中。'+s.clipId);
        const data=await ensureMotionLoaded(info,catalog.charCode,signal);
        if (signal.aborted) return;
        clips.set(info.url,data);
      }
      const tl = buildChainTimeline(seq);
      chainClipRef.current = null;
      setActiveChain({ label, timeline: tl, clips });
      current.current = 0;
      setTime(0);
      setPlaying(true);
    } catch (e) {
      if(!signal.aborted) setError(errorText(e));
    } finally { finishJob(signal); }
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
    setActiveChain(null);
    job.current?.abort(); setPending('');
    const importJob = new AbortController();
    cancel.current = importJob;
    try {
      let added: Take;
      const title = file.name.replace(/\.[^.]+$/, '') || '我的动作';
      if (/\.json$/i.test(file.name)) {
        const original = readClip(await file.text(), stage.rest, title, await other?.text());
        added = savedTake(original, title);
      } else {
        setProgress('正在读取视频…');
        const { frames, hits, count } = await capture(file, importJob.signal, setProgress);
        importJob.signal.throwIfAborted();
        retarget(stage.rest, frames, defaults, title);
        const url = URL.createObjectURL(file);
        urls.current.add(url);
        added = { ...options, title, frames, video: url, detail: '识别 ' + hits + ' / ' + count + ' 帧' };
      }
      setLibrary(list => [added, ...list]);
      select(0);
      setTab(0);
    } catch (e) { if (!importJob.signal.aborted) setError(errorText(e)); }
    finally { setProgress(''); cancel.current = null; }
  }
  async function save(format: 'json' | 'glb' | 'webm', bake=false) {
    if (!stage || !clip) return;
    setShowSave(false);
    setError('');
    let stream: MediaStream | undefined;
    try {
      if (format !== 'webm') {
        setProgress('正在导出…');
        if (bake && catalog) {
          const parts=activeChain ? activeChain.timeline.segments.map(segment=>{
            const s=segment.assignment;
            const m=slotMotion(catalog,s);
            const item=m && activeChain.clips.get(m.url);
            if (!item) throw Error('请重新播放连段后导出');
            return {clip:correct(item.clip,s.edits,stage.rest),start:segment.segmentTrimStart,
              end:segment.segmentTrimEnd,regions:s.timeScaleRegions};
          }) : [{clip,start:trimStart,end:trimEnd,regions:timeScaleRegions}];
          const name=selectedChar+'-'+(activeChain?.label ?? clip.name)+'-edited';
          await saveClip(bakeMotion(name,parts,fps),format);
        } else await saveClip(clip, format);
        return;
      }
      setProgress('正在准备录制…');
      const start=take.workshop && !activeChain?trimStart:0;
      seek(start);
      if (cues.length && !muted) await desk.unlock();
      stage.draw(start);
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
      seek(start, true);
      setRecording(true);
      rec.start();
    } catch (e) {
      desk.endRecording();
      stream?.getTracks().forEach(t => t.stop());
      setError(errorText(e)); setRecording(false);
    }
    finally { setProgress(''); }
  }

  const frameProps={timing,change:changeTiming,duration,fps,time,seek,peaks,sequence,note:activeMotionInfo?.sequenceNote};
  // Time updates should not rebuild hundreds of search results.
  const browser=useMemo(()=> <MotionLibrary index={mk11Index} catalog={catalog} selected={selectedChar} active={activeMotionInfo}
    pending={pending} onCharacter={code=>void chooseCharacter(code)} onMotion={m=>void selectWorkshopMotion(m)}/>,
    [mk11Index,catalog,selectedChar,activeMotionInfo,pending,blueprint,stage]);
  function switchTab(i:number) {
    if (i===tab) return;
    job.current?.abort(); setPending('');
    if (i!==3) {
      setFocus(false);
      if (activeChain) stopChain();
    }
    setTab(i); setShowSave(false);
  }

  const busy = !!progress || recording;
  return <main className={[busy && 'busy',editing && 'workshop',focus && editing && 'focusMode'].filter(Boolean).join(' ')} onDragOver={e => e.preventDefault()}
    onDrop={e => { e.preventDefault(); void add(e.dataTransfer.files); }}>
    <header>
      <div className="brand">
        <svg width="35" height="40" viewBox="0 0 36 42" fill="none" stroke="currentColor" aria-hidden="true">
          <path d="M18 1 34 21 18 41 2 21Z M18 7 28 21 18 35 8 21Z M18 1V41 M2 21H34"/>
          <path d="M18 9 21 18 29 21 21 24 18 33 15 24 7 21 15 18Z" fill="currentColor"/>
        </svg>
        <h1>塞利姆<span>骨骼演播室</span></h1>
      </div>
      <nav aria-label="工作区">{['动作','校正','造型','武器工坊'].map((title,i)=>{
        const Icon=[Activity,SlidersHorizontal,Shirt,Swords][i];
        return <button key={title} aria-pressed={tab===i} disabled={busy} onClick={()=>switchTab(i)} className={tab===i?'chosen':''}><Icon/>{title}</button>;
      })}</nav>
      <div className="local"><i/>{editing && saved && Object.keys(blueprint.slots).length?'已存 '+Object.keys(blueprint.slots).length+' 个槽位':'本机运行'}</div>
      {editing && <div className="undoGroup">
        <button aria-label="撤销" title="撤销时间标记 Ctrl+Z" onClick={()=>restoreTiming()} disabled={busy||!!activeChain||!history.current.past.length}><Undo2/></button>
        <button aria-label="重做" title="重做时间标记 Ctrl+Shift+Z" onClick={()=>restoreTiming(true)} disabled={busy||!!activeChain||!history.current.future.length}><Redo2/></button>
      </div>}
      {recording ? <button className="primary" onClick={() => recorder.current?.stop()}>结束录制</button> :
      <div className="export">
        <button className="primary" disabled={busy || !clip || !!pending} onClick={() => setShowSave(!showSave)}>
          <Download/> 导出 <ChevronDown/></button>
        {showSave && <><button className="backdrop" aria-label="关闭导出" onClick={() => setShowSave(false)}/>
          <div className="saveMenu">
            {ready && <>
              <button onClick={()=>save('json',true)}><FileJson/>{activeChain?'调速连段':'裁切与调速'} <small>JSON</small></button>
              <button onClick={()=>save('glb',true)}><Move3D/>{activeChain?'调速连段':'裁切与调速'} <small>GLB</small></button>
            </>}
            <button onClick={() => save('webm')}><Film/>录制当前视角 <small>WebM</small></button>
            {!activeChain && <>
              <button onClick={() => save('glb')}><Move3D/>{sequence?'整套连招与角色':ready?'单招原片与角色':'角色与动画'} <small>GLB</small></button>
              <button onClick={() => save('json')}><FileJson/>{sequence?'保存整套连招':ready?'保存单招原片':'保存动作'} <small>JSON</small></button>
            </>}
          </div></>}
      </div>}
    </header>
    <section className="workspace">
      {editing && browser}
      <div className={'view' + (showRefView && refLayout === 'split' ? ' split' : '')}>
        {showRefView && <div className={'refPane ' + refLayout}>
          <div className="refCanvas" ref={refHost}/>
          <div className="refHeader">
            <div className="refTitle">
              <b>{catalog?.charNameZh ?? selectedChar}</b><small>原版 2D</small>
            </div>
            <button onClick={() => refStage?.reset2D()} title="还原2D正侧面">回正2D</button>
          </div>
          {refError ? <div className="refEmpty">参考模型不可用，仍可在 3D 视图编辑。</div> :
            !refStage ? <div className="refEmpty"><LoaderCircle className="spin"/>正在载入参考…</div> :
            !refHasClip && <div className="refEmpty">此片段没有原版对照，可关闭原版 2D 查看完整舞台。</div>}
        </div>}
        <div className="cerimPane">
          <div className="canvas" ref={host}/>
          {editing && <span className="stageTag">塞利姆 <small>3D</small></span>}
        </div>
        <div className="viewbar">
          <div className="identity"><b>{stage?.profile.name ?? 'Cerim'}</b><span>塞利姆</span></div>
          {!!cues.length && <button className={'soundToggle'+(audible ? ' active':'')} disabled={busy}
            aria-pressed={audible} aria-label={audible ? '静音' : '开启音效'} title={audible ? '静音' : '开启动作音效'}
            onClick={() => audible ? setMuted(true) : void enableSound()}>
            {audible ? <Volume2/> : <VolumeX/>}{!audible && '开启音效'}
          </button>}
          {!!catalog?.reference && (ready || activeChain) && <>
            <button className={showRef2D ? 'active' : ''} aria-pressed={showRef2D} title="原版 2D 平面对比"
              onClick={() => setShowRef2D(v => !v)}><Columns2/>原版2D</button>
            {showRef2D && <button title="切换分屏/画中画"
              onClick={() => setRefLayout(l => l === 'split' ? 'pip' : 'split')}>
              {refLayout === 'split' ? <PictureInPicture2/> : <Columns2/>}
              {refLayout === 'split' ? '画中画' : '分屏'}
            </button>}
          </>}
          <div className="camGroup" role="group" aria-label="机位预设">
            {([['studio','演播室'], ['isometric','俯视角'], ['side','侧面'], ['top','顶视']] as const).map(([p, label]) =>
              <button key={p} className={'camBtn' + (camPreset === p ? ' active' : '')}
                onClick={() => { setCamPreset(p); stage?.setCamera(p); }}>{label}</button>)}
          </div>
          <button className={combatGrid ? 'active' : ''} aria-pressed={combatGrid} title="战斗网格"
            onClick={() => setCombatGrid(v => !v)}><Grid3x3/>网格</button>
          <button className={applyTravel ? 'active' : ''} aria-pressed={applyTravel} title="根位移"
            onClick={() => setApplyTravel(v => !v)}><Navigation/>位移</button>
          <button className={overlay ? 'active' : ''} aria-pressed={overlay} onClick={() => setOverlay(!overlay)}><ScanLine/>骨架</button>
          <button title="正面" aria-label="正面" onClick={() => { setCamPreset('studio'); stage?.home(0); }}><Crosshair/></button>
          <button title="还原视角" aria-label="还原视角" onClick={() => { setCamPreset('studio'); stage?.home(); }}><Maximize/></button>
          {editing && <button title="放大预览 F" aria-label="放大预览" aria-pressed={focus} onClick={()=>setFocus(v=>!v)}>{focus?<Minimize2/>:<Expand/>}</button>}
        </div>
        {activeChain && <div className="chainBanner">
          <span>连段串播：{activeChain.label}</span>
          <button className="miniBtn" onClick={stopChain}>停止串播</button>
        </div>}
        {take?.video && <div className="mini"><video key={take.video} ref={video} muted playsInline src={take.video}/><small>参考视频</small></div>}
        {editing && activeMotionInfo ? <div className="tip"><b>{motionTitle(activeMotionInfo)}</b>
          <span>{sequence ? ('第 '+currentPart+' / '+sequence.length+' 段'+(activeMotionInfo.sequenceNote?' · 参见衔接说明':''))
            : activeMotionInfo.moveName!==motionTitle(activeMotionInfo) ? activeMotionInfo.moveName : activeMotionInfo.name}</span>
          {!activeChain && equipped && <span className="gearLabel" title={'双视图挂载 · '+equipped}>{equipped}</span>}
        </div>
          : <div className="tip"><Orbit/>拖动旋转 · 滚轮缩放 · 右键平移</div>}
        {!!pending && !error && <div className="waiting" role="status"><LoaderCircle className="spin"/> 正在载入动作</div>}
        {(!stage || progress) && !error && <div className="loading"><LoaderCircle className="spin"/>
          {progress || '正在装配角色…'}
          {cancel.current && <button onClick={() => cancel.current?.abort()}>取消</button>}</div>}
        {error && <div className="message" role="alert">{error}<button aria-label="关闭提示" onClick={() => setError('')}><X/></button></div>}
        {recording && <div className="rec">● 录制中</div>}
      </div>
      <aside>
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
          {editing && catalog && <WorkshopPanel key={catalog.charCode} catalog={catalog} move={activeMotionInfo}
            activeSlot={activeSlot} selectSlot={setActiveSlot} primary={primaryWep} secondary={secondaryWep}
            autoEquip={()=>{
              if (!activeMotionInfo || !take.mk11) return;
              const {primary,secondary}=autoLoadout(catalog,activeMotionInfo,take.mk11,duration);
              setPrimaryWep(primary);
              setSecondaryWep(secondary);
            }}
            setPrimary={setPrimaryWep} setSecondary={setSecondaryWep} tracks={Object.keys(take.mk11?.weaponTracks ?? {})}
            grips={take.mk11?.grips}
            duration={duration} travel={activeChain?chainClipRef.current?.meta?.rootDisplacementZ:take.mk11?.rootDisplacementZ}
            blueprint={blueprint} loadSlot={id=>{
              setActiveSlot(id);
              const s=blueprint.slots[id];
              if(s) {
                const m=slotMotion(catalog,s);
                if(m) void selectWorkshopMotion(m,s);
                else setError('当前角色包缺少该动作。');
              }
            }} clearSlot={id=>{
              if(activeChain) stopChain();
              setBlueprint(bp=>{const slots={...bp.slots};delete slots[id];return {...bp,slots};});
            }} assign={()=>assignCurrentToSlot(activeSlot)} importFile={file=>void importBlueprint(file)}
            chain={playComboChain} stop={stopChain} chaining={!!activeChain} loading={!!pending} ready={ready} saved={saved}>
            <FrameEditor {...frameProps} showHitBox={showHitBox} toggleHit={()=>setShowHitBox(v=>!v)}/>
          </WorkshopPanel>}
          {editing && !catalog && <div className="emptyLibrary"><SlidersHorizontal/><b>动作配置</b><p>选好动作后可调帧、挂载并分配槽位。</p></div>}
        </div>}
      </aside>
      <footer>
        <div className="controls">
          {editing && <div className="frameReadout">
            <FrameNumber label="当前帧" value={time*fps} max={duration*fps} onChange={f=>seek(f/fps)}/>
            <span>/ {Math.round(duration*fps)} F</span><small>{time.toFixed(2)} s</small>
          </div>}
          {editing && <div className="legendItems"><span>裁切</span><span>命中</span><span>取消</span><span>调速</span></div>}
          <button title="上一帧" aria-label="上一帧" onClick={() => step(-1)}><SkipBack/></button>
          <button className="play" title="空格键" aria-label={playing ? '暂停' : '播放'} onClick={toggle}>{playing ? <Pause/> : <Play/>}</button>
          <button title="下一帧" aria-label="下一帧" onClick={() => step(1)}><SkipForward/></button>
          <button title="循环" aria-label="循环" aria-pressed={loop} className={loop ? 'gold' : ''} onClick={() => setLoop(!loop)}><Repeat2/></button>
          {!editing && <><b>{activeChain ? activeChain.label : take?.title}</b><span className="time">{clock(time)}<em> / {clock(duration)}</em></span></>}
          <SpeedControl disabled={busy} onChange={speed => { rate.current = speed; }}/>
        </div>
        {editing && ready ? <FrameTimeline {...frameProps} chain={activeChain?.timeline}/> : <div className="timeline">
          <div className="ruler">{Array.from({ length: 11 }, (_, i) => <span key={i}>{(i * duration / 10).toFixed(2)}</span>)}</div>
          <div className="track">
            {take?.workshop && !activeChain && duration > 0 && <>
              {trimStart > 0 && <div className="trimMask" style={{ left: 0, width: (trimStart / duration * 100) + '%' }}/>}
              {trimEnd > trimStart && trimEnd < duration && <div className="trimMask" style={{ left: (trimEnd / duration * 100) + '%', right: 0 }}/>}
              {hitEnd > hitStart && <div className="hitBand" style={{ left: (hitStart / duration * 100) + '%', width: ((hitEnd - hitStart) / duration * 100) + '%' }}/>}
              {cancelTime > 0 && cancelTime < duration && <div className="cancelTick" style={{ left: (cancelTime / duration * 100) + '%' }}/>}
            </>}
            <span style={{ width: (time / (duration || 1) * 100) + '%' }}/>
            {timeline?.bounces.map(t => <i key={t} style={{ left: t * 100 / duration + '%' }}/>)}
            {take?.edits.map((k, i) => <Diamond key={i} style={{ left: k.time * 100 / duration + '%' }}/>)}</div>
          <input type="range" aria-label="时间轴" min={0} step="any" max={duration || 1} value={time} onChange={e => seek(+e.target.value)}/>
        </div>}
      </footer>
    </section>
  </main>;
}
createRoot(document.getElementById('app')!).render(<App/>);
