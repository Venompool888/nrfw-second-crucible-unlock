using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.Json;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Il2CppPhoton.Deterministic;
using Il2CppQuantum;
using static Classes.ClassesPolicy;

namespace Classes;

public sealed partial class ClassesMod
{
    private sealed class Binding
    {
        internal readonly long Epoch;
        internal readonly ulong Hero;
        internal readonly SaveSlot Slot;
        internal readonly int Level;
        internal readonly ActiveBuildSnapshot Build;
        private readonly Dictionary<int, int[]> _savedRanks = new();
        private static readonly int[] NoRanks = new int[TraitSlotCount];
        internal bool Ready => Epoch > 0 && Hero != 0 && Slot != default && Level > 0;
        internal Binding(long epoch, ulong hero, SaveSlot slot, int level, CharacterClassProfile p)
        {
            Epoch = epoch; Hero = hero; Slot = slot; Level = level;
            Build = p == null ? ActiveBuildSnapshot.Empty : ResolveBuild(p.SelectedClassId, p.TraitRanks, level);
            if (p != null)
                foreach (var entry in p.SavedBuilds)
                    if (int.TryParse(entry.Key, out int id)) _savedRanks[id] = NormalizeRanks(entry.Value, Build.AvailablePoints);
        }
        internal ReadOnlySpan<int> RanksFor(int id) => id == Build.ClassEnumId ? Build.TraitRanks : _savedRanks.TryGetValue(id, out var ranks) ? ranks : NoRanks;
        internal static Binding Empty(long epoch) => new(epoch, 0, default, 0, null);
    }
    private enum EditKind { Select, Adjust, Respec }
    private sealed record Request(Binding Seen, EditKind Kind, int Arg, int Delta);
    private static readonly object SimLock = new();
    private static readonly ConcurrentQueue<Request> Requests = new();
    private static volatile Binding _binding = Binding.Empty(0);
    private static ProfileStore _store = new(); // simulation writer; published profiles never mutated
    private static bool _sessionStarted, _refresh;
    private static (SaveSlot Slot, ulong Hero, int Level, int Class) _lastBoundLog, _lastStatsLog;
    private static int _appliedStatsCount;
    private static volatile Fault _eofFault = new("EOF"), _statsFault = new("stats"), _saveFault = new("save"),
        _updateFault = new("update"), _guiFault = new("panel"), _hubFault = new("hub-draw"), _screenFault = new("class-screen"), _cursorFault = new("cursor");

    private sealed class Fault
    {
        private readonly string _site;
        private readonly FailureBudget _budget = new();
        internal bool Disabled => _budget.Disabled;
        internal Fault(string site) => _site = site;
        internal void Success() => _budget.Success();
        internal void Fail(Exception e)
        {
            var report = _budget.Failure(Environment.TickCount64);
            if (report.Stack) Write(_site + " ERROR epoch=" + _binding.Epoch + " " + e);
            if (report.Tripped) Write("DISABLED " + _site + " epoch=" + _binding.Epoch + " suppressed=" + report.Summary);
            else if (report.Summary != 0) Write(_site + " suppressed=" + report.Summary);
        }
    }

    private static void AfterCreateSystems(ref Il2CppReferenceArray<SystemBase> __result)
    {
        if (Nrfw.ProcessLifetime.IsQuitting) return;
        lock (SimLock) if (_enabled) { ResetSession(); _sessionStarted = __result != null; }
    }

    private static void ResetSession()
    {
        _sessionStarted = false;
        _binding = Binding.Empty(_binding.Epoch + 1);
        DropRequests("reset");
        _refresh = false;
        _lastBoundLog = _lastStatsLog = default;
        _appliedStatsCount = _screenPreviewClassId = 0;
        _uiToast = "角色槽未确认时仅可预览";
        _eofFault = new("EOF"); _statsFault = new("stats"); _saveFault = new("save");
        _updateFault = new("update"); _guiFault = new("panel"); _hubFault = new("hub-draw"); _screenFault = new("class-screen"); _cursorFault = new("cursor");
        Write("session reset epoch=" + _binding.Epoch);
    }

