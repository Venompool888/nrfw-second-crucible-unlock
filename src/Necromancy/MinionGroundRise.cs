using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using Il2CppInterop.Runtime;
using Il2CppMoon.Forsaken;
using Il2CppMoon.TheLoop;
using Il2CppMoon.Timeline;
using Il2CppPhoton.Deterministic;
using Il2CppQuantum;
using MelonLoader;
using UnityEngine;
using EntityView = Il2CppMoon.Forsaken.EntityView;

namespace Necromancy
{
    public sealed partial class NecromancyMod
    {
        private static bool _riseEnabled = MinionGroundRisePolicy.DefaultEnabled;
        private static float _riseDurationSeconds = MinionGroundRisePolicy.DefaultDurationSeconds;
        private static bool _risePauseAi = MinionGroundRisePolicy.DefaultPauseAi;
        private static MinionRiseVfxMode _riseVfxMode = MinionRiseVfxMode.Ghost;

        private static bool _riseImmunityFailed, _riseAiPauseFailed, _riseSoundFailed;
        private static bool _riseTemplateLogged, _riseTemplateMissingLogged;
        private static int _riseSkipLogs, _riseSimLogs, _riseVisualLogs;

        private sealed class ActiveSimRise
        {
            internal EntityRef Entity;
            internal MinionRiseSimRun Run;
            internal long Start;
            internal QBoolean? IgnoreDamage, AiDisabled;
            internal EntityRef AiHost;
        }

        private readonly record struct PendingVisualRise(long Action, Vector3 SpawnPos, long CreatedMs);

        private sealed class ActiveVisualRise
        {
            internal ulong Entity;
            internal EntityView View;
            internal int ViewId;
            internal float Duration, Elapsed, LastAppliedOffsetY;
            internal double StartDepth;
            internal Vector3 LastWrittenPos;
            internal bool HasApplied;
        }

        private sealed class ActiveMeltPool
        {
            internal GameObject Root;
            internal Material PoolMaterial, GlowMaterial;
            internal Color PeakGlowColor;
            internal readonly List<Material> OwnedMaterials = new();
            internal readonly List<ParticleSystem> Particles = new();
            internal WwiseSoundAnimator SoundAnimator;
            internal float Duration, Elapsed;
            internal bool ParticlesStopped;
        }

        // Simulation-thread state.
        private static readonly ConcurrentQueue<(ulong Entity, long Action)> PendingSimRises = new();
        private static readonly Dictionary<ulong, ActiveSimRise> ActiveSimRises = new();

        // Cross-thread spawn queue -> main-thread visual & melt-pool lists.
        private static readonly ConcurrentDictionary<ulong, PendingVisualRise> PendingVisualRises = new();
        private static readonly Dictionary<ulong, ActiveVisualRise> ActiveVisualRises = new();
        private static readonly List<ActiveMeltPool> ActiveMeltPools = new();
        // T-145: wall-clock ms. The scene-wide fallback scan runs at most once per RiseScanIntervalMs, and at most
        // once per RiseExpiringScanIntervalMs while a request is in its last half second before the 3 s timeout.
        private const int RiseScanIntervalMs = 1000, RiseExpiringScanIntervalMs = 250;
        private static NecromancyIntervalGate _riseScanGate, _riseExpiringScanGate;

        private static GameObject _meltTemplate;
        private static volatile bool _riseVisualResetPending;
        private static int _riseVisualsStopped;
        private static bool _risePropIdsReady;
        private static int _idRiseAlpha, _idRiseAlbedoTint, _idRiseEmissionColor, _idRiseEmissiveColor, _idRiseTintColor, _idRiseColor;

        private static readonly string[] MeltStripComponents =
        {
            "MoonTimeline",
            "FloatMaterialPropertyAnimator",
            "ColorMaterialPropertyAnimator",
            "ScaleAnimatorEntity",
            "ParticleSystemAnimator",
            "ActivateAnimator",
            "FluxyTarget",
            "UberTransformFollow",
            "LightExtension",
            "PooledParticleSystem",
        };

