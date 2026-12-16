import { memo, useEffect, useMemo, useRef, useState } from 'react';
import { ChevronDown, ChevronLeft, ChevronRight, LayoutGrid, Search, Star, UserRound, X } from 'lucide-react';
import { formatInputToken, type Mk11CharacterIndex, type Mk11Catalog, type Mk11MotionInfo } from './weapon.ts';
import {
  category,
  commandList,
  matchesCharacter,
  matchesMove,
  motionKey,
  motionTitle,
  remember,
  stored,
} from './library.ts';

type Character = Mk11CharacterIndex['characters'][number];
function Portrait({ person }: { person: Character }) {
  return person.portrait ? <img src={person.portrait} alt="" loading="lazy" /> : <UserRound />;
}

function Roster({
  index,
  selected,
  choose,
  close,
}: {
  index: Mk11CharacterIndex;
  selected: string;
  choose: (c: string) => void;
  close: () => void;
}) {
  const dialog = useRef<HTMLDialogElement>(null);
  const [text, setText] = useState('');
  const entries = index.characters.filter((c) => matchesCharacter(c, text));
  useEffect(() => {
    dialog.current?.showModal();
  }, []);
  return (
    <dialog
      className="roster"
      ref={dialog}
      aria-label="选择角色"
      onClose={close}
      onClick={(e) => {
        if (e.target === dialog.current) dialog.current?.close();
      }}
    >
      <div>
        <div className="rosterHead">
          <LayoutGrid />
          选择角色{' '}
          <small>
            {entries.length} / {index.characters.length}
          </small>
          <button aria-label="关闭选角" onClick={() => dialog.current?.close()}>
            <X />
          </button>
        </div>
        <label className="query">
          <Search />
          <input
            aria-label="搜索角色"
            placeholder="输入中文名、英文名或代号"
            autoFocus
            value={text}
            onKeyDown={(e) => {
              if (!e.nativeEvent.isComposing && e.key === 'Enter' && entries.length === 1) choose(entries[0].code);
            }}
            onChange={(e) => setText(e.target.value)}
          />
        </label>
        <div className="rosterGrid">
          {entries.map((c) => (
            <button key={c.code} aria-pressed={selected === c.code} onClick={() => choose(c.code)} title={c.name}>
              <Portrait person={c} />
              <div>
                <b>{c.nameZh || c.code}</b>
                <small>
                  {c.code} · {c.motionCount} 动作
                </small>
              </div>
            </button>
          ))}
        </div>
        {!entries.length && <p className="noMatch">找不到这个角色，试试英文名或角色代号。</p>}
        {!!index.unavailable?.length && <p>档案不完整，已跳过 {index.unavailable.join('、')}</p>}
      </div>
    </dialog>
  );
}

export function Inputs({ move }: { move: Mk11MotionInfo }) {
  if (!move.inputs?.length) return null;
  return (
    <span className="inputPills">
      {move.inputs.map((t, i) => (
        <kbd className="keycap" key={i}>
          {formatInputToken(t)}
        </kbd>
      ))}
    </span>
  );
}

type Props = {
  index?: Mk11CharacterIndex;
  catalog?: Mk11Catalog;
  selected: string;
  active?: Mk11MotionInfo | null;
  onCharacter: (code: string) => void;
  onMotion: (m: Mk11MotionInfo) => void;
  pending?: string;
};