    private static void DropRequests(string reason)
    {
        while (Requests.TryDequeue(out var r))
        {
            _uiToast = "未提交：角色或会话已失效";
            Write($"request dropped {r.Kind} epoch={r.Seen.Epoch} reason={reason}");
        }
    }

    private static bool TryIdentify(Frame f, out EntityRef hero, out SaveSlot slot)
    {
        hero = default; slot = default;
        if (f == null || !f.IsVerified) return false;
        var game = f.Game;
        if (game == null || !game.IsOffline) return false;
        var locals = game.GetLocalPlayers();
        if (!CanBind(true, true, locals?.Count ?? 0)) return false;
        var player = locals[0];
        if ((int)player < 0 || (int)player >= f.PlayerCount) return false;
        hero = f.GetPlayerHero(player);
        if (!hero.IsValid || !f.Exists(hero) || !RuntimeCharacterDataAPI.TryGetCharacterRef(f, hero, out var character)) return false;
        int index = character.Index;
        var rows = f.GetSharedVerifiedData()?.CrossReferences?.Characters;
        if (rows == null || index < 0 || index >= rows.Count) return false;
        var id = rows[index].LocalSaveId;
        slot = new(id.m_data1, id.m_data2);
        return slot != default;
    }

    private static void AfterEndOfFrame(Frame __0)
    {
        if (Nrfw.ProcessLifetime.IsQuitting) return;
        try
        {
            lock (SimLock)
            {
                if (!_enabled || !_sessionStarted || _eofFault.Disabled) return;
                Tick(__0);
                _eofFault.Success();
            }
        }
        catch (Exception e) { lock (SimLock) { Unbind("frame error"); _eofFault.Fail(e); } }
    }

    private static void Unbind(string reason)
    {
        if (_binding.Ready) { _binding = Binding.Empty(_binding.Epoch); _appliedStatsCount = 0; }
        DropRequests(reason);
    }

    private static void Tick(Frame f)
    {
        if (!TryIdentify(f, out var hero, out var slot)) { Unbind("frame/identity"); return; }
        int level = LevelSystem.GetLevel(f, hero);
        if (level <= 0) { Unbind("level"); return; }
        var b = _binding;
        if (b.Hero != hero.Raw || b.Slot != slot || b.Level != level)
        {
            if (!_store.Profiles.TryGetValue(slot.Key, out var p)) p = new();
            _binding = new(b.Epoch, hero.Raw, slot, level, p);
            _appliedStatsCount = 0;
            _refresh = true;
            var logKey = (slot, hero.Raw, level, p.SelectedClassId);
            if (_lastBoundLog != logKey) { _lastBoundLog = logKey; Write($"bound epoch={b.Epoch} slot={slot.Key} level={level} class={p.SelectedClassId}"); }
        }
        while (Requests.TryDequeue(out var r))
        {
            if (!ReferenceEquals(r.Seen, _binding) || _saveFault.Disabled || _statsFault.Disabled)
            {
                Write($"request dropped {r.Kind} epoch={r.Seen.Epoch} current={_binding.Epoch} reason=stale/disabled");
                _uiToast = "未提交：角色或职业状态已改变";
                continue;
            }
            Commit(r);
        }
        if (_refresh) { StatsSystem.RequestStatsUpdate(f, hero); _refresh = false; }
    }