        private static void InstallMinionGroundRise(MelonPreferences_Category category)
        {
            _riseEnabled = category.CreateEntry("minion_rise_enabled", MinionGroundRisePolicy.DefaultEnabled,
                description: "Play a ground-emergence transition (reversed Crucible descent curve) when summoning minions.").Value;
            float rawDuration = category.CreateEntry("minion_rise_duration_seconds", MinionGroundRisePolicy.DefaultDurationSeconds,
                description: "Seconds for a newly summoned minion to rise from underground (0.3..4.0).").Value;
            _riseDurationSeconds = MinionGroundRisePolicy.ClampDuration(rawDuration);
            _risePauseAi = category.CreateEntry("minion_rise_pause_ai", MinionGroundRisePolicy.DefaultPauseAi,
                description: "Pause minion AI and grant damage immunity during the ground-emergence window (offline only).").Value;
            string rawVfx = category.CreateEntry("minion_rise_vfx", MinionGroundRisePolicy.DefaultVfxModeText,
                description: "Ground melt pool VFX/sound on summon: ghost (spectral purple/blue), original (Crucible red/black), or off.").Value;
            _riseVfxMode = MinionGroundRisePolicy.ParseVfxMode(rawVfx);
            Write(FormattableString.Invariant(
                $"minion_rise enabled={_riseEnabled} duration={_riseDurationSeconds:0.##}s pause_ai={_risePauseAi} vfx={MinionGroundRisePolicy.VfxModeText(_riseVfxMode)}"));
        }

        private static void ResetMinionGroundRiseSim()
        {
            while (PendingSimRises.TryDequeue(out _)) { }
            ActiveSimRises.Clear();
            _riseImmunityFailed = false;
            _riseAiPauseFailed = false;
            PendingVisualRises.Clear();
            _riseVisualResetPending = true;
        }

        private static void StopGroundRiseVisuals()
        {
            if (Interlocked.Exchange(ref _riseVisualsStopped, 1) != 0) return;
            PendingVisualRises.Clear();
            if (Environment.CurrentManagedThreadId == _mainThreadId) ResetMinionGroundRiseVisuals();
            else _riseVisualResetPending = true;
        }

        private static void ResetMinionGroundRiseVisuals()
        {
            _riseVisualResetPending = false;
            _riseSoundFailed = false;
            _riseScanGate = default;
            _riseExpiringScanGate = default;
            MinionGroundRisePolicy.ClearActiveVisuals(ActiveVisualRises, ActiveMeltPools, UndoRiseOffset, DestroyMeltPool);
            _meltTemplate = null;
            _riseTemplateLogged = false;
            _riseTemplateMissingLogged = false;
        }

        private static bool HasActiveCustomBossEntrance(long actionGuid)
        {
            if (!IsPrivateBossAction(actionGuid)) return false;
            var session = _bossSession;
            var rune = BossAction(session, actionGuid);
            return rune != null && CanStartEntrance(session, rune.Rule.Entrance);
        }

        private static void TrackMinionGroundRiseSpawn(EntityRef entity, FPVector3 pos, AssetGuid action)
        {
            if (!_riseEnabled || !entity.IsValid) return;
            long actionGuid = action.Value;
            bool hasCustom = HasActiveCustomBossEntrance(actionGuid);
            if (!MinionGroundRisePolicy.ShouldRiseFromGround(_riseEnabled, hasCustom))
            {
                if (hasCustom && ++_riseSkipLogs <= 30)
                    Write("rise SKIP entity=" + entity.Raw + " action=" + BossId(actionGuid) + " reason=boss-entrance");
                return;
            }
            if (!ActiveSimRises.ContainsKey(entity.Raw))
                PendingSimRises.Enqueue((entity.Raw, actionGuid));
            if (!_enabled || _visualsDisabled) return;
            var spawnPos = new Vector3(pos.X.RawValue / 65536f, pos.Y.RawValue / 65536f, pos.Z.RawValue / 65536f);
            PendingVisualRises.TryAdd(entity.Raw, new PendingVisualRise(actionGuid, spawnPos, Environment.TickCount64));
            if (!_enabled || _visualsDisabled) PendingVisualRises.TryRemove(entity.Raw, out _); // Cutoff can race the enqueue.
        }

