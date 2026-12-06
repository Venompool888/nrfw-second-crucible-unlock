using System;
using Il2Cpp;
using Il2CppPhoton.Deterministic;
using Il2CppQuantum;

namespace Arsenal
{
    internal static partial class ArsenalBucklerRepair
    {
        private static Action<string> _log = _ => { };

        private sealed record Registration(IntPtr Storage, IntPtr ClonePointer, ProjectileData Projectile, TimelineActionData Timeline);
        private static volatile Registration _ready;
        private static ProjectileData _ownedClone;

        internal static bool TryGetReadyClone(out IntPtr storage, out IntPtr clonePointer, out ProjectileData clone)
        {
            var r = _ready;
            if (r != null && r.Storage != IntPtr.Zero && r.ClonePointer != IntPtr.Zero && r.Projectile != null)
            {
                storage = r.Storage;
                clonePointer = r.ClonePointer;
                clone = r.Projectile;
                return true;
            }
            storage = IntPtr.Zero;
            clonePointer = IntPtr.Zero;
            clone = null;
            return false;
        }

        internal static void ResetRegistration(bool keepDynClone = true)
        {
            var previous = _ready;
            _ready = null;
            if (!keepDynClone) _ownedClone = null;
            _guardLogs = 0;
            try
            {
                var events = previous?.Timeline?.ProjectileEvents;
                if (events != null && events.Count == 1 && CountBoomerangEvents(events) == 1) events.Clear();
            }
            catch (Exception e) { ReportError("buckler-reset-event", e); }
        }
        private static int _guardLogs;
        internal static volatile bool BoomerangEnabled = true;

        // ---- T-087 Round 3: native storage registration (InitializeContentSystem.OnInit POSTFIX) ----
        //
        // Native InitializeContentSystem.ExportRandomAssets only exports static QDB assets into the
        // InstanceDataStorageSystem slots; it never enumerates DynamicAssetDB. InstantiationAPI.Create
        // resolves the spawned EntityData through InstanceDataStorageSystem.Resolve(EntityDataId), which
        // throws InstanceDataLookupException on a miss. ActionSystem.UpdateActionLayerAction catches it
        // before advancing the action clock, so an unregistered clone throws every tick until the native
        // ProblemWatchDog quits the game (excavation session 2026-12-02 22:23). Register the clone here,
        // read it back through the same native Resolve path, and fail closed by removing the
        // ProjectileEvent when anything does not check out.
        internal static void EnsureSimulationReady(Frame f)
        {
            if (_flightDisabled) return;
            _ready = null;
            IntPtr pointer = IntPtr.Zero;
            string reason = BoomerangEnabled ? "owned clone unavailable in DynamicAssetDB" : "disabled by enable_buckler_boomerang=false";
            bool ok = false;
            try
            {
                var storage = f.InstanceDataStorage;
                pointer = storage?.Pointer ?? IntPtr.Zero;
                if (pointer == IntPtr.Zero) reason = "storage unavailable";
                else if (BoomerangEnabled && EnsureBucklerProjectileRegistered(f) &&
                         RegisterCloneInStorage(f, storage, out var clone, out reason) &&
                         EnsureBoomerangEventAttached(f, out var timeline, out reason))
                {
                    _ready = new Registration(pointer, clone.Pointer, clone, timeline);
                    ok = true;
                }
            }
            catch (Exception e) { reason = e.GetType().Name + ": " + e.Message; ReportError("buckler-storage", e); }

            if (!ok)
            {
                try { DetachBoomerangEvent(f, reason); }
                catch (Exception e) { ReportError("buckler-detach", e); }
            }
            _log("buckler projectile " + ArsenalBucklerPolicy.ReadinessLabel(ok) + " storage=" + pointer +
                 (ok ? "" : " reason=" + reason));
        }

