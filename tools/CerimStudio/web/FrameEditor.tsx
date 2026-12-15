import { useRef, useState } from 'react';
import { Box, Crosshair, Plus, RotateCcw, Trash2 } from 'lucide-react';
import { buildSpeedSpans, computeEffectiveDuration, type ChainTimeline, type KomboSegment } from './weapon.ts';
import { addRegion, frameTime, initialTiming, markers, moveMarker, type Marker, type Timing } from './timing.ts';

type Props = {
  timing: Timing;
  change: (v: Timing, group?: string) => void;
  duration: number;
  fps: number;
  time: number;
  seek: (t: number) => void;
  peaks: number[];
  sequence?: KomboSegment[];
  note?: string;
};

export function FrameNumber({
  value,
  max,
  label,
  onChange,
}: {
  value: number;
  max: number;
  label: string;
  onChange: (value: number) => void;
}) {
  const [draft, setDraft] = useState<string>();
  return (
    <input
      type="number"
      aria-label={label}
      value={draft ?? Math.round(value)}
      min={0}
      max={Math.round(max)}
      step={1}
      onFocus={(e) => e.target.select()}
      onChange={(e) => setDraft(e.target.value)}
      onKeyDown={(e) => {
        if (e.key === 'Escape') {
          e.currentTarget.value = String(Math.round(value));
          e.currentTarget.blur();
        }
        if (e.key === 'Enter') e.currentTarget.blur();
      }}
      onBlur={(e) => {
        const v = e.currentTarget.valueAsNumber;
        if (Number.isFinite(v) && Math.round(v) !== Math.round(value))
          onChange(Math.max(0, Math.min(Math.round(max), Math.round(v))));
        setDraft(undefined);
      }}
    />
  );
}

export function FrameEditor({
  timing: t,
  change,
  seek,
  time,
  duration,
  fps,
  peaks,
  sequence,
  note,
  showHitBox,
  toggleHit,
}: Props & { showHitBox: boolean; toggleHit: () => void }) {
  const endFrame = duration * fps;
  const output = computeEffectiveDuration(t.trimStart, t.trimEnd, t.timeScaleRegions);
  return (
    <>
      {sequence && (
        <>
          <div className="sectionTitle">
            连招分段<small>点击跳到起始帧</small>
          </div>
          <div className="partStrip" aria-label="连招分段">
            {sequence.map((part, i) => (
              <button
                key={part.startFrame}
                title={part.name}
                aria-label={'跳到第' + (i + 1) + '段'}
                aria-current={
                  Math.round(time * fps) >= part.startFrame &&
                  (i === sequence.length - 1 || Math.round(time * fps) < part.endFrame)
                }
                onClick={() => seek(part.startFrame / fps)}
              >
                {i + 1} 段<small>F{part.startFrame}</small>
              </button>
            ))}
          </div>
          {note && <p className="hint joinNote">{note}</p>}
        </>
      )}
      <div className="sectionTitle">
        时间标记<small>{fps} FPS</small>
        <button
          className="icon"
          aria-label="重置时间标记"
          title="重置标记和调速"
          onClick={() => change(initialTiming(duration, peaks[0], fps))}
        >
          <RotateCcw />
        </button>
      </div>
      {(Object.keys(markers) as Marker[]).map((key) => {
        const label = markers[key],
          at = t[key];
        function set(v: number) {
          const next = moveMarker(t, key, v, duration, fps);
          change(next);
          seek(next[key]);
        }
        return (
          <div className={'markerRow ' + key} key={key}>
            <button onClick={() => seek(at)} title={'跳到' + label}>
              <i />
              {label}
            </button>
            <div className="field">
              <FrameNumber label={label} value={at * fps} max={endFrame} onChange={(n) => set(n / fps)} /> F
            </div>
            <button
              className="stamp"
              aria-label={label + '设为当前帧'}
              title="设为当前帧"
              onClick={() => set(time)}
            >
              <Crosshair />
              取帧
            </button>
          </div>
        );
      })}
      <button className="line hitSwitch" role="switch" aria-checked={showHitBox} onClick={toggleHit}>
        <Box />
        命中框预览
        <span className={'switch ' + (showHitBox ? 'on' : '')} />
      </button>
      {!!peaks.length && (
        <div className="peaks">
          <small>速度峰值</small>
          {peaks.map((v, i) => (
            <button key={i} title="跳到速度峰值" onClick={() => seek(frameTime(v, duration, fps))}>
              F{Math.round(v * fps)}
            </button>
          ))}
        </div>
      )}
      <div className="sectionTitle">
        分段调速<small>输出 {Math.round(output * fps)} F</small>
      </div>
      {!!t.timeScaleRegions.length && (
        <div className="regionRow regionHead">
          <small>起始帧</small>
          <small>结束帧</small>
          <small>倍率</small>
          <i />
        </div>
      )}
      {t.timeScaleRegions.map((reg, i) => {
        const edit = (delta: Partial<typeof reg>) =>
          change({
            ...t,
            timeScaleRegions: t.timeScaleRegions.map((v, j) => (j === i ? { ...reg, ...delta } : v)),
          });
        return (
          <div className="regionRow" key={i}>
            <FrameNumber
              label="变速起点"
              value={reg.start * fps}
              max={endFrame}
              onChange={(n) => edit({ start: Math.max(0, Math.min(n / fps, reg.end - 1 / fps)) })}
            />
            <FrameNumber
              label="变速终点"
              value={reg.end * fps}
              max={endFrame}
              onChange={(n) => edit({ end: Math.min(duration, Math.max(n / fps, reg.start + 1 / fps)) })}
            />
            <input
              key={reg.scale}
              aria-label="变速倍率"
              type="number"
              min={0.1}
              max={4}
              step={0.05}
              defaultValue={reg.scale}
              onKeyDown={(e) => {
                if (e.key === 'Escape') e.currentTarget.value = String(reg.scale);
                if (e.key === 'Enter' || e.key === 'Escape') e.currentTarget.blur();
              }}
              onBlur={(e) => {
                const v = e.currentTarget.valueAsNumber;
                if (!Number.isFinite(v)) {
                  e.currentTarget.value = String(reg.scale);
                  return;
                }
                const scale = Math.max(0.1, Math.min(4, v));
                e.currentTarget.value = String(scale);
                if (scale !== reg.scale) edit({ scale });
              }}
            />
            <button
              aria-label="删除变速段"
              onClick={() => change({ ...t, timeScaleRegions: t.timeScaleRegions.filter((_, j) => j !== i) })}
            >
              <Trash2 />
            </button>
          </div>
        );
      })}
      <button
        className="wide addRegion"
        onClick={() => {
          change(addRegion(t, time, fps));
          seek(time);
        }}
      >
        <Plus />
        在当前帧加变速段
      </button>
      <p className="hint">拖动下方标记微调帧位。重叠区间按后添加的倍率播放。</p>
    </>
  );
}