        private static bool IsMinionGroundRising(ulong entity)
        {
            if (ActiveSimRises.ContainsKey(entity)) return true;
            // The raised-minion update can run before the end-of-frame tick consumes a spawn.
            if (!PendingSimRises.IsEmpty)
                foreach (var pending in PendingSimRises)
                    if (pending.Entity == entity) return true;
            return false;
        }

        private static unsafe void TickMinionGroundRiseSim(Frame f)
        {
            if (!_riseEnabled || f == null || (PendingSimRises.IsEmpty && ActiveSimRises.Count == 0)) return;
            if (CoopSkips(f, CoopFeature.GroundRiseSim, "ground rise is visual only outside offline games"))
            {
                while (PendingSimRises.TryDequeue(out _)) { }
                // T-142: rises only start offline; if the offline flag is no longer readable (no game, or it threw),
                // end the ones in progress so no minion keeps its rise invincibility or paused AI.
                if (ActiveSimRises.Count > 0) RestoreActiveSimRises(f);
                return;
            }
            if (!_enabled)
            {
                while (PendingSimRises.TryDequeue(out _)) { }
                RestoreActiveSimRises(f);
                return;
            }
            try
            {
                long now = f.TimeSinceStart.RawValue;
                while (PendingSimRises.TryDequeue(out var item))
                {
                    if (ActiveSimRises.ContainsKey(item.Entity) || _bossSession?.Entrances.ContainsKey(item.Entity) == true) continue;
                    var entity = new EntityRef { Raw = item.Entity };
                    if (!EntityRefExtensions.Has<RaisedMinionComponent>(entity, f) || !AiUtils.ExistsAlive(f, entity)) continue;

                    long durationRaw = MinionGroundRisePolicy.DurationRaw(_riseDurationSeconds);
                    var active = new ActiveSimRise
                    {
                        Entity = entity,
                        Run = new MinionRiseSimRun(now, durationRaw),
                        Start = now,
                    };

                    var enabled = new QBoolean { Value = 1 };
                    bool immune = false, paused = false;
                    string aiPath = "off";
                    if (_risePauseAi && !_riseImmunityFailed)
                    {
                        try
                        {
                            if (EntityRefExtensions.Has<DamageResolverComponent>(entity, f))
                            {
                                var damage = EntityRefExtensions.Get<DamageResolverComponent>(entity, f);
                                if (damage != null)
                                {
                                    active.IgnoreDamage = damage->IgnoreDamage;
                                    damage->IgnoreDamage = enabled;
                                    immune = true;
                                }
                            }
                        }
                        catch (Exception e)
                        {
                            _riseImmunityFailed = true;
                            Write("rise invincible UNAVAILABLE " + e.GetType().Name + ": " + e.Message);
                        }
                    }
                    if (_risePauseAi && !_riseAiPauseFailed)
                    {
                        try
                        {
                            var ai = FindEntranceAi(f, entity, out var host, out aiPath);
                            if (ai != null)
                            {
                                active.AiHost = host;
                                active.AiDisabled = ai->IsDisabled;
                                ai->IsDisabled = enabled;
                                paused = true;
                            }
                        }
                        catch (Exception e)
                        {
                            _riseAiPauseFailed = true;
                            aiPath = "error";
                            Write("rise pause-ai UNAVAILABLE " + e.GetType().Name + ": " + e.Message);
                        }
                    }

                    ActiveSimRises.Add(item.Entity, active);
                    if (++_riseSimLogs <= 150)
                        Write("rise sim START entity=" + item.Entity + " action=" + BossId(item.Action) +
                              " duration=" + EntranceSeconds(durationRaw) + "s invincible=" + immune +
                              " aiPaused=" + paused + " ai=" + aiPath);
                }

                if (ActiveSimRises.Count == 0) return;
                List<(ulong Raw, string Reason)> done = null;
                foreach (var pair in ActiveSimRises)
                {
                    var active = pair.Value;
                    bool alive = EntityRefExtensions.Has<RaisedMinionComponent>(active.Entity, f) && AiUtils.ExistsAlive(f, active.Entity);
                    if (active.Run.ShouldFinish(now, alive, out string reason))
                    {
                        done ??= new List<(ulong, string)>();
                        done.Add((pair.Key, reason));
                    }
                }
                if (done == null) return;
                foreach (var (raw, reason) in done)
                {
                    var active = ActiveSimRises[raw];
                    try { RestoreSimRise(f, active); }
                    catch (Exception e) { Write("rise sim restore ERROR entity=" + raw + " " + e.GetType().Name + ": " + e.Message); }
                    ActiveSimRises.Remove(raw);
                    if (_riseSimLogs <= 150)
                        Write("rise sim END entity=" + raw + " reason=" + reason + " elapsed=" + EntranceSeconds(now - active.Start) + "s");
                }
            }
            catch (Exception e)
            {
                Write("rise sim DISABLED " + e.GetType().Name + ": " + e.Message);
                RestoreActiveSimRises(f);
            }
        }