    private static unsafe void AfterExtractStats(Frame __0, EntityRef __1, AttributeComponent* __2, StatsComponent* __3)
    {
        if (Nrfw.ProcessLifetime.IsQuitting) return;
        try
        {
            lock (SimLock)
            {
                var b = _binding;
                if (!_enabled || _statsFault.Disabled || __3 == null || !b.Build.HasActiveEffects || b.Hero != __1.Raw) return;
                if (!TryIdentify(__0, out var hero, out var slot) || hero.Raw != b.Hero || slot != b.Slot) return;
                // 05DFA851: inline array at +8, 0x76 slots of 24 bytes. The interop fixed-buffer proxy is NOT the native size.
                if (!ValidStatsSize(StatsComponent.SIZE)) throw new InvalidOperationException("StatsComponent size mismatch");
                long* scratch = stackalloc long[NativeStatsBytes / sizeof(long)];
                Buffer.MemoryCopy(__3, scratch, NativeStatsBytes, NativeStatsBytes);
                foreach (var e in b.Build.Effects) ((StatsComponent*)scratch)->Add(__0, (StatType)e.StatType, (StatModificationType)e.ModificationType, FP.FromRaw(e.FpRaw));
                Buffer.MemoryCopy(scratch, __3, NativeStatsBytes, NativeStatsBytes);
                var logKey = (b.Slot, b.Hero, b.Level, b.Build.ClassEnumId);
                if (_lastStatsLog != logKey) { _lastStatsLog = logKey; Write($"stats applied epoch={b.Epoch} slot={b.Slot.Key} class={b.Build.ClassEnumId} effects={b.Build.Effects.Length}"); }
                _appliedStatsCount = b.Build.Effects.Length;
                _statsFault.Success();
            }
        }
        catch (Exception e) { _appliedStatsCount = 0; _statsFault.Fail(e); }
    }

    private static void Submit(Binding seen, EditKind kind, int arg = 0, int delta = 0)
    {
        if (!_enabled || !Editable(seen) || !ReferenceEquals(seen, _binding))
        { _uiToast = "只读预览：未确认可编辑角色槽"; return; }
        _uiToast = "已请求，等待单机确认帧";
        Requests.Enqueue(new(seen, kind, arg, delta));
    }

    private static void LoadStore()
    {
        string json;
        try { json = File.ReadAllText(_profilePath); }
        catch (FileNotFoundException) { _store = new(); return; }
        _store = DeserializeStore(json, out bool recovered);
        if (recovered || string.IsNullOrWhiteSpace(json)) throw new InvalidDataException("profile store unreadable; refusing overwrite");
    }

    private static void Commit(Request r)
    {
        var b = r.Seen;
        if (!_store.Profiles.TryGetValue(b.Slot.Key, out var old)) old = new();
        var p = new CharacterClassProfile { SelectedClassId = old.SelectedClassId, TraitRanks = (int[])old.TraitRanks.Clone(), SavedBuilds = new(old.SavedBuilds) };
        switch (r.Kind)
        {
            case EditKind.Select:
                if (r.Arg != 0 && !ClassesCatalog.TryGetClass(r.Arg, out _)) return;
                SwitchClass(p, r.Arg, b.Level); break;
            case EditKind.Adjust:
                if (p.SelectedClassId == 0 || !TryAdjustTraitRank(p.TraitRanks, r.Arg, r.Delta, b.Build.AvailablePoints, out var ranks))
                { _uiToast = "未修改：点数或特质等级超出范围"; return; }
                p.TraitRanks = ranks; break;
            case EditKind.Respec:
                if (p.SelectedClassId == 0) return;
                p.TraitRanks = RespecRanks();
                break;
            default: return;
        }
        if (r.Kind != EditKind.Select) p.SavedBuilds[p.SelectedClassId.ToString(CultureInfo.InvariantCulture)] = p.TraitRanks;
        var candidate = new ProfileStore { Profiles = new(_store.Profiles) { [b.Slot.Key] = p } };
        var next = new Binding(b.Epoch, b.Hero, b.Slot, b.Level, p);
        string tmp = _profilePath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(tmp, JsonSerializer.Serialize(candidate));
            if (File.Exists(_profilePath)) File.Replace(tmp, _profilePath, null);
            else File.Move(tmp, _profilePath);
        }
        catch (Exception e)
        {
            _uiToast = "保存失败，职业档和加成未更改";
            _saveFault.Fail(e);
            try { File.Delete(tmp); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            return;
        }
        _saveFault.Success(); _store = candidate; _binding = next; _refresh = true; _appliedStatsCount = 0; _lastStatsLog = default;
        _uiToast = "职业档已保存";
        Write($"profile committed {r.Kind} epoch={b.Epoch} slot={b.Slot.Key} class={p.SelectedClassId}");
    }
}