const pos = (t: number, duration: number) => Math.max(0, Math.min(100, (100 * t) / (duration || 1))) + '%';
export function FrameTimeline({
  timing: t,
  change,
  seek,
  time,
  duration,
  fps,
  peaks,
  sequence,
  chain,
}: Props & { chain?: ChainTimeline }) {
  const rail = useRef<HTMLDivElement>(null);
  const drag = useRef<{ id: number; key?: Marker; group: string; start: Timing } | null>(null);
  const total = Math.round(fps * duration);
  const x = (v: number) => pos(v, duration);
  const block = (a: number, b: number) => ({ left: x(a), width: x(b - a) });
  function update(e: React.PointerEvent) {
    const d = drag.current;
    if (!d || e.pointerId !== d.id) return;
    const rect = rail.current!.getBoundingClientRect();
    const at = frameTime((duration * (e.clientX - rect.left)) / rect.width, duration, fps);
    if (d.key) {
      const next = moveMarker(d.start, d.key, at, duration, fps);
      change(next, d.group);
      seek(next[d.key]);
    } else seek(at);
  }
  function pin(key: Marker) {
    const at = t[key];
    return (
      <button
        data-marker={key}
        className={'pin ' + key}
        style={{ left: x(at) }}
        title={markers[key] + ' · F' + Math.round(at * fps)}
        aria-label={'拖动' + markers[key]}
        onKeyDown={(e) => {
          if (e.key === 'ArrowLeft' || e.key === 'ArrowRight') {
            e.preventDefault();
            const next = moveMarker(t, key, at + (e.key === 'ArrowLeft' ? -1 : 1) / fps, duration, fps);
            change(next);
            seek(next[key]);
          }
        }}
        onClick={(e) => {
          if (e.detail === 0) seek(at);
        }}
      />
    );
  }
  const spacing =
    [1, 2, 5, 10, 15, 20, 30, 60, 90, 120, 180, 300, 600, 1200].find((step) => total / step <= 14) ??
    Math.ceil(total / 12);
  const ticks = Array.from({ length: Math.ceil(total / spacing) }, (_, i) => i * spacing);
  return (
    <div className="frameSheet">
      <div className="laneNames">
        <small>帧序</small>
        <b>{chain ? '连段' : '裁切'}</b>
        <b>命中</b>
        <b>变速</b>
      </div>
      <div
        className="rail"
        ref={rail}
        onPointerDown={(e) => {
          if (e.button !== 0) return;
          const key = (e.target as HTMLElement).dataset.marker as Marker | undefined;
          drag.current = { id: e.pointerId, key, group: 'drag' + e.timeStamp, start: t };
          e.currentTarget.setPointerCapture(e.pointerId);
          if (!key) update(e);
          else seek(t[key]);
        }}
        onPointerMove={update}
        onLostPointerCapture={() => {
          drag.current = null;
        }}
      >
        <div className="frameScale">
          {ticks.map((f, i) => (
            <span key={i} style={{ left: x(f / fps) }}>
              {f}
            </span>
          ))}
          <input
            type="range"
            aria-label="时间轴"
            min={0}
            max={duration}
            step={1 / fps}
            value={time}
            onChange={(e) => seek(e.target.valueAsNumber)}
          />
        </div>
        {chain ? (
          <ChainLanes chain={chain} fps={fps} />
        ) : (
          <>
            <div className="lane cutLane">
              <div style={block(t.trimStart, t.trimEnd)}></div>
              {sequence?.map((s, i) => (
                <span
                  key={s.startFrame}
                  className="partRange"
                  title={s.name}
                  style={block(s.startFrame / fps, s.endFrame / fps)}
                >
                  {i + 1}
                </span>
              ))}
              {pin('trimStart')}
              {pin('trimEnd')}
            </div>
            <div className="lane impactLane">
              <div style={block(t.hitStart, t.hitEnd)} />
              {peaks.map((at, i) => (
                <i key={i} style={{ left: x(at) }} title={'速度峰值 F' + Math.round(at * fps)} />
              ))}
              {pin('hitStart')}
              {pin('hitEnd')}
              {pin('cancelTime')}
            </div>
            <div className="lane tempoLane">
              {buildSpeedSpans(t.trimStart, t.trimEnd, t.timeScaleRegions).map((span, i) => (
                <div
                  className={span.scale !== 1 ? 'adjusted' : ''}
                  key={i}
                  style={block(span.rawStart, span.rawEnd)}
                >
                  {span.scale}×
                </div>
              ))}
            </div>
          </>
        )}
        <div className="needle" style={{ left: x(time) }} />
      </div>
    </div>
  );
}