        private static void RestoreActiveSimRises(Frame f)
        {
            foreach (var active in ActiveSimRises.Values)
                try { RestoreSimRise(f, active); }
                catch (Exception e) { Write("rise sim restore ERROR entity=" + active.Entity.Raw + " " + e.Message); }
            ActiveSimRises.Clear();
        }

        private static unsafe void RestoreSimRise(Frame f, ActiveSimRise active)
        {
            var entity = active.Entity;
            try
            {
                if (active.IgnoreDamage.HasValue && EntityRefExtensions.Has<DamageResolverComponent>(entity, f))
                {
                    var damage = EntityRefExtensions.Get<DamageResolverComponent>(entity, f);
                    if (damage != null) damage->IgnoreDamage = active.IgnoreDamage.Value;
                }
            }
            finally
            {
                if (active.AiDisabled.HasValue)
                {
                    var host = active.AiHost;
                    var ai = host.IsValid && f.Has(host, _entranceAiIndex)
                        ? (AiControllerComponent*)f.GetPointer(host, _entranceAiIndex) : null;
                    if (ai != null) ai->IsDisabled = active.AiDisabled.Value;
                    else Write("rise sim restore SKIP AI entity=" + entity.Raw + " original controller missing on host=" + host.Raw);
                }
            }
        }

        private static void NotifyBoundRiseView(EntityView view, ulong raw)
        {
            if (!_riseEnabled || view == null || raw == 0) return;
            if (PendingVisualRises.ContainsKey(raw) && IsActiveMinionView(view, raw))
                TryStartVisualRise(view, raw);
        }

        private static void UpdateMinionGroundRiseVisuals()
        {
            if (!_enabled || !_riseEnabled) return;
            if (_riseVisualResetPending) ResetMinionGroundRiseVisuals();
            if (!PendingVisualRises.IsEmpty)
            {
                long nowMs = Environment.TickCount64;
                bool expiring = false;
                foreach (var pair in PendingVisualRises)
                {
                    if (TryGetTrackedMinionView(pair.Key, out var view))
                        TryStartVisualRise(view, pair.Key);
                    else if (nowMs - pair.Value.CreatedMs > 2500)
                        expiring = true;
                }
                // Throttled fallback scan; repeated (still throttled) once a request nears its 3 s timeout so a view that
                // became active between scans still starts its rise instead of silently expiring.
                if (!PendingVisualRises.IsEmpty &&
                    (expiring ? _riseExpiringScanGate.TryTake(nowMs, RiseExpiringScanIntervalMs) : _riseScanGate.TryTake(nowMs, RiseScanIntervalMs)))
                {
                    var views = UnityEngine.Object.FindObjectsOfType(Il2CppType.Of<EntityView>());
                    if (views != null)
                    {
                        foreach (var obj in views)
                        {
                            var view = obj?.TryCast<EntityView>();
                            if (view == null || !view.gameObject.activeInHierarchy) continue;
                            ulong raw = view.EntityRef.Raw;
                            if (raw != 0 && PendingVisualRises.ContainsKey(raw))
                                TryStartVisualRise(view, raw);
                        }
                    }
                }
                foreach (var pair in PendingVisualRises)
                    if (nowMs - pair.Value.CreatedMs > 3000)
                        PendingVisualRises.TryRemove(pair);
            }
            PumpMeltPools();
        }

