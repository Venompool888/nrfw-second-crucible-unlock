import { useRef, useState, type ReactNode } from 'react';
import { Check, FileJson, Layers3, Play, SlidersHorizontal, Swords, Trash2, Upload } from 'lucide-react';
import { download } from './clips.ts';
import {
  defaultAttachment,
  serializeBlueprint,
  WEAPON_SLOTS,
  type Mk11Catalog,
  type Mk11MotionInfo,
  type WeaponAttachment,
  type WeaponBlueprint,
  type WeaponSlotId,
} from './weapon.ts';
import type { GripSpan } from './grip.ts';
import { mountMode } from './loadout.ts';
import { category, motionTitle, slotMotion } from './library.ts';
import { Inputs } from './MotionLibrary.tsx';

type AttachmentProps = {
  catalog: Mk11Catalog;
  value: WeaponAttachment;
  change: (next: WeaponAttachment) => void;
  tracks: string[];
  grips?: GripSpan[];
  duration: number;
  primary: boolean;
};
function Attachment({ catalog, value: a, change, tracks, grips, duration, primary }: AttachmentProps) {
  const label = primary ? '主武器' : '副武器';
  const mount = catalog.weapons.find(w=>w.id===a.gearId)?.mount;
  const patch = (changes: Partial<WeaponAttachment>) => change({ ...a, ...changes });
  return (
    <div className="mount">
      <div className="sectionTitle">
        {label}
        <button className="icon" onClick={() => change(defaultAttachment('', 'hidden', duration))}>
          清除
        </button>
      </div>
      <select
        aria-label={label + '模型'}
        value={a.gearId}
        onChange={(e) => {
          const gear = catalog.weapons.find((w) => w.id === e.target.value);
          patch({
            gearId: gear?.id || '',
            mode: gear ? mountMode(gear, !primary || gear.hand==='left', grips) : 'hidden',
            companionKey: undefined,
          });
        }}
      >
        <option value="">无</option>
        {catalog.weapons.map((w) => (
          <option key={w.id} value={w.id}>
            {w.name === w.id ? w.id : w.name + ' · ' + w.id}
          </option>
        ))}
      </select>
      <label className="line">
        驱动方式
        <select
          aria-label={label + '驱动方式'}
          disabled={!a.gearId}
          value={a.mode}
          onChange={(e) =>
            patch({
              mode: e.target.value as WeaponAttachment['mode'],
              companionKey: e.target.value === 'track6dof' ? a.companionKey || tracks[0] : undefined,
            })
          }
        >
          {(mount==='skin' || mount==='head') && <option value="equipped">{mount==='head'?'头部挂点':'骨骼随动'}</option>}
          <option value="track6dof" disabled={!tracks.length || mount==='skin'}>
            6DoF 伴随轨
          </option>
          {mount==='palm' && <>
            <option value="gripRight">随招握持 · 右手优先</option>
            <option value="gripLeft">随招握持 · 左手优先</option>
          </>}
          <option value="rightHand" disabled={mount==='skin'}>右手挂点</option>
          <option value="leftHand" disabled={mount==='skin'}>左手挂点</option>
          <option value="hidden">隐藏</option>
        </select>
      </label>
      {a.mode === 'track6dof' && (
        <label className="line">
          伴随轨
          <select
            aria-label={label + '伴随轨道'}
            value={a.companionKey ?? ''}
            onChange={(e) => patch({ companionKey: e.target.value })}
          >
            {tracks.map((k) => (
              <option key={k} value={k}>
                {k.split('.').at(-1)}
              </option>
            ))}
          </select>
        </label>
      )}
      {a.mode !== 'hidden' && (
        <>
          {(['pos', 'rotDeg'] as const).map((key) => (
            <div key={key} className="axisFields">
              {['X', 'Y', 'Z'].map((axis, i) => (
                <label key={axis} className="numField">
                  {key === 'pos' ? '位移' : '旋转'} {axis}
                  {key === 'rotDeg' ? '°' : ''}
                  <input
                    type="number"
                    step={key === 'pos' ? 0.01 : 5}
                    value={a[key][i]}
                    onChange={(e) => {
                      const v: [number, number, number] = [...a[key]];
                      v[i] = e.currentTarget.valueAsNumber || 0;
                      patch({ [key]: v });
                    }}
                  />
                </label>
              ))}
            </div>
          ))}
          <div className="axisFields">
            {(['scale', 'showStart', 'showEnd'] as const).map((key, i) => (
              <label className="numField" key={key}>
                {['缩放', '显示起 (s)', '显示止 (s)'][i]}
                <input
                  type="number"
                  step={0.05}
                  min={i === 0 ? 0.1 : 0}
                  max={i === 0 ? 3 : duration}
                  value={Number(a[key].toFixed(3))}
                  onChange={(e) =>
                    patch({
                      [key]: Math.max(
                        i === 0 ? 0.1 : 0,
                        Math.min(i === 0 ? 3 : duration, e.currentTarget.valueAsNumber || 0),
                      ),
                    })
                  }
                />
              </label>
            ))}
          </div>
        </>
      )}
    </div>
  );
}