        private static bool RegisterCloneInStorage(Frame f, InstanceDataStorageSystem storage, out ProjectileData clone, out string reason)
        {
            long id = ArsenalBucklerCatalog.BucklerThrowProjectileGuid;
            clone = f.DynamicAssetDB?.FindAsset(MakeGuid(id))?.TryCast<ProjectileData>();
            if (clone == null || clone.Guid.Value != id) { reason = "clone missing from DynamicAssetDB"; return false; }

            var slot = storage.m_storageEntityData;
            var lookup = slot?.m_lookup;
            var list = slot?.m_storage;
            if (lookup == null || list == null) { reason = "EntityData slot unavailable"; return false; }

            // OnInit swallows native Initialize failures; require proof the static export ran.
            bool templateExported = lookup.ContainsKey(ArsenalBucklerCatalog.ThrowAxeProjectileTemplateGuid);
            bool present = lookup.TryGetValue(id, out int idx);
            var action = ArsenalBucklerPolicy.DecideRegistration(templateExported, present);
            if (action == BucklerRegistrationAction.Fail) { reason = "native EntityData export missing (template not in storage)"; return false; }
            if (action == BucklerRegistrationAction.Add)
            {
                EntityData asEntityData = clone; // typed local selects Add(EntityData); native insert throws on duplicates
                var added = storage.Add(asEntityData);
                if (!lookup.TryGetValue(id, out idx) || idx != added.m_index) { reason = "Add readback mismatch"; return false; }
            }

            if (!ArsenalBucklerPolicy.IsValidStorageIndex(idx, list.Count)) { reason = "storage index out of range " + idx + "/" + list.Count; return false; }
            var stored = list[idx - 1];
            if (stored == null || stored.Pointer != clone.Pointer) { reason = "foreign object under clone GUID"; return false; }

            // Same lookup InstantiationAPI.Create performs.
            var viaNative = storage.Resolve(new EntityDataId { InternalId = id }).Get(f);
            if (viaNative == null || viaNative.Pointer != clone.Pointer) { reason = "native Resolve readback mismatch"; return false; }

            long viewData = clone.ViewData.Id.Value;
            if (viewData != ArsenalBucklerCatalog.ThrowAxeViewDataGuid)
            {
                reason = "unexpected ViewData=" + viewData;
                return false;
            }
            _log("buckler EntityData registered index=" + idx + " added=" + (action == BucklerRegistrationAction.Add) +
                 " viewData=" + viewData);
            reason = "";
            return true;
        }

        private static bool EnsureBoomerangEventAttached(Frame f, out TimelineActionData td, out string reason)
        {
            td = ResolveAsset<ActionData>(f, ArsenalBucklerCatalog.ShieldThrowActionGuid)?.TimelineData;
            var events = td?.ProjectileEvents;
            if (events == null) { reason = "shield_throw TimelineData missing"; return false; }
            if (CountBoomerangEvents(events) == 1 && events.Count == 1) { reason = ""; return true; }
            // A previous session may have detached it, or a reused storage address skipped the prefix.
            int n = RebuildProjectileEvents(td, ArsenalBucklerCatalog.ThrowReleaseFrame);
            if (n != 1 || CountBoomerangEvents(events) != 1) { reason = "ProjectileEvent rebuild failed"; return false; }
            _log("buckler shield_throw ProjectileEvent re-attached");
            reason = "";
            return true;
        }

        private static int CountBoomerangEvents(Il2CppSystem.Collections.Generic.List<ActionProjectileEvent> events)
        {
            int n = 0;
            for (int i = 0; i < events.Count; ++i)
            {
                var e = events[i];
                if (e != null && e.OverrideProjectile.Id.Value == ArsenalBucklerCatalog.BucklerThrowProjectileGuid) ++n;
            }
            return n;
        }

        private static void DetachBoomerangEvent(Frame f, string reason)
        {
            var td = ResolveAsset<ActionData>(f, ArsenalBucklerCatalog.ShieldThrowActionGuid)?.TimelineData;
            td?.ProjectileEvents?.Clear();
            _log("WARN buckler projectile NOT ready (" + reason + "); shield_throw ProjectileEvents removed, throw plays as animation only");
        }