        private static void TryStartVisualRise(EntityView view, ulong raw)
        {
            // All callers supply a live view for raw; an inactive binding must not consume the pending rise.
            if (!_enabled || _visualsDisabled || !PendingVisualRises.TryRemove(raw, out var pending) || ActiveVisualRises.ContainsKey(raw)) return;
            try
            {
                double height = MeasureMinionHeight(view);
                double depth = MinionGroundRisePolicy.ComputeStartDepth(height);
                Vector3 groundPos = pending.SpawnPos != Vector3.zero ? pending.SpawnPos : view.transform.position;

                var active = new ActiveVisualRise
                {
                    Entity = raw,
                    View = view,
                    ViewId = view.GetInstanceID(),
                    Duration = _riseDurationSeconds,
                    StartDepth = depth,
                    Elapsed = 0f,
                };
                ActiveVisualRises[raw] = active;
                ApplyRiseOffset(active, (float)(-depth));

                bool hasVfx = false, hasSound = false;
                if (_riseVfxMode != MinionRiseVfxMode.Off)
                    (hasVfx, hasSound) = TrySpawnMeltPool(groundPos, depth, _riseDurationSeconds);

                if (++_riseVisualLogs <= 150)
                    Write(FormattableString.Invariant(
                        $"rise visual START entity={raw} go={view.gameObject.name} height={height:0.##}m depth={depth:0.##}m duration={_riseDurationSeconds:0.##}s vfx={(hasVfx ? MinionGroundRisePolicy.VfxModeText(_riseVfxMode) : "off")} sound={hasSound}"));
            }
            catch (Exception e) { VisualError("rise-visual-start", e); }
        }

        private static double MeasureMinionHeight(EntityView view)
        {
            if (view == null) return 0.0;
            var renderers = view.gameObject.GetComponentsInChildren<Renderer>(false);
            if (renderers == null || renderers.Length == 0) return 0.0;

            float minCharY = float.PositiveInfinity, maxCharY = float.NegativeInfinity;
            float minAnyY = float.PositiveInfinity, maxAnyY = float.NegativeInfinity;
            bool anyChar = false, anyMesh = false;
            foreach (var r in renderers)
            {
                if (r == null || r.TryCast<ParticleSystemRenderer>() != null) continue;
                var b = r.bounds;
                float sizeY = b.max.y - b.min.y;
                if (sizeY <= 0.05f || sizeY > 12f) continue;
                if (HasBaseCharacterShader(r, out _) || r.TryCast<SkinnedMeshRenderer>() != null)
                {
                    minCharY = System.Math.Min(minCharY, b.min.y);
                    maxCharY = System.Math.Max(maxCharY, b.max.y);
                    anyChar = true;
                }
                else
                {
                    minAnyY = System.Math.Min(minAnyY, b.min.y);
                    maxAnyY = System.Math.Max(maxAnyY, b.max.y);
                    anyMesh = true;
                }
            }
            if (anyChar && maxCharY > minCharY) return maxCharY - minCharY;
            if (anyMesh && maxAnyY > minAnyY) return maxAnyY - minAnyY;
            return 0.0;
        }

        private static void LateUpdateMinionGroundRise()
        {
            if (!_enabled || !_riseEnabled || ActiveVisualRises.Count == 0) return;
            float dt = System.Math.Max(0f, UnityEngine.Time.deltaTime);
            List<(ulong Entity, string Reason)> finished = null;
            foreach (var pair in ActiveVisualRises)
            {
                var active = pair.Value;
                var view = active.View;
                bool valid = view != null && view.gameObject.activeInHierarchy &&
                             view.EntityRef.Raw == active.Entity &&
                             view.GetInstanceID() == active.ViewId &&
                             view.TryCast<CharacterView>() is not { IsDead: true };
                if (!valid)
                {
                    if (view != null)
                        try { UndoRiseOffset(active); } catch { }
                    finished ??= new List<(ulong, string)>();
                    finished.Add((pair.Key, "aborted"));
                    continue;
                }

                active.Elapsed += dt;
                float offsetY = MinionGroundRisePolicy.EvaluateOffsetY(active.Elapsed, active.Duration, active.StartDepth);
                ApplyRiseOffset(active, offsetY);
                if (active.Elapsed >= active.Duration)
                {
                    finished ??= new List<(ulong, string)>();
                    finished.Add((pair.Key, "done"));
                }
            }
            if (finished == null) return;
            foreach (var (raw, reason) in finished)
            {
                if (ActiveVisualRises.TryGetValue(raw, out var active))
                {
                    if (_riseVisualLogs <= 150)
                        Write(FormattableString.Invariant(
                            $"rise visual END entity={raw} go={(active.View != null ? active.View.gameObject.name : "?")} reason={reason} elapsed={active.Elapsed:0.##}s"));
                    ActiveVisualRises.Remove(raw);
                }
            }
        }

