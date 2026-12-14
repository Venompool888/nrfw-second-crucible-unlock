import { useEffect, useMemo, useRef, useState } from 'react';
import { createRoot } from 'react-dom/client';
import {
  Activity, Check, ChevronDown, Columns2, Crosshair, Diamond, Download,
  FileJson, Film, Footprints, Grid3x3, Hand, LoaderCircle, Maximize, Move3D, Navigation, Orbit, Pause, PersonStanding,
  PictureInPicture2, Play, Plus, Repeat2, RotateCcw, ScanLine, Shirt, SkipBack, SkipForward, SlidersHorizontal, Swords, Trash2, Upload, Volume2, VolumeX, X,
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
  buildChainTimeline, defaultAttachment, formatInputToken, MOVE_CATEGORY_LABELS, parseBlueprint, sampleChainSegment, serializeBlueprint,
  WEAPON_SLOTS, type ChainTimeline, type Mk11Catalog, type Mk11CharacterIndex, type Mk11MotionInfo,
  type Mk11MotionMeta, type SlotAssignment, type TimeScaleRegion, type WeaponAttachMode,
  type WeaponAttachment, type WeaponBlueprint, type WeaponSlotId,
} from './weapon.ts';
import './style.css';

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
  const [tab, setTab] = useState(0);
  const [error, setError] = useState('');
  const [progress, setProgress] = useState('');
  const [overlay, setOverlay] = useState(false);
  const [combatGrid, setCombatGrid] = useState(false);
  const [applyTravel, setApplyTravel] = useState(true);
  const [camPreset, setCamPreset] = useState<CameraPreset>('studio');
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
  const blueprintInput = useRef<HTMLInputElement>(null);

  // Weapon workshop state
  const refHost = useRef<HTMLDivElement>(null);
  const [refStage, setRefStage] = useState<Mk11RefStage>();
  const [showRef2D, setShowRef2D] = useState(true);
  const [refLayout, setRefLayout] = useState<'split' | 'pip'>('split');
  const [refHasClip, setRefHasClip] = useState(true);
  const [moveMode, setMoveMode] = useState<'movelist' | 'all'>('movelist');
  const [activeMotionInfo, setActiveMotionInfo] = useState<Mk11MotionInfo | null>(null);
  const [mk11Index, setMk11Index] = useState<Mk11CharacterIndex>();
  const [selectedChar, setSelectedChar] = useState('');
  const [catalog, setCatalog] = useState<Mk11Catalog>();
  const [motionSearch, setMotionSearch] = useState('');
  const [motionCat, setMotionCat] = useState('全部');
  const [activeSlot, setActiveSlot] = useState<WeaponSlotId>('normal1');
  const [primaryWep, setPrimaryWep] = useState<WeaponAttachment>(() => defaultAttachment('', 'hidden', 10));
  const [secondaryWep, setSecondaryWep] = useState<WeaponAttachment>(() => defaultAttachment('', 'hidden', 10));
  const [showHitBox, setShowHitBox] = useState(true);
  const [trimStart, setTrimStart] = useState(0);
  const [trimEnd, setTrimEnd] = useState(0);
  const [hitStart, setHitStart] = useState(0);
  const [hitEnd, setHitEnd] = useState(0);
  const [cancelTime, setCancelTime] = useState(0);
  const [timeScaleRegions, setTimeScaleRegions] = useState<TimeScaleRegion[]>([]);
  const [blueprint, setBlueprint] = useState<WeaponBlueprint>({
    format: 'cerim.weapon-blueprint/1',
    charCode: 'SCO',
    name: '新武器蓝图',
    slots: {},
  });
  const [activeChain, setActiveChain] = useState<{ label: string; timeline: ChainTimeline } | null>(null);
  const chainClipRef = useRef<{ key: string; clip: AnimationClip; meta?: Mk11MotionMeta } | null>(null);
  const motionCache = useRef(new Map<string, { clip: AnimationClip; meta?: Mk11MotionMeta }>());

  const take = library[index];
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
  const fps = take?.mk11?.fps ?? timeline?.fps ?? 24;
  const chapter = timeline?.chapters.filter(c => c.time <= time + .00001).at(-1);
  const cursor = take?.edits.find(k => k.bone === bone && Math.abs(k.time - time) < .001);
  const angles = cursor?.angles ?? [0, 0, 0];

  const weaponUrlById = useMemo(() => {
    const map: Record<string, string> = {};
    for (const w of catalog?.weapons ?? []) map[w.id] = w.url;
    return map;
  }, [catalog]);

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

      try {
        const idxRes = await fetch('/mk11/index.json', { cache: 'no-store' });
        if (idxRes.ok && idxRes.headers.get('content-type')?.includes('application/json')) {
          const idxData = await idxRes.json() as Mk11CharacterIndex;
          if (active && idxData.format === 'cerim.mk11-index/1' && idxData.characters.length) {
            setMk11Index(idxData);
            setSelectedChar(idxData.characters[0].code);
          }
        }
      } catch { /* Optional local MK11 workshop data not exported yet */ }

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

  // Load selected MK11 character catalog
  useEffect(() => {
    if (!selectedChar || !mk11Index) return;
    const entry = mk11Index.characters.find(c => c.code === selectedChar);
    if (!entry) return;
    let active = true;
    fetch(entry.catalogUrl, { cache: 'no-store' }).then(async r => {
      if (!r.ok) return;
      const cat = await r.json() as Mk11Catalog;
      if (!active || cat.format !== 'cerim.mk11-workshop/1') return;
      setCatalog(cat);
      const preferredPrimary = cat.weapons.find(w => /Katana|Staff|Axe|Nunchaku/i.test(w.id))?.id ?? cat.weapons[0]?.id ?? '';
      const preferredSecondary = cat.weapons.find(w => /Tanto|Kunai|Spear|Glaive/i.test(w.id) && w.id !== preferredPrimary)?.id ?? '';
      setPrimaryWep(prev => prev.gearId ? prev : defaultAttachment(preferredPrimary, preferredPrimary ? 'rightHand' : 'hidden', 10));
      setSecondaryWep(prev => prev.gearId ? prev : defaultAttachment(preferredSecondary, 'hidden', 10));
      setBlueprint(bp => ({
        ...bp,
        charCode: cat.charCode,
        defaultPrimaryGear: bp.defaultPrimaryGear || preferredPrimary,
        defaultSecondaryGear: bp.defaultSecondaryGear || preferredSecondary,
      }));
    }).catch(e => { if (active) setError('载入 MK11 目录失败：' + errorText(e)); });
    return () => { active = false; };
  }, [selectedChar, mk11Index]);

  useEffect(() => {
    if (!stage) return;
    stage.setCombatGrid(combatGrid);
  }, [stage, combatGrid]);

  const showRefView = !!(catalog?.reference && showRef2D && (tab === 3 || take?.workshop || activeChain));

  useEffect(() => {
    if (!showRefView || !catalog?.reference || !refHost.current) {
      setRefStage(undefined);
      return;
    }
    let active = true;
    let instance: Mk11RefStage | undefined;
    loadMk11RefStage(refHost.current, catalog.reference).then(s => {
      if (!active) return s.dispose();
      instance = s;
      setRefStage(s);
    }).catch(() => {});
    return () => {
      active = false;
      instance?.dispose();
      setRefStage(undefined);
    };
  }, [showRefView, catalog?.reference]);

  useEffect(() => {
    if (!refStage || activeChain) return;
    const animKey = activeMotionInfo?.name ?? catalog?.motions.find(m => m.inMoveList)?.name ?? catalog?.motions[0]?.name;
    if (animKey) {
      setRefHasClip(refStage.setMove(animKey));
      refStage.draw(current.current);
    }
  }, [refStage, activeMotionInfo, catalog, activeChain]);

  useEffect(() => {
    if (!refStage) return;
    const url = primaryWep.mode !== 'hidden' ? (weaponUrlById[primaryWep.gearId] ?? null) : null;
    refStage.setWeapon(url, primaryWep.mode === 'leftHand' ? 'left' : 'right');
  }, [refStage, primaryWep.gearId, primaryWep.mode, weaponUrlById]);

  useEffect(() => {
    if (!stage || !clip || activeChain) return;
    stage.setClip(clip);
    stage.setRootMotion(take?.mk11?.rootMotion ?? null, applyTravel);
    stage.draw(current.current);
    refStage?.draw(current.current);
  }, [stage, refStage, clip, take?.mk11, applyTravel, activeChain]);

  useEffect(() => {
    if (!stage || activeChain) return;
    const showWeapon = tab === 3 || !!take?.workshop;
    stage.setWeaponConfig({
      primary: showWeapon ? primaryWep : undefined,
      secondary: showWeapon ? secondaryWep : undefined,
      weaponUrlById,
      weaponTracks: take?.mk11?.weaponTracks,
      hitWindow: showWeapon && take?.workshop ? { start: hitStart, end: hitEnd, show: showHitBox } : undefined,
    });
    stage.draw(current.current);
  }, [stage, tab, take?.workshop, take?.mk11, primaryWep, secondaryWep, weaponUrlById, hitStart, hitEnd, showHitBox, activeChain]);

  useEffect(() => {
    if (!stage || !duration) return;
    let raf = 0, last = performance.now(), lastDisplay = 0;
    stage.bones.visible = overlay;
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
          const cached = motionCache.current.get(segment.assignment.clipId);
          if (cached) {
            const segKey = `${segment.assignment.slot}:${segment.assignment.clipId}`;
            if (chainClipRef.current?.key !== segKey) {
              const corrected = correct(cached.clip, segment.assignment.edits, stage.rest);
              chainClipRef.current = { key: segKey, clip: corrected, meta: cached.meta };
              stage.setClip(corrected);
              stage.setRootMotion(cached.meta?.rootMotion ?? null, applyTravel);
              const segMeta = catalog?.motions.find(m => m.id === segment.assignment.clipId);
              if (segMeta) {
                setActiveMotionInfo(segMeta);
                if (refStage) setRefHasClip(refStage.setMove(segMeta.name));
              }
              stage.setWeaponConfig({
                primary: segment.assignment.primaryWeapon,
                secondary: segment.assignment.secondaryWeapon,
                weaponUrlById,
                weaponTracks: cached.meta?.weaponTracks,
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
          let localScale = 1;
          if (take?.workshop && timeScaleRegions.length) {
            for (const r of timeScaleRegions) {
              if (current.current >= r.start && current.current <= r.end) localScale = r.scale;
            }
          }
          current.current += dt * rate.current * Math.max(.1, Math.min(4, localScale));
          if (current.current >= maxT) {
            if (loop && !recording) current.current = minT + ((current.current - minT) % Math.max(1e-4, maxT - minT));
            else {
              current.current = maxT;
              setPlaying(false);
            }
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
  }, [stage, refStage, catalog, playing, loop, duration, overlay, recording, desk, activeChain, take?.workshop, trimStart, trimEnd, timeScaleRegions, applyTravel, weaponUrlById, showHitBox]);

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

  async function ensureMotionLoaded(m: Mk11MotionInfo) {
    if (!stage) throw new Error('角色尚未载入');
    const cached = motionCache.current.get(m.id);
    if (cached) return cached;
    const res = await fetch(m.url, { cache: 'no-store' });
    if (!res.ok) throw new Error('读取动作失败：' + m.sourceAnim);
    const text = await res.text();
    const parsed = JSON.parse(text) as { mk11?: Mk11MotionMeta };
    const loadedClip = readClip(text, stage.rest, m.name);
    const entry = { clip: loadedClip, meta: parsed.mk11 };
    motionCache.current.set(m.id, entry);
    return entry;
  }

  async function selectWorkshopMotion(m: Mk11MotionInfo, presetSlot?: SlotAssignment) {
    if (!stage) return;
    setError('');
    setActiveChain(null);
    chainClipRef.current = null;
    try {
      const { clip: loadedClip, meta } = await ensureMotionLoaded(m);
      setActiveMotionInfo(m);
      const dur = loadedClip.duration;
      const newTake: Take = {
        settings: defaults,
        edits: presetSlot?.edits ? [...presetSlot.edits] : [],
        original: loadedClip,
        title: m.moveNameZh ? `${m.moveNameZh}${m.moveName ? ` · ${m.moveName}` : ''}` : `${m.category} · ${m.name}`,
        detail: `${m.frames}f · 位移 ${m.rootDisplacementZ.toFixed(2)}m`,
        workshop: true,
        motionId: m.id,
        mk11: meta,
      };
      setLibrary(prev => {
        const existingIdx = prev.findIndex(v => v.workshop);
        if (existingIdx >= 0) {
          const next = [...prev];
          next[existingIdx] = newTake;
          setIndex(existingIdx);
          return next;
        }
        setIndex(0);
        return [newTake, ...prev];
      });

      if (presetSlot) {
        setTrimStart(presetSlot.trimStart);
        setTrimEnd(presetSlot.trimEnd);
        setHitStart(presetSlot.hitStart);
        setHitEnd(presetSlot.hitEnd);
        setCancelTime(presetSlot.cancelTime);
        setTimeScaleRegions([...presetSlot.timeScaleRegions]);
        setPrimaryWep({ ...presetSlot.primaryWeapon });
        if (presetSlot.secondaryWeapon) setSecondaryWep({ ...presetSlot.secondaryWeapon });
      } else {
        setTrimStart(0);
        setTrimEnd(Number(dur.toFixed(3)));
        const pk = m.peaks?.[0] ?? dur * 0.35;
        setHitStart(Number(Math.max(0, pk - 0.05).toFixed(3)));
        setHitEnd(Number(Math.min(dur, pk + 0.12).toFixed(3)));
        setCancelTime(Number(Math.max(0, dur - 0.12).toFixed(3)));
        setTimeScaleRegions([]);

        const trackKeys = Object.keys(meta?.weaponTracks ?? {});
        const preferredGear = m.weaponSlot === 'gear_c'
          ? (catalog?.weapons.find(w => /_GEAR_C_/i.test(w.id))?.id ?? blueprint.defaultSecondaryGear ?? blueprint.defaultPrimaryGear)
          : m.weaponSlot === 'gear_b'
            ? (catalog?.weapons.find(w => /_GEAR_B_.*(Katana|Blade|Sword|Staff)/i.test(w.id))?.id ?? catalog?.weapons.find(w => /_GEAR_B_/i.test(w.id))?.id ?? blueprint.defaultPrimaryGear)
            : undefined;
        const preferredTrack = m.weaponSlot === 'gear_c'
          ? (trackKeys.find(k => /Spear|Kunai|Chain|Dart/i.test(k)) ?? trackKeys[0])
          : (trackKeys.find(k => /Sword|Katana|Blade/i.test(k)) ?? trackKeys[0]);

        if (trackKeys.length > 0) {
          setPrimaryWep(prev => ({
            ...prev,
            gearId: preferredGear || prev.gearId || blueprint.defaultPrimaryGear || catalog?.weapons[0]?.id || '',
            mode: 'track6dof',
            companionKey: preferredTrack,
            showStart: 0,
            showEnd: Number(dur.toFixed(3)),
          }));
        } else {
          setPrimaryWep(prev => ({
            ...prev,
            gearId: preferredGear || prev.gearId,
            mode: prev.mode === 'track6dof' ? 'rightHand' : prev.mode,
            companionKey: undefined,
            showStart: 0,
            showEnd: Number(dur.toFixed(3)),
          }));
        }
      }
      current.current = presetSlot?.trimStart ?? 0;
      setTime(current.current);
      setPlaying(true);
    } catch (e) {
      setError(errorText(e));
    }
  }

  function assignCurrentToSlot(slotId: WeaponSlotId) {
    if (!take?.workshop || !take.motionId) {
      setError('请先从动作列表选择一个 MK11 招式。');
      return;
    }
    const assignment: SlotAssignment = {
      slot: slotId,
      clipId: take.motionId,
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
    setError('');
    try {
      for (const s of seq) {
        const info = catalog?.motions.find(m => m.id === s.clipId);
        if (info) await ensureMotionLoaded(info);
        else if (!motionCache.current.has(s.clipId)) throw new Error('连段动作未在当前角色目录中：' + s.clipId);
      }
      const tl = buildChainTimeline(seq);
      chainClipRef.current = null;
      setActiveChain({ label, timeline: tl });
      current.current = 0;
      setTime(0);
      setPlaying(true);
    } catch (e) {
      setError(errorText(e));
    }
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

  const filteredMotions = useMemo(() => {
    const list = catalog?.motions ?? [];
    const q = motionSearch.trim().toLowerCase();
    const base = moveMode === 'movelist'
      ? list.filter(m => m.inMoveList).sort((a, b) => (a.moveOrder ?? 9999) - (b.moveOrder ?? 9999))
      : list;
    return base.filter(m => {
      if (moveMode === 'movelist') {
        if (motionCat !== '全部' && (MOVE_CATEGORY_LABELS[m.moveCategory ?? ''] ?? m.moveCategory) !== motionCat) return false;
      } else {
        if (motionCat === '持械' && !m.weaponTrackKeys.length) return false;
        if (motionCat !== '全部' && motionCat !== '持械' && m.category !== motionCat) return false;
      }
      if (q) {
        const hay = `${m.moveNameZh ?? ''} ${m.moveName ?? ''} ${(m.inputs ?? []).join(',')} ${m.name} ${m.sourceAnim}`.toLowerCase();
        if (!hay.includes(q)) return false;
      }
      return true;
    });
  }, [catalog, moveMode, motionSearch, motionCat]);

  const categories = useMemo(() => {
    if (moveMode === 'movelist') {
      const set = new Set<string>(['全部']);
      for (const m of catalog?.motions ?? []) {
        if (m.inMoveList && m.moveCategory) set.add(MOVE_CATEGORY_LABELS[m.moveCategory] ?? m.moveCategory);
      }
      return [...set];
    }
    const set = new Set<string>(['全部', '持械']);
    for (const m of catalog?.motions ?? []) if (m.category) set.add(m.category);
    return [...set];
  }, [catalog, moveMode]);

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
      <div className={'view' + (showRefView && refLayout === 'split' ? ' split' : '')}>
        {showRefView && <div className={'refPane ' + refLayout}>
          <div className="refCanvas" ref={refHost}/>
          <div className="refHeader">
            <div className="refTitle">
              <b>{catalog?.charNameZh ?? selectedChar} 原版 2D</b>
              <span>{activeMotionInfo?.moveNameZh ?? activeMotionInfo?.name ?? '待机预览'}</span>
              {activeMotionInfo?.moveName && activeMotionInfo.moveName !== activeMotionInfo.moveNameZh && (
                <small>({activeMotionInfo.moveName})</small>
              )}
              {!!activeMotionInfo?.inputs?.length && (
                <span className="inputPills">
                  {activeMotionInfo.inputs.map((tok, idx) => <kbd className="keycap" key={idx}>{formatInputToken(tok)}</kbd>)}
                </span>
              )}
            </div>
            <button onClick={() => refStage?.reset2D()} title="还原2D正侧面">回正2D</button>
          </div>
          {!refHasClip && <div className="refEmpty">该原始动画片段未收录在原版 2D 招式合集中，可在上方切回「招式表」查看带原版对比的招式。</div>}
        </div>}
        <div className="cerimPane">
          <div className="canvas" ref={host}/>
        </div>
        <div className="viewbar">
          <div className="identity"><b>{stage?.profile.name ?? 'Cerim'}</b><span>塞利姆</span></div>
          {!!cues.length && <button className={'soundToggle'+(audible ? ' active':'')} disabled={busy}
            aria-pressed={audible} aria-label={audible ? '静音' : '开启音效'} title={audible ? '静音' : '开启动作音效'}
            onClick={() => audible ? setMuted(true) : void enableSound()}>
            {audible ? <Volume2/> : <VolumeX/>}{!audible && '开启音效'}
          </button>}
          {!!catalog?.reference && (tab === 3 || take?.workshop || activeChain) && <>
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
        </div>
        {activeChain && <div className="chainBanner">
          <span>连段串播：{activeChain.label}</span>
          <button className="miniBtn" onClick={() => { setActiveChain(null); chainClipRef.current = null; seek(0, false); }}>停止串播</button>
        </div>}
        {take?.video && <div className="mini"><video key={take.video} ref={video} muted playsInline src={take.video}/><small>参考视频</small></div>}
        <div className="tip"><Orbit/>拖动旋转 · 滚轮缩放 · 右键平移</div>
        {(!stage || progress) && !error && <div className="loading"><LoaderCircle className="spin"/>
          {progress || '正在装配角色…'}
          {cancel.current && <button onClick={() => cancel.current?.abort()}>取消</button>}</div>}
        {error && <div className="message" role="alert">{error}<button aria-label="关闭提示" onClick={() => setError('')}><X/></button></div>}
        {recording && <div className="rec">● 录制中</div>}
      </div>
      <aside>
        <nav>{['动作','校正','造型','武器工坊'].map((title, i) => {
          const Icon = [Activity, SlidersHorizontal, Shirt, Swords][i];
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
          {tab === 3 && <>
            <div className="sectionTitle">MK11 角色包<small>{catalog ? `${catalog.weapons.length} 武器 / ${catalog.motions.length} 招` : '未导出'}</small></div>
            {!mk11Index?.characters.length ? (
              <p>本机尚未导出 MK11 武器包。请先填写 <code>studio.local.json</code> 并运行 <code>npm run studio:mk11 -- --char SCO</code>。</p>
            ) : <>
              <select aria-label="选择角色包" value={selectedChar} onChange={e => setSelectedChar(e.target.value)}>
                {mk11Index.characters.map(c => <option key={c.code} value={c.code}>
                  {c.nameZh && c.nameZh !== c.code ? `${c.nameZh} (${c.code})` : c.code} · {c.motionCount} 动作 / {c.weaponCount} 武器
                </option>)}
              </select>

              <div className="modeTabs" role="tablist" aria-label="浏览模式">
                <button className={moveMode === 'movelist' ? 'chosen' : ''}
                  onClick={() => { setMoveMode('movelist'); setMotionCat('全部'); }}>招式表</button>
                <button className={moveMode === 'all' ? 'chosen' : ''}
                  onClick={() => { setMoveMode('all'); setMotionCat('全部'); }}>全部原始动画</button>
              </div>

              <div className="sectionTitle">{moveMode === 'movelist' ? '招式表' : '原始动画'}<small>{filteredMotions.length}</small></div>
              <div className="workshopFilter">
                <input className="workshopSearch" placeholder="搜索招名 / 指令 / 英文（如 飞镖 / Spear / 2,1,2）" value={motionSearch}
                  onChange={e => setMotionSearch(e.target.value)}/>
                <div className="chipRow">
                  {categories.map(c => <button key={c} className={'chip' + (motionCat === c ? ' chosen' : '')}
                    onClick={() => setMotionCat(c)}>{c}</button>)}
                </div>
              </div>
              <div className="library" style={{ maxHeight: '26vh' }}>
                {filteredMotions.map(m => <button key={m.id}
                  className={'take' + (take.motionId === m.id ? ' chosen' : '')}
                  onClick={() => void selectWorkshopMotion(m)}>
                  <Swords/>
                  <div>
                    <strong>{m.moveNameZh ?? m.name}</strong>
                    <small>
                      {m.moveName && m.moveName !== m.moveNameZh ? `${m.moveName} · ` : ''}
                      {m.inputs?.length ? m.inputs.map(formatInputToken).join(' ') + ' · ' : ''}
                      {m.rootDisplacementZ.toFixed(2)}m
                      {m.weaponTrackKeys.length ? ' · 持械轨' : ''}
                    </small>
                  </div>
                  <small>{m.duration.toFixed(2)}s</small>
                </button>)}
              </div>

              <div className="sectionTitle">武器挂载（主手 / 副手）</div>
              <label className="line">主武器
                <select aria-label="主武器模型" value={primaryWep.gearId}
                  onChange={e => setPrimaryWep(p => ({ ...p, gearId: e.target.value, mode: p.mode === 'hidden' && e.target.value ? 'rightHand' : p.mode }))}>
                  <option value="">（无）</option>
                  {catalog?.weapons.map(w => <option key={w.id} value={w.id}>{w.id}</option>)}
                </select>
              </label>
              <label className="line">驱动方式
                <select aria-label="主武器驱动方式" value={primaryWep.mode}
                  onChange={e => setPrimaryWep(p => ({ ...p, mode: e.target.value as WeaponAttachMode }))}>
                  <option value="track6dof">6DoF 伴随轨</option>
                  <option value="rightHand">右手挂点</option>
                  <option value="leftHand">左手挂点</option>
                  <option value="hidden">隐藏</option>
                </select>
              </label>
              {primaryWep.mode === 'track6dof' && !!Object.keys(take.mk11?.weaponTracks ?? {}).length && (
                <label className="line">伴随轨
                  <select aria-label="伴随武器轨道" value={primaryWep.companionKey ?? ''}
                    onChange={e => setPrimaryWep(p => ({ ...p, companionKey: e.target.value }))}>
                    {Object.keys(take.mk11?.weaponTracks ?? {}).map(k => <option key={k} value={k}>{k.split('.').at(-1)}</option>)}
                  </select>
                </label>
              )}
              {primaryWep.mode !== 'hidden' && <>
                <div className="row2">
                  {(['X', 'Y', 'Z'] as const).map((ax, i) => (
                    <label className="numField" key={'pos' + ax}>位移{ax}
                      <input type="number" step={0.01} value={primaryWep.pos[i]}
                        onChange={e => {
                          const v = e.currentTarget.valueAsNumber || 0;
                          setPrimaryWep(p => {
                            const pos: [number, number, number] = [...p.pos];
                            pos[i] = v;
                            return { ...p, pos };
                          });
                        }}/>
                    </label>
                  ))}
                  {(['X', 'Y', 'Z'] as const).map((ax, i) => (
                    <label className="numField" key={'rot' + ax}>旋转{ax}°
                      <input type="number" step={5} value={primaryWep.rotDeg[i]}
                        onChange={e => {
                          const v = e.currentTarget.valueAsNumber || 0;
                          setPrimaryWep(p => {
                            const rotDeg: [number, number, number] = [...p.rotDeg];
                            rotDeg[i] = v;
                            return { ...p, rotDeg };
                          });
                        }}/>
                    </label>
                  ))}
                  <label className="numField">缩放
                    <input type="number" step={0.05} min={0.1} max={3} value={primaryWep.scale}
                      onChange={e => setPrimaryWep(p => ({ ...p, scale: e.currentTarget.valueAsNumber || 1 }))}/>
                  </label>
                  <label className="numField">显示起(s)
                    <input type="number" step={0.05} min={0} max={duration || 10} value={primaryWep.showStart}
                      onChange={e => setPrimaryWep(p => ({ ...p, showStart: e.currentTarget.valueAsNumber || 0 }))}/>
                  </label>
                  <label className="numField">显示止(s)
                    <input type="number" step={0.05} min={0} max={duration || 10} value={primaryWep.showEnd}
                      onChange={e => setPrimaryWep(p => ({ ...p, showEnd: e.currentTarget.valueAsNumber || 0 }))}/>
                  </label>
                </div>
              </>}
              <label className="line">副手武器
                <select aria-label="副武器模型" value={secondaryWep.gearId}
                  onChange={e => setSecondaryWep(p => ({ ...p, gearId: e.target.value }))}>
                  <option value="">（无）</option>
                  {catalog?.weapons.map(w => <option key={w.id} value={w.id}>{w.id}</option>)}
                </select>
              </label>
              <label className="line">副手方式
                <select aria-label="副武器驱动方式" value={secondaryWep.mode}
                  onChange={e => setSecondaryWep(p => ({ ...p, mode: e.target.value as WeaponAttachMode }))}>
                  <option value="hidden">隐藏</option>
                  <option value="leftHand">左手挂点</option>
                  <option value="rightHand">右手挂点</option>
                  <option value="track6dof">6DoF 伴随轨</option>
                </select>
              </label>

              <div className="sectionTitle">帧裁切 / 命中 / 变速<small>{clock(time)}</small></div>
              <div className="row2">
                <label className="numField">起点(s)
                  <input type="number" step={0.02} min={0} value={trimStart} onChange={e => setTrimStart(e.currentTarget.valueAsNumber || 0)}/>
                </label>
                <button className="miniBtn" onClick={() => setTrimStart(Number(time.toFixed(3)))}>设为当前帧</button>
                <label className="numField">终点(s)
                  <input type="number" step={0.02} min={0} value={trimEnd} onChange={e => setTrimEnd(e.currentTarget.valueAsNumber || 0)}/>
                </label>
                <button className="miniBtn" onClick={() => setTrimEnd(Number(time.toFixed(3)))}>设为当前帧</button>
                <label className="numField">命中起(s)
                  <input type="number" step={0.02} min={0} value={hitStart} onChange={e => setHitStart(e.currentTarget.valueAsNumber || 0)}/>
                </label>
                <button className="miniBtn" onClick={() => setHitStart(Number(time.toFixed(3)))}>设为当前帧</button>
                <label className="numField">命中止(s)
                  <input type="number" step={0.02} min={0} value={hitEnd} onChange={e => setHitEnd(e.currentTarget.valueAsNumber || 0)}/>
                </label>
                <button className="miniBtn" onClick={() => setHitEnd(Number(time.toFixed(3)))}>设为当前帧</button>
                <label className="numField">取消点(s)
                  <input type="number" step={0.02} min={0} value={cancelTime} onChange={e => setCancelTime(e.currentTarget.valueAsNumber || 0)}/>
                </label>
                <button className="miniBtn" onClick={() => setCancelTime(Number(time.toFixed(3)))}>设为当前帧</button>
              </div>
              {!!take.mk11?.peaks?.length && <div className="chipRow" style={{ marginTop: 8 }}>
                {take.mk11.peaks.map(pk => <button key={pk} className="chip"
                  onClick={() => { setHitStart(Number(Math.max(0, pk - 0.05).toFixed(3))); setHitEnd(Number(Math.min(duration, pk + 0.12).toFixed(3))); seek(pk); }}>
                  峰值 {pk.toFixed(2)}s</button>)}
              </div>}
              <button className="line" role="switch" aria-checked={showHitBox} onClick={() => setShowHitBox(v => !v)}>
                命中帧框预览<span className={'switch ' + (showHitBox ? 'on' : '')}/>
              </button>

              <div className="sectionTitle">分段变速<small>{timeScaleRegions.length}</small></div>
              {timeScaleRegions.map((reg, idx) => (
                <div className="regionRow" key={idx}>
                  <input type="number" step={0.02} value={reg.start} aria-label="变速起点"
                    onChange={e => {
                      const v = e.currentTarget.valueAsNumber || 0;
                      setTimeScaleRegions(rs => rs.map((r, j) => j === idx ? { ...r, start: v } : r));
                    }}/>
                  <input type="number" step={0.02} value={reg.end} aria-label="变速终点"
                    onChange={e => {
                      const v = e.currentTarget.valueAsNumber || 0;
                      setTimeScaleRegions(rs => rs.map((r, j) => j === idx ? { ...r, end: v } : r));
                    }}/>
                  <input type="number" step={0.05} min={0.1} max={4} value={reg.scale} aria-label="变速倍率"
                    onChange={e => {
                      const v = e.currentTarget.valueAsNumber || 1;
                      setTimeScaleRegions(rs => rs.map((r, j) => j === idx ? { ...r, scale: v } : r));
                    }}/>
                  <button aria-label="删除变速段" onClick={() => setTimeScaleRegions(rs => rs.filter((_, j) => j !== idx))}><Trash2/></button>
                </div>
              ))}
              <button className="miniBtn" onClick={() => setTimeScaleRegions(rs => [...rs, {
                start: Number(Math.max(0, time).toFixed(2)),
                end: Number(Math.min(duration || 1, time + 0.25).toFixed(2)),
                scale: 1.3,
              }])}><Plus/>在当前帧加变速段</button>

              <div className="sectionTitle">《恶意不息》槽位分配<small>{Object.keys(blueprint.slots).length}/13</small></div>
              <div className="slotGrid">
                {WEAPON_SLOTS.map(s => {
                  const assigned = blueprint.slots[s.id];
                  return <button key={s.id}
                    className={'slotBtn' + (assigned ? ' assigned' : '') + (activeSlot === s.id ? ' chosen' : '')}
                    onClick={() => {
                      setActiveSlot(s.id);
                      if (assigned) {
                        const info = catalog?.motions.find(m => m.id === assigned.clipId);
                        if (info) void selectWorkshopMotion(info, assigned);
                      }
                    }}>
                    <strong>{s.label}</strong>
                    <small>{assigned ? assigned.sourceAnim.split('.').at(-1) : '未分配'}</small>
                  </button>;
                })}
              </div>
              <button className="wide" onClick={() => assignCurrentToSlot(activeSlot)}>
                指派当前动作到「{WEAPON_SLOTS.find(s => s.id === activeSlot)?.label}」
              </button>

              <div className="sectionTitle">连段串播与蓝图</div>
              <div className="chipRow">
                <button className="miniBtn" onClick={() => void playComboChain(['normal1', 'normal2', 'normal3'], '普攻 1→2→3')}>播普攻连段</button>
                <button className="miniBtn" onClick={() => void playComboChain(['normal1', 'charge'], '轻1→蓄力')}>轻1→蓄力</button>
                <button className="miniBtn" onClick={() => void playComboChain(WEAPON_SLOTS.map(s => s.id), '全部已配槽位')}>播全部已配</button>
              </div>
              <div className="row2" style={{ marginTop: 10 }}>
                <button className="miniBtn" onClick={() => download(new Blob([serializeBlueprint(blueprint)], { type: 'application/json' }),
                  `${blueprint.charCode.toLowerCase()}-weapon-blueprint.json`)}><FileJson/>导出蓝图 JSON</button>
                <button className="miniBtn" onClick={() => blueprintInput.current?.click()}><Upload/>导入蓝图 JSON</button>
                <input ref={blueprintInput} hidden type="file" accept=".json" onChange={async e => {
                  const file = e.target.files?.[0];
                  e.target.value = '';
                  if (!file) return;
                  try {
                    const bp = parseBlueprint(await file.text());
                    setBlueprint(bp);
                    if (bp.charCode && mk11Index?.characters.some(c => c.code === bp.charCode)) setSelectedChar(bp.charCode);
                    const first = Object.values(bp.slots)[0];
                    if (first) {
                      setActiveSlot(first.slot);
                      const info = catalog?.motions.find(m => m.id === first.clipId);
                      if (info) void selectWorkshopMotion(info, first);
                    }
                  } catch (err) { setError(errorText(err)); }
                }}/>
              </div>
            </>}
          </>}
        </div>}
      </aside>
      <footer>
        <div className="controls">
          <button title="上一帧" aria-label="上一帧" onClick={() => step(-1)}><SkipBack/></button>
          <button className="play" title="空格键" aria-label={playing ? '暂停' : '播放'} onClick={toggle}>{playing ? <Pause/> : <Play/>}</button>
          <button title="下一帧" aria-label="下一帧" onClick={() => step(1)}><SkipForward/></button>
          <button title="循环" aria-label="循环" aria-pressed={loop} className={loop ? 'gold' : ''} onClick={() => setLoop(!loop)}><Repeat2/></button>
          <b>{activeChain ? activeChain.label : take?.title}</b><span className="time">{clock(time)}<em> / {clock(duration)}</em></span>
          <SpeedControl disabled={busy} onChange={speed => { rate.current = speed; }}/>
        </div>
        <div className="timeline">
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
        </div>
      </footer>
    </section>
  </main>;
}
createRoot(document.getElementById('app')!).render(<App/>);