function ChainLanes({ chain, fps }: { chain: ChainTimeline; fps: number }) {
  const x = (n: number) => pos(n, chain.totalDuration);
  const segments = chain.segments.map((s) => {
    const { timeScaleRegions, hitStart, hitEnd } = s.assignment;
    const at = (n: number) =>
      n <= s.segmentTrimStart
        ? 0
        : computeEffectiveDuration(s.segmentTrimStart, Math.min(s.segmentTrimEnd, n), timeScaleRegions);
    const a = at(hitStart),
      b = at(hitEnd);
    return { s, a, b, spans: buildSpeedSpans(s.segmentTrimStart, s.segmentTrimEnd, timeScaleRegions) };
  });
  return (
    <>
      <div className="lane cutLane">
        {segments.map(({ s }, i) => (
          <div key={i} style={{ left: x(s.startTime), width: x(s.effDuration) }}>
            {i + 1} · {Math.round(s.effDuration * fps)} F
          </div>
        ))}
      </div>
      <div className="lane impactLane">
        {segments.map(
          ({ s, a, b }, i) => b > a && <div key={i} style={{ left: x(s.startTime + a), width: x(b - a) }} />,
        )}
      </div>
      <div className="lane tempoLane">
        {segments.map(({ s, spans }, i) =>
          spans.map((r, j) => (
            <div
              className={r.scale !== 1 ? 'adjusted' : ''}
              key={i + '-' + j}
              style={{ left: x(s.startTime + r.effStart), width: x(r.effEnd - r.effStart) }}
            >
              {r.scale}×
            </div>
          )),
        )}
      </div>
    </>
  );
}