        private static void ApplyRiseOffset(ActiveVisualRise active, float offsetY)
        {
            var t = active.View.transform;
            Vector3 cur = t.position;
            if (active.HasApplied && Vector3.SqrMagnitude(cur - active.LastWrittenPos) < 1e-6f)
                cur.y -= active.LastAppliedOffsetY;
            var next = new Vector3(cur.x, cur.y + offsetY, cur.z);
            t.position = next;
            active.LastWrittenPos = next;
            active.LastAppliedOffsetY = offsetY;
            active.HasApplied = true;
        }

        private static void UndoRiseOffset(ActiveVisualRise active)
        {
            if (!active.HasApplied || active.View == null) return;
            var t = active.View.transform;
            Vector3 cur = t.position;
            if (Vector3.SqrMagnitude(cur - active.LastWrittenPos) < 1e-6f)
                t.position = new Vector3(cur.x, cur.y - active.LastAppliedOffsetY, cur.z);
            active.HasApplied = false;
            active.LastAppliedOffsetY = 0f;
        }

        private static void EnsureRisePropertyIds()
        {
            if (_risePropIdsReady) return;
            _idRiseAlpha = Shader.PropertyToID("_Alpha");
            _idRiseAlbedoTint = Shader.PropertyToID("_AlbedoTint");
            _idRiseEmissionColor = Shader.PropertyToID("_EmissionColor");
            _idRiseEmissiveColor = Shader.PropertyToID("_EmissiveColor");
            _idRiseTintColor = Shader.PropertyToID("_TintColor");
            _idRiseColor = Shader.PropertyToID("_Color");
            _risePropIdsReady = true;
        }

        private static GameObject FindMeltPoolTemplate()
        {
            if (_meltTemplate != null) return _meltTemplate;
            var view = ViewFrame.Active;
            var players = view != null && !view.IsDisposed ? view.Players.Item2 : null;
            if (players == null || !players.TryGetLocalPlayerRef(out PlayerRef player) ||
                !players.TryGetHeroView(player, out HeroView heroView) || heroView == null)
                return null;
            var found = heroView.transform.Find("actions/misc/enterCrucibleRun/enterCrucibleMelt");
            if (found == null)
            {
                if (!_riseTemplateMissingLogged)
                {
                    _riseTemplateMissingLogged = true;
                    Write("rise melt TEMPLATE UNAVAILABLE on HeroView");
                }
                return null;
            }
            _meltTemplate = found.gameObject;
            if (!_riseTemplateLogged)
            {
                _riseTemplateLogged = true;
                Write("rise melt TEMPLATE READY go=" + _meltTemplate.name);
            }
            return _meltTemplate;
        }