        // Hook 13 (last resort). Read-only: never adds to storage, never creates assets, never skips the
        // native method. Only acts on our clone GUID; substitutes the natively registered throwAxe data when
        // the clone is not registered for this storage, so Spawn and Release complete instead of throwing
        // every tick.
        private static void AfterGetProjectileData(Frame __0, ActionProjectileEvent __2, ref ProjectileData __result)
        {
            try
            {
                if (__0 == null || __2 == null ||
                    __2.OverrideProjectile.Id.Value != ArsenalBucklerCatalog.BucklerThrowProjectileGuid)
                    return;

                var known = _ready;
                try
                {
                    bool registered = known != null && known.Storage == __0.InstanceDataStorage?.Pointer;
                    if (!ArsenalBucklerPolicy.NeedsFallback(registered, known != null && known.ClonePointer == __result?.Pointer)) return;
                }
                catch (Exception e) { ReportError("buckler-guard-storage", e); }

                var fallback = ResolveAsset<ProjectileData>(__0, ArsenalBucklerCatalog.ThrowAxeProjectileTemplateGuid);
                if (fallback != null) __result = fallback;
                if (System.Threading.Interlocked.Increment(ref _guardLogs) <= 5)
                    _log("WARN buckler guard fallback applied=" + (fallback != null) + " published=" + (known != null));
            }
            catch (Exception e) { ReportError("buckler-guard", e); }
        }

        static partial void SanitizeClonePayloads(ProjectileData clone);

        private static bool EnsureBucklerProjectileRegistered(Frame f)
        {
            var dyn = f.DynamicAssetDB;
            if (dyn == null)
            {
                _log("WARN buckler projectile skipped: DynamicAssetDB null");
                return false;
            }

            var projGuid = MakeGuid(ArsenalBucklerCatalog.BucklerThrowProjectileGuid);
            var existing = dyn.FindAsset(projGuid);
                var cloneExisting = dyn.FindAsset(projGuid)?.TryCast<ProjectileData>();
                if (cloneExisting != null && _ownedClone != null && cloneExisting.Pointer == _ownedClone.Pointer) return true;
                if (existing != null)
                {
                    if (_ownedClone != null && existing.Pointer == _ownedClone.Pointer) return true;
                    _log("WARN foreign dynamic asset under buckler GUID=" + projGuid.Value);
                    return false;
                }

            var template = ResolveAsset<ProjectileData>(f, ArsenalBucklerCatalog.ThrowAxeProjectileTemplateGuid);
            if (template == null)
            {
                _log("WARN missing ProjectileData template throwAxeThrowableData=" +
                     ArsenalBucklerCatalog.ThrowAxeProjectileTemplateGuid);
                return false;
            }

            var serializer = f.Context?.AssetSerializer;
            if (serializer == null)
            {
                _log("WARN AssetSerializer null; cannot clone ProjectileData");
                return false;
            }

            var rawBytes = IAssetSerializerExtensions.AssetToByteArray(serializer, template);
            var copies = IAssetSerializerExtensions.AssetsFromByteArray(serializer, rawBytes);
            var clone = copies != null && copies.Length == 1 ? copies[0]?.TryCast<ProjectileData>() : null;
            if (clone == null || clone.Pointer == template.Pointer)
            {
                _log("WARN ProjectileData deep clone failed");
                return false;
            }

            clone.Path = "NRFW/Arsenal/BucklerThrowProjectile";
            clone.Guid = default;
            clone.Mode = ProjectileMode.Linear;
            clone.Speed = SecOrValFP(ArsenalBucklerCatalog.BoomerangOutboundSpeed);
            clone.Lifetime = SecOrValFP(ArsenalBucklerCatalog.BoomerangLifetimeSeconds);
            clone.Gravity = FP._0;
            clone.Allow3DRotation = false;
            clone.AlignToVelocity = false;
            clone.ExplodeOnExpiration = false;
            SanitizeClonePayloads(clone);
            clone.BreaksBlock = true;
            clone.HitResponse = new ProjectileCollisionResponse
            {
                ResponseType = ProjectileCollisionResponseType.Pierce,
            };
            clone.BlockResponse = new ProjectileCollisionResponse
            {
                ResponseType = ProjectileCollisionResponseType.Stop,
            };

            var strikes = clone.StrikeDamageData;
            if (strikes != null && strikes.Length > 0)
            {
                var d0 = strikes[0];
                d0.BaseDamage = FP._0;
                d0.DamagePercentageModifier = FP._0;
                d0.BasePoiseOffset = FP.FromRaw((long)Math.Round(ArsenalBucklerCatalog.RicochetBasePoiseOffset * ArsenalBucklerCatalog.RawFpOne));
                d0.KickbackMulti = FP.FromRaw(78643L); // 1.2x kickback
                d0.DamageCompoundingPercentageModifier = FP.FromRaw((long)Math.Round((ArsenalBucklerCatalog.RicochetBaseDamageScale - 1.0) * ArsenalBucklerCatalog.RawFpOne));
                d0.DamageSchool = (DamageSchool)ArsenalShieldPolishCatalog.DamageSchoolPhysical;
                d0.VisualType = (DamageVisualType)ArsenalShieldPolishCatalog.DamageVisualCrushLight;
                strikes[0] = d0;
            }

            f.AddAsset(clone, projGuid);
            var readback = dyn.FindAsset(projGuid)?.TryCast<ProjectileData>();
            if (readback == null || readback.Pointer != clone.Pointer)
            {
                _log("WARN BucklerThrowProjectile AddAsset readback mismatch");
                return false;
            }
            _ownedClone = clone;
            return true;
        }