export const MotionLibrary = memo(function MotionLibrary({
  index,
  catalog,
  selected,
  active,
  onCharacter,
  onMotion,
  pending,
}: Props) {
  const [open, setOpen] = useState(false);
  const [mode, setMode] = useState<'commands' | 'raw'>('commands');
  const [text, setText] = useState('');
  const [filter, setFilter] = useState('');
  const [onlyStars, setOnlyStars] = useState(false);
  const [stars, setStars] = useState<Set<string>>(() => {
    try {
      return new Set(JSON.parse(stored('favorites') || '[]'));
    } catch {
      return new Set();
    }
  });
  const list = useRef<HTMLDivElement>(null);
  const input = useRef<HTMLInputElement>(null);
  const current = index?.characters.find((c) => c.code === selected);
  const commands = useMemo(() => (catalog ? commandList(catalog) : []), [catalog]);
  const raw = mode === 'raw' || !commands.length;
  const whole =
    active &&
    !active.parts &&
    active.moveCategory === 'kombo' &&
    commands.find((m) => m.parts && m.moveListId === active.moveListId);
  const items = raw ? (catalog?.motions ?? []) : commands;
  const group = (m: Mk11MotionInfo) => (raw ? m.category : category(m));
  const groups = [...new Set(items.map(group))];
  const favoriteKey = (m: Mk11MotionInfo) => selected + '|' + (raw ? m.id : motionKey(m));
  const filtered = items.filter(
    (m) =>
      (!filter || (filter === '持械轨' ? !!m.weaponTrackKeys.length : group(m) === filter)) &&
      (!onlyStars || stars.has(favoriteKey(m))) &&
      matchesMove(m, text),
  );
  const reset = () => {
    setFilter('');
    setText('');
    setOnlyStars(false);
  };
  useEffect(() => {
    reset();
    setMode('commands');
  }, [selected]);
  useEffect(() => {
    const box = list.current;
    if (!box) return;
    const row = box.querySelector<HTMLElement>('.selected');
    box.scrollTop = 0;
    if (row && !text && !filter) {
      const offset = row.getBoundingClientRect().top - box.getBoundingClientRect().top;
      if (offset + row.offsetHeight > box.clientHeight) box.scrollTop = offset - box.clientHeight / 2;
    }
  }, [selected, text, mode, filter, onlyStars, catalog]);
  useEffect(() => {
    function key(e: KeyboardEvent) {
      if (e.key === '/' && !open && !/INPUT|TEXTAREA|SELECT/.test((e.target as HTMLElement).tagName)) {
        e.preventDefault();
        input.current?.focus();
      }
    }
    window.addEventListener('keydown', key);
    return () => window.removeEventListener('keydown', key);
  }, [open]);
  if (!current || !index)
    return (
      <section className="collection emptyLibrary">
        <LayoutGrid />
        <b>本机动作库</b>
        <p>请在 studio.local.json 配置已有的 mk11ArchiveDir，或载入本机角色包后刷新。</p>
      </section>
    );
  function choose(code: string) {
    setOpen(false);
    if (code !== selected || pending === 'catalog' || !catalog) onCharacter(code);
  }
  function cycle(step: number) {
    const choices = index!.characters;
    choose(choices[(choices.findIndex((c) => c.code === selected) + step + choices.length) % choices.length].code);
  }
  return (
    <section className="collection" aria-label="动作库">
      <div className="libraryHead">
        <b>动作库</b>
        <small>MK11 · {index.characters.length} 人</small>
        <button title="上一个角色" aria-label="上一个角色" onClick={() => cycle(-1)}>
          <ChevronLeft />
        </button>
        <button title="下一个角色" aria-label="下一个角色" onClick={() => cycle(1)}>
          <ChevronRight />
        </button>
      </div>
      <button className="fighter" aria-label="选择角色包" aria-haspopup="dialog" onClick={() => setOpen(true)}>
        <Portrait person={current} />
        <span>
          <b>{current.nameZh || current.code}</b>
          <small>
            {current.name} · {current.code}
          </small>
        </span>
        <LayoutGrid />
        <ChevronDown />
      </button>
      {open && <Roster index={index} selected={selected} choose={choose} close={() => setOpen(false)} />}
      <div className="modeTabs" role="group" aria-label="浏览模式">
        <button
          disabled={!commands.length}
          aria-pressed={!raw}
          onClick={() => {
            setMode('commands');
            setFilter('');
          }}
        >
          招式表 <span>{commands.length}</span>
        </button>
        <button
          aria-pressed={raw}
          onClick={() => {
            setMode('raw');
            setFilter('');
          }}
        >
          全部动作 <span>{catalog?.motions.length ?? 0}</span>
        </button>
      </div>
      {whole && (
        <button
          className="wide wholeCommand"
          onClick={() => {
            reset();
            setMode('commands');
            onMotion(whole);
          }}
        >
          当前为单段原片 · 播放整套连招
        </button>
      )}
      <div className="query">
        <Search />
        <input
          ref={input}
          aria-label="搜索招式"
          placeholder="招名、指令或英文"
          value={text}
          onChange={(e) => setText(e.target.value)}
          onKeyDown={(e) => {
            if (e.key === 'Escape') {
              setText('');
              input.current?.blur();
            }
            if (e.key === 'Enter' && !e.nativeEvent.isComposing && filtered.length) onMotion(filtered[0]);
          }}
        />
        {text ? (
          <button aria-label="清除搜索" onClick={() => setText('')}>
            <X />
          </button>
        ) : (
          <kbd>/</kbd>
        )}
      </div>
      <div className="filters">
        <select aria-label="动作分类" value={filter} onChange={(e) => setFilter(e.target.value)}>
          <option value="">全部分类</option>
          {groups.map((g) => (
            <option key={g}>{g}</option>
          ))}
          {raw && items.some((m) => m.weaponTrackKeys.length > 0) && <option>持械轨</option>}
        </select>
        <button
          className="filterStars"
          aria-label="只看收藏"
          title="只看收藏"
          aria-pressed={onlyStars}
          onClick={() => setOnlyStars((v) => !v)}
        >
          <Star />
          收藏
        </button>
        <small aria-live="polite">{filtered.length} 项</small>
      </div>
      <div className="library moveList" ref={list}>
        {filtered.map((m) => {
          const id = favoriteKey(m),
            liked = stars.has(id);
          if(m.missingPart) {
            const full=m.moveListId==='kit_attack2towards_2_2' && commands.find(v=>v.moveListId==='kit_attack2towards_2_2_2' && !v.missingPart);
            return <div className="moveRow missingMove" key={id}>
              <strong>{motionTitle(m)}</strong><small>{m.missingPart}</small>
              {full && <button className="miniBtn" onClick={()=>onMotion(full)}>播放完整指令 →2222</button>}
            </div>
          }
          const chosen = active && (raw ? m.id === active.id : motionKey(m) === motionKey(active));
          return (
            <div className={'moveRow' + (chosen ? ' selected' : '')} key={id}>
              <button
                className={'take' + (chosen ? ' chosen' : '')}
                aria-pressed={!!chosen}
                aria-busy={pending === motionKey(m)}
                onClick={() => onMotion(m)}
                title={[m.moveNameZh, m.moveName, m.name].filter(Boolean).join(' · ')}
              >
                <div>
                  <strong>{raw ? m.name : motionTitle(m)}</strong>
                  <small>
                    {raw && m.moveCategory === 'kombo' ? '连段原片' : category(m)}
                    <i /> {m.parts ? m.parts.length + ' 段' : m.frames + ' F'}
                    {m.sequenceNote ? ' · 共用' : m.parts?.some(p=>p.linked) ? ' · 原始段'
                      : (m.weaponTrackKeys.length > 0 || !!m.companions?.length) && ' · 持械'}
                  </small>
                </div>
                <Inputs move={m} />
              </button>
              <button
                className="star"
                aria-label={(liked ? '取消收藏 ' : '收藏 ') + motionTitle(m)}
                aria-pressed={liked}
                onClick={() => {
                  const next = new Set(stars);
                  if (liked) next.delete(id);
                  else next.add(id);
                  setStars(next);
                  remember('favorites', JSON.stringify([...next]));
                }}
              >
                <Star />
              </button>
            </div>
          );
        })}
        {!filtered.length && (
          <div className="noMatch">
            {catalog ? (
              <>
                <p>{onlyStars ? '没有符合条件的收藏' : '未找到匹配的动作'}</p>
                <button onClick={reset}>清除筛选</button>
              </>
            ) : (
              <p>正在读取角色档案…</p>
            )}
          </div>
        )}
      </div>
    </section>
  );
});