        private static (bool VfxSpawned, bool SoundPlayed) TrySpawnMeltPool(Vector3 groundPos, double startDepth, float duration)
        {
            var template = FindMeltPoolTemplate();
            if (template == null) return (false, false);

            EnsureRisePropertyIds();
            GameObject clone = null;
            var pool = new ActiveMeltPool { Duration = duration };
            try
            {
                clone = UnityEngine.Object.Instantiate(template, GetVfxStagingHost());
                if (clone == null) return (false, false);
                clone.SetActive(false);
                clone.name = "NRFW_MinionRiseMelt";
                pool.Root = clone;

                var behaviours = clone.GetComponentsInChildren<MonoBehaviour>(true);
                if (behaviours != null)
                {
                    foreach (var mb in behaviours)
                    {
                        if (mb == null) continue;
                        string tn = mb.GetIl2CppType().Name;
                        if (Array.IndexOf(MeltStripComponents, tn) >= 0)
                        {
                            mb.enabled = false;
                            try { UnityEngine.Object.DestroyImmediate(mb); }
                            catch { UnityEngine.Object.Destroy(mb); }
                        }
                        else if (tn == "WwiseSoundAnimator")
                        {
                            pool.SoundAnimator ??= mb.TryCast<WwiseSoundAnimator>();
                        }
                    }
                }

                var lights = clone.GetComponentsInChildren<Light>(true);
                if (lights != null)
                    foreach (var light in lights)
                        if (light != null) light.enabled = false;

                var rootRend = clone.GetComponent<ParticleSystemRenderer>();
                if (rootRend != null)
                {
                    rootRend.enabled = false;
                    try { UnityEngine.Object.DestroyImmediate(rootRend); }
                    catch { UnityEngine.Object.Destroy(rootRend); }
                }
                var rootPs = clone.GetComponent<ParticleSystem>();
                if (rootPs != null)
                {
                    var em = rootPs.emission;
                    em.enabled = false;
                    try { UnityEngine.Object.DestroyImmediate(rootPs); }
                    catch { UnityEngine.Object.Destroy(rootPs); }
                }

                foreach (string off in new[] { "targetMain (1)", "targetMainScale", "cerimPoolTarget", "vfx/light", "vfx2/light" })
                    clone.transform.Find(off)?.gameObject.SetActive(false);

                clone.transform.Find("decals")?.gameObject.SetActive(true);

                bool ghost = _riseVfxMode == MinionRiseVfxMode.Ghost;
                var poolDecal = CloneRendererMaterial(clone.transform.Find("decals/cerimPool_player_Decal"), pool.OwnedMaterials);
                if (poolDecal != null)
                {
                    pool.PoolMaterial = poolDecal;
                    if (poolDecal.HasFloat(_idRiseAlpha)) poolDecal.SetFloat(_idRiseAlpha, 0f);
                    if (ghost)
                    {
                        if (poolDecal.HasColor(_idRiseAlbedoTint)) poolDecal.SetColor(_idRiseAlbedoTint, new Color(0.24f, 0.14f, 0.48f, 1f));
                        if (poolDecal.HasColor(_idRiseEmissionColor)) poolDecal.SetColor(_idRiseEmissionColor, new Color(0.10f, 0.05f, 0.25f, 1f));
                    }
                }

                var glowDecal = CloneRendererMaterial(clone.transform.Find("decals/decal_plague_glow/plague_glow_decal"), pool.OwnedMaterials);
                if (glowDecal != null)
                {
                    pool.GlowMaterial = glowDecal;
                    if (glowDecal.HasFloat(_idRiseAlpha)) glowDecal.SetFloat(_idRiseAlpha, 0f);
                    if (glowDecal.HasColor(_idRiseEmissionColor)) glowDecal.SetColor(_idRiseEmissionColor, Color.black);
                    if (ghost && glowDecal.HasColor(_idRiseAlbedoTint))
                        glowDecal.SetColor(_idRiseAlbedoTint, new Color(2.4f, 1.6f, 14f, 1f));
                    pool.PeakGlowColor = ghost ? new Color(90f, 45f, 240f, 1f) : new Color(767f, 136f, 156f, 1f);
                }

                foreach (string mistPath in new[] { "vfx/loopingMist", "vfx2/loopingMist" })
                {
                    var mat = CloneRendererMaterial(clone.transform.Find(mistPath), pool.OwnedMaterials);
                    if (mat != null && ghost)
                    {
                        if (mat.HasColor(_idRiseTintColor)) mat.SetColor(_idRiseTintColor, new Color(0.45f, 0.28f, 0.85f, 0.85f));
                        if (mat.HasColor(_idRiseColor)) mat.SetColor(_idRiseColor, new Color(0.55f, 0.38f, 0.95f, 0.85f));
                    }
                }
                var mudMat = CloneRendererMaterial(clone.transform.Find("vfx/mudSplashC"), pool.OwnedMaterials);
                if (mudMat != null && ghost && mudMat.HasColor(_idRiseEmissiveColor))
                    mudMat.SetColor(_idRiseEmissiveColor, new Color(0.08f, 0.04f, 0.22f, 1f));

                // Use single-arg SetParent(null): SetParent(Transform, bool) is a stripped stub in this game's CoreModule.
                clone.transform.SetParent(null);
                clone.transform.position = groundPos;
                clone.transform.localScale = Vector3.one * MinionGroundRisePolicy.ComputePoolScale(startDepth);
                clone.SetActive(true);

                foreach (string psPath in new[] { "vfx/loopingMist", "vfx2/loopingMist", "vfx/mudSplashC", "vfx/meshFlesh" })
                {
                    var ps = clone.transform.Find(psPath)?.GetComponent<ParticleSystem>();
                    if (ps != null)
                    {
                        ps.Clear(false);
                        ps.Play(false);
                        pool.Particles.Add(ps);
                    }
                }

                bool soundPlayed = false;
                if (pool.SoundAnimator != null && !_riseSoundFailed)
                {
                    try
                    {
                        pool.SoundAnimator.OnStartPlayback();
                        soundPlayed = true;
                    }
                    catch (Exception e)
                    {
                        _riseSoundFailed = true;
                        Write("rise melt sound UNAVAILABLE " + e.GetType().Name + ": " + e.Message);
                    }
                }

                ActiveMeltPools.Add(pool);
                return (true, soundPlayed);
            }
            catch (Exception e)
            {
                DestroyMeltPool(pool);
                if (clone != null && pool.Root == null)
                    try { UnityEngine.Object.Destroy(clone); } catch { }
                VisualError("rise-melt-spawn", e);
                return (false, false);
            }
        }