        private static int RebuildProjectileEvents(TimelineActionData td, int releaseFrame)
        {
            var list = td.ProjectileEvents;
            if (list == null) return 0;

            list.Clear();
            FP t = FrameFP(releaseFrame);
            list.Add(new ActionProjectileEvent
            {
                SpawnTime = t,
                ReleaseTime = t,
                WindowsStartTime = t,
                WindowEndTime = t,
                OverrideProjectile = new AssetRefProjectileData
                {
                    Id = MakeGuid(ArsenalBucklerCatalog.BucklerThrowProjectileGuid),
                },
                SpawnParams = new SpawnTransformParams
                {
                    BoneId = CharacterBoneId.LeftHandWeaponSocket,
                    PosType = SpawnPositioningType.PlayerPosition,
                    OrientationType = SpawnOrientationType.PlayerOrientation,
                    LocalPos = new FPVector3
                    {
                        X = FP._0,
                        Y = FP._1,
                        Z = FP.FromRaw(16384L), // 0.25m ahead at chest height so point-blank hits connect
                    },
                    LocalRot = new FPQuaternion { W = FP._1 },
                    UseSpawnDirection = true,
                    UseSpawnDirectionAsFallback = true,
                    SpawnDirection = new FPVector3 { Z = FP._1 },
                },
                FollowSpawnTransform = false,
                TargetGroup = DamageTargetGroup.Enemies,
                TargetMode = ActionProjectileTargetMode.ActionTarget,
                DirectionSettings = new ActionProjectileDirectionSettings
                {
                    Enabled = true,
                    IncludeMovement = true,
                    TargetSnapConeAngle = FP.FromRaw(45L * ArsenalBucklerCatalog.RawFpOne),
                    HorizontalAngleMax = FP.FromRaw(30L * ArsenalBucklerCatalog.RawFpOne),
                },
                BehaviorOverride = new BehaviorOverrideSettings
                {
                    PierceThroughEnemies = true,
                    SpeedMultiplier = FP._1,
                },
                Charge = FP.FromRaw(-ArsenalBucklerCatalog.RawFpOne),
            });
            return list.Count;
        }

        private static AssetGuid MakeGuid(long value) => new() { Value = value };
        private static FP FrameFP(int frame) => FP.FromRaw(ArsenalBucklerCatalog.FrameToRawFP(frame));
        private static FP SecOrValFP(double val) => FP.FromRaw(ArsenalBucklerCatalog.SecondsToRawFP(val));

        private static T ResolveAsset<T>(Frame f, long guid) where T : AssetObject =>
            f.Context?.ResourceManager?.GetAsset(MakeGuid(guid))?.TryCast<T>();
    }
}