type Props = {
  catalog: Mk11Catalog;
  move?: Mk11MotionInfo | null;
  activeSlot: WeaponSlotId;
  selectSlot: (slot: WeaponSlotId) => void;
  primary: WeaponAttachment;
  secondary: WeaponAttachment;
  autoEquip: () => void;
  setPrimary: (a: WeaponAttachment) => void;
  setSecondary: (a: WeaponAttachment) => void;
  tracks: string[];
  grips?: GripSpan[];
  duration: number;
  travel?: number;
  children: ReactNode;
  blueprint: WeaponBlueprint;
  loadSlot: (id: WeaponSlotId) => void;
  clearSlot: (id: WeaponSlotId) => void;
  assign: () => void;
  importFile: (f: File) => void;
  chain: (ids: WeaponSlotId[], name: string) => void;
  stop: () => void;
  chaining: boolean;
  loading: boolean;
  ready: boolean;
  saved: boolean;
};

export function WorkshopPanel(p: Props) {
  const [tab, setTab] = useState(0);
  const file = useRef<HTMLInputElement>(null);
  const bp = p.blueprint,
    slot = p.activeSlot;
  const name = WEAPON_SLOTS.find((s) => s.id === slot)!.label;
  const count = Object.keys(bp.slots).length;
  const attachment = { catalog: p.catalog, tracks: p.tracks, grips: p.grips, duration: p.duration };
  const playback = (ids: WeaponSlotId[], title: string) => (
    <button
      className="miniBtn"
      disabled={!ids.some((id) => bp.slots[id]) || p.loading}
      onClick={() => p.chain(ids, title)}
    >
      <Play />
      {title}
    </button>
  );
  return (
    <>
      <div className="detailsHead">
        {p.move ? (
          <>
            <div>
              <small>
                {p.catalog.charNameZh} · {category(p.move)}
              </small>
              <Inputs move={p.move} />
            </div>
            <strong title={p.move.sourceAnim}>{motionTitle(p.move)}</strong>
            <small className="moveStats">
              {p.move.frames} 帧<i />
              {p.move.duration.toFixed(2)} s<i />
              位移 {(p.travel ?? p.move.rootDisplacementZ ?? 0).toFixed(2)} m
            </small>
          </>
        ) : (
          <b>请选择动作</b>
        )}
      </div>
      <div className="editorTabs" role="group" aria-label="配置面板">
        {['调帧', '挂载', '槽位'].map((v, i) => {
          const Icon = [SlidersHorizontal, Swords, Layers3][i];
          return (
            <button key={v} aria-label={i===1?'挂载':undefined} aria-pressed={tab === i} onClick={() => setTab(i)}>
              <Icon />
              {v}
              {i === 1 && !p.chaining && <small>{[p.primary,p.secondary].filter(a=>a.mode!=='hidden').length}</small>}
              {i === 2 && <small>{count}</small>}
            </button>
          );
        })}
      </div>
      <div className="editorScroll" key={tab}>
        {p.chaining && (
          <button className="wide" onClick={p.stop}>
            退出串播并继续编辑
          </button>
        )}
        {tab === 0 && !p.chaining && p.ready && p.children}
        {tab === 1 && !p.chaining && p.ready && (
          <>
            {!p.catalog.weapons.length ? (
              <p>当前角色包没有独立挂件，可直接预览和编排动作。</p>
            ) : (
              <>
                <div className="equipBar"><span>双视图同步</span><button className="miniBtn" onClick={p.autoEquip}>按招式配装</button></div>
                <Attachment {...attachment} primary value={p.primary} change={p.setPrimary} />
                <Attachment {...attachment} primary={false} value={p.secondary} change={p.setSecondary} />
              </>
            )}
          </>
        )}
        {tab === 2 && (
          <>
            <div className="sectionTitle">
              槽位配置
              <small>
                {count} / {WEAPON_SLOTS.length}
              </small>
            </div>
            <div className="slotGrid">
              {WEAPON_SLOTS.map((s) => {
                const entry = bp.slots[s.id],
                  info = entry && slotMotion(p.catalog, entry);
                return (
                  <div key={s.id} className={'slotBtn' + (entry ? ' assigned' : '') + (s.id === slot ? ' chosen' : '')}>
                    <button onClick={() => p.loadSlot(s.id)} title={entry?.sourceAnim}>
                      <strong>{s.label}</strong>
                      <small>{info ? motionTitle(info) : entry ? '缺少动作' : '未分配'}</small>
                    </button>
                    {entry && (
                      <button className="clearSlot" aria-label={'移除' + s.label} onClick={() => p.clearSlot(s.id)}>
                        <Trash2 />
                      </button>
                    )}
                  </div>
                );
              })}
            </div>
            <div className="sectionTitle">连段串播</div>
            <div className="chipRow">
              {playback(['normal1', 'normal2', 'normal3'], '播普攻连段')}
              {playback(['normal1', 'charge'], '轻1→蓄力')}
              {playback(
                WEAPON_SLOTS.map((s) => s.id),
                '播全部已配',
              )}
            </div>
            <div className="sectionTitle">
              角色蓝图<small>{p.saved ? '已保存到本机' : '仅当前会话'}</small>
            </div>
            <div className="row2">
              <button
                className="miniBtn"
                onClick={() =>
                  download(
                    new Blob([serializeBlueprint(bp)], { type: 'application/json' }),
                    bp.charCode.toLowerCase() + '-weapon-blueprint.json',
                  )
                }
              >
                <FileJson />
                导出蓝图 JSON
              </button>
              <button className="miniBtn" onClick={() => file.current?.click()}>
                <Upload />
                导入蓝图 JSON
              </button>
              <input
                ref={file}
                hidden
                type="file"
                accept=".json"
                onChange={(e) => {
                  const f = e.target.files?.[0];
                  e.target.value = '';
                  if (f) p.importFile(f);
                }}
              />
            </div>
          </>
        )}
      </div>
      <div className="assignBar">
        <select aria-label="目标槽位" value={slot} onChange={(e) => p.selectSlot(e.target.value as WeaponSlotId)}>
          {WEAPON_SLOTS.map((s) => (
            <option key={s.id} value={s.id}>
              {s.label}
              {bp.slots[s.id] ? ' · 已配' : ''}
            </option>
          ))}
        </select>
        <button
          className="primary"
          disabled={!p.ready || p.loading || p.chaining}
          aria-label={'指派当前动作到「' + name + '」'}
          onClick={p.assign}
        >
          <Check />
          {bp.slots[slot] ? '更新槽位' : '指派动作'}
        </button>
      </div>
    </>
  );
}