        private static Material CloneRendererMaterial(Transform node, List<Material> ownedMaterials)
        {
            if (node == null) return null;
            var rend = node.GetComponent<Renderer>();
            if (rend == null || rend.sharedMaterial == null) return null;
            var mat = new Material(rend.sharedMaterial);
            rend.sharedMaterial = mat;
            ownedMaterials.Add(mat);
            return mat;
        }

        private static void PumpMeltPools()
        {
            if (ActiveMeltPools.Count == 0) return;
            float dt = System.Math.Max(0f, UnityEngine.Time.deltaTime);
            for (int i = ActiveMeltPools.Count - 1; i >= 0; --i)
            {
                var pool = ActiveMeltPools[i];
                if (pool.Root == null)
                {
                    DestroyMeltPool(pool);
                    ActiveMeltPools.RemoveAt(i);
                    continue;
                }
                pool.Elapsed += dt;
                var sample = MinionGroundRisePolicy.EvaluateMeltPool(pool.Elapsed, pool.Duration);
                if (pool.PoolMaterial != null && pool.PoolMaterial.HasFloat(_idRiseAlpha))
                    pool.PoolMaterial.SetFloat(_idRiseAlpha, sample.PoolAlpha);
                if (pool.GlowMaterial != null)
                {
                    if (pool.GlowMaterial.HasFloat(_idRiseAlpha))
                        pool.GlowMaterial.SetFloat(_idRiseAlpha, sample.GlowAlpha);
                    if (pool.GlowMaterial.HasColor(_idRiseEmissionColor))
                        pool.GlowMaterial.SetColor(_idRiseEmissionColor, pool.PeakGlowColor * sample.GlowIntensity);
                }
                if (!pool.ParticlesStopped && pool.Elapsed >= pool.Duration)
                {
                    pool.ParticlesStopped = true;
                    foreach (var ps in pool.Particles)
                        if (ps != null) ps.Stop(false);
                }
                if (sample.Finished)
                {
                    DestroyMeltPool(pool);
                    ActiveMeltPools.RemoveAt(i);
                }
            }
        }

        private static void DestroyMeltPool(ActiveMeltPool pool)
        {
            if (pool == null) return;
            if (pool.SoundAnimator != null)
                try { pool.SoundAnimator.ForceStopSound(); } catch { }
            if (pool.Root != null)
                try { UnityEngine.Object.Destroy(pool.Root); } catch { }
            foreach (var mat in pool.OwnedMaterials)
                if (mat != null)
                    try { UnityEngine.Object.Destroy(mat); } catch { }
            pool.OwnedMaterials.Clear();
            pool.Particles.Clear();
            pool.Root = null;
            pool.PoolMaterial = null;
            pool.GlowMaterial = null;
            pool.SoundAnimator = null;
        }
    }
}
