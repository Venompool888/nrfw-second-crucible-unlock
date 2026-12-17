using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.CompilerServices;
using Il2Cpp;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Il2CppMoon.Wwise;
using Nrfw.Ui;
using UnityEngine;
using UnityEngine.UI;
using UnityMesh = UnityEngine.Mesh;
using UnityObject = UnityEngine.Object;

namespace TestRoom
{
    internal static class TestRoomViews
    {
        private enum ViewCommandKind
        {
            Retire = 1,
            Build = 2,
            StopRoomAudio = 3,
            AudioCue = 4,
        }

        private readonly struct ViewCommand
        {
            public ViewCommandKind Kind { get; }
            public int Generation { get; }
            public string Reason { get; }
            public uint EventId { get; }
            public RoomRenderBuildCommand BuildCmd { get; }

            public ViewCommand(ViewCommandKind kind, int generation, string reason = "", uint eventId = 0u, RoomRenderBuildCommand buildCmd = null)
            {
                Kind = kind;
                Generation = generation;
                Reason = reason ?? "";
                EventId = eventId;
                BuildCmd = buildCmd;
            }
        }

        // Single ordered command queue preserves exact FIFO across Build / Retire / StopAudio / AudioCue (R2-P2-05, P1-07).
        private static readonly ConcurrentQueue<ViewCommand> CommandQueue = new();
        private static readonly TestRoomCircuitBreaker Breaker = new("views", 6);
        private static readonly HashSet<uint> UnresolvedAudioEvents = new();
        private static readonly PresentationGenerationGuard GenGuard = new();
        private static readonly TimeScaleOwnerPolicy TimeScalePolicy = new();

        private static volatile RoomRenderUpdateSnapshot _latestUpdate;
        private static string _lastTimeScaleConflict = "";
        private static readonly PresentationHealthGuard HealthGuard = new();
        private static GameObject _roomRoot;
        private static GameObject _elevatorPlatformGo;
        private static GameObject _elevatorRingGo;
        private static float _elevatorDockY;
        private static float _elevatorTopOffsetY;
        private static readonly List<GameObject> PlateSlabObjects = new();
        private static readonly List<float> PlateBaseY = new();
        private static readonly List<(int MaskBit, GameObject BeaconGo)> AssistBeacons = new();
        private static readonly List<UnityObject> OwnedResources = new();

        private static GameObject _roomAudioHostGo;
        private static SoundHost _roomAudioHost;
        private static ulong _roomAudioHostId;

        private static GameObject _uiAudioHostGo;
        private static SoundHost _uiAudioHost;
        private static ulong _uiAudioHostId;

        private static UguiCanvasRoot _hudCanvas;
        private static Text _hudTitleText;
        private static Text _hudBodyText;
        private static bool _hudFailed;
        private static string _lastHudKey = "";

        internal static void EnqueueBuildRoom(RoomRenderBuildCommand cmd)
        {
            if (cmd == null) return;
            if (Breaker.IsTripped)
            {
                TestRoomSimulation.NotifyViewBuildResult(cmd.RoomGeneration, false, "views-breaker-already-tripped");
                return;
            }
            CommandQueue.Enqueue(new ViewCommand(ViewCommandKind.Build, cmd.RoomGeneration, buildCmd: cmd));
        }

        internal static void EnqueueRetireRoom(int generation, string reason)
        {
            if (Breaker.IsTripped) return;
            CommandQueue.Enqueue(new ViewCommand(ViewCommandKind.Retire, generation, reason: reason));
        }

        internal static void EnqueueStopRoomAudio(int generation)
        {
            if (Breaker.IsTripped) return;
            CommandQueue.Enqueue(new ViewCommand(ViewCommandKind.StopRoomAudio, generation));
        }

        internal static void EnqueueAudioCue(int generation, uint eventId)
        {
            if (eventId == 0u || Breaker.IsTripped || !TestRoomMod.Config.EnableAudio) return;
            CommandQueue.Enqueue(new ViewCommand(ViewCommandKind.AudioCue, generation, eventId: eventId));
        }

        internal static void EnqueueRenderUpdate(RoomRenderUpdateSnapshot snapshot)
        {
            if (!Breaker.IsTripped)
                _latestUpdate = snapshot;
        }

        internal static void PlayGlobalUiCue(uint eventId)
        {
            if (eventId == 0u || !TestRoomMod.Config.EnableAudio) return;
            try
            {
                if (!AkSoundEngine.IsInitialized()) return;
                EnsureUiAudioHost();
                if (_uiAudioHostId != 0UL)
                    AkSoundEngine.PostEvent(eventId, _uiAudioHostId);
            }
            catch { }
        }

        internal static void PumpMainThread()
        {
            if (Breaker.IsTripped)
            {
                DrainCommandsOnBreakerTrip();
                ReleaseTimeScaleOwner();
                return;
            }

            try
            {
                while (CommandQueue.TryDequeue(out ViewCommand cmd))
                {
                    switch (cmd.Kind)
                    {
                        case ViewCommandKind.Retire:
                            if (GenGuard.Retire(cmd.Generation) || (_roomRoot != null && GenGuard.ActiveGen == 0))
                                DestroyRoomVisualsOnMainThread(cmd.Reason, resetActiveGen: false);
                            break;

                        case ViewCommandKind.Build:
                            if (GenGuard.TryAcceptBuild(cmd.Generation))
                            {
                                BuildRoomVisualsAtomic(cmd.BuildCmd);
                            }
                            break;

                        case ViewCommandKind.StopRoomAudio:
                            if (GenGuard.CanDispatchAudio(cmd.Generation))
                                StopRoomAudioOnMainThread();
                            break;

                        case ViewCommandKind.AudioCue:
                            if (GenGuard.CanDispatchAudio(cmd.Generation))
                                DispatchRoomAudioCue(cmd.EventId);
                            break;
                    }
                }

                if (HealthGuard.EvaluateRootHealth(GenGuard.ActiveGen, _roomRoot != null, out int lostGen))
                {
                    TestRoomMod.Warn("[views] committed Unity room root unexpectedly destroyed gen=" + lostGen + "; reporting presentation loss.");
                    DestroyRoomVisualsOnMainThread("unity-root-destroyed", resetActiveGen: true);
                    TestRoomSimulation.NotifyPresentationLost(lostGen, "unity-root-destroyed");
                }

                ApplyLatestRenderUpdate();
                SyncHudOverlay();

                RoomHudSnapshot hud = TestRoomSimulation.GetHudSnapshot();
                if (TimeScalePolicy.OwnedScale.HasValue ||
                    TimeScalePolicy.PendingRestoreAfterPause ||
                    (hud != null && hud.Lifecycle == RoomLifecycleState.Active && hud.SlowMoEnabled && TestRoomSimulation.CurrentSlowMoPresetIndex != 0))
                {
                    UpdateTimeScaleSafety();
                }
            }
            catch (Exception e)
            {
                if (Breaker.Record(e, TestRoomMod.Error))
                {
                    int failedActiveGen = GenGuard.ActiveGen;
                    DrainCommandsOnBreakerTrip();
                    ReleaseTimeScaleOwner();
                    DestroyRoomVisualsOnMainThread("views-breaker");
                    DestroyHudOnMainThread();
                    // R3-P1-04: Notify coordinator if an active presentation was torn down so native collisions don't stay invisible.
                    if (failedActiveGen > 0)
                        TestRoomSimulation.NotifyPresentationLost(failedActiveGen, "views-breaker-post-activation");
                }
            }
        }

        internal static void ShutdownMainThread()
        {
            while (CommandQueue.TryDequeue(out _)) { }
            ReleaseTimeScaleOwner();
            DestroyRoomVisualsOnMainThread("shutdown");
            DestroyAudioHost(ref _roomAudioHostGo, ref _roomAudioHost, ref _roomAudioHostId);
            DestroyAudioHost(ref _uiAudioHostGo, ref _uiAudioHost, ref _uiAudioHostId);
            DestroyHudOnMainThread();
            HealthGuard.Reset();
            GenGuard.Reset();
            TimeScalePolicy.Reset();
            _lastTimeScaleConflict = "";
            Breaker.Reset();
            _hudFailed = false;
        }

        private static void DrainCommandsOnBreakerTrip()
        {
            while (CommandQueue.TryDequeue(out ViewCommand cmd))
            {
                if (cmd.Kind == ViewCommandKind.Build && cmd.BuildCmd != null)
                {
                    TestRoomSimulation.NotifyViewBuildResult(cmd.BuildCmd.RoomGeneration, false, "views-breaker-tripped");
                }
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void UpdateTimeScaleSafety()
        {
            RoomHudSnapshot hud = TestRoomSimulation.GetHudSnapshot();
            bool insideActive = TestRoomMod.IsEnabled &&
                                !Breaker.IsTripped &&
                                hud != null &&
                                hud.Lifecycle == RoomLifecycleState.Active;

            float current = Time.timeScale;
            float desired = TimeScalePolicy.ComputeNextScale(
                insideActive,
                TestRoomMod.Config.EnableExperimentalSlowMo,
                TestRoomSimulation.CurrentSlowMoPresetIndex,
                current,
                out bool shouldWrite,
                out string conflictReason);

            if (!string.IsNullOrEmpty(conflictReason) &&
                !string.Equals(conflictReason, _lastTimeScaleConflict, StringComparison.Ordinal))
            {
                _lastTimeScaleConflict = conflictReason;
                TestRoomMod.Warn("[timescale] released ownership: " + conflictReason);
            }
            else if (string.IsNullOrEmpty(conflictReason))
            {
                _lastTimeScaleConflict = "";
            }

            if (shouldWrite)
                Time.timeScale = desired;
        }

        private static void ReleaseTimeScaleOwner()
        {
            try
            {
                float current = Time.timeScale;
                float restore = TimeScalePolicy.ReleaseOnTeardown(current, out bool shouldWrite);
                if (shouldWrite)
                    Time.timeScale = restore;
            }
            catch { }
        }

        private static void BuildRoomVisualsAtomic(RoomRenderBuildCommand cmd)
        {
            DestroyRoomVisualsOnMainThread("rebuild", resetActiveGen: false);

            GameObject tempRoot = null;
            var tempResources = new List<UnityObject>();
            var tempSlabs = new List<GameObject>();
            var tempBaseY = new List<float>();
            var tempBeacons = new List<(int MaskBit, GameObject BeaconGo)>();
            GameObject tempElevPlat = null;
            GameObject tempElevRing = null;

            try
            {
                Shader litShader = FindPreferredShader(preferUnlit: false);
                Shader unlitShader = FindPreferredShader(preferUnlit: true);
                if (litShader == null || unlitShader == null)
                    throw new InvalidOperationException("Required Unity shader unavailable (lit=" + (litShader != null) + ", unlit=" + (unlitShader != null) + ")");

                tempRoot = new GameObject("NRFW_TestRoom_VisualRoot_" + cmd.RoomGeneration);
                tempRoot.hideFlags = HideFlags.DontSave;
                UnityObject.DontDestroyOnLoad(tempRoot);
                tempRoot.transform.position = new Vector3(cmd.AnchorX, cmd.AnchorY, cmd.AnchorZ);

                UnityMesh cubeMesh = BuildUnitCubeMesh(tempResources);
                if (cubeMesh == null) throw new InvalidOperationException("Unit cube mesh creation failed.");

                var roleMaterials = BuildRoleMaterials(litShader, tempResources);

                TestRoomLayoutPlan plan = cmd.Plan;
                for (int i = 0; i < plan.Boxes.Length; i++)
                {
                    GeometryBoxSpec b = plan.Boxes[i];
                    var go = new GameObject("Box_" + b.Id);
                    go.transform.parent = tempRoot.transform;
                    go.hideFlags = HideFlags.DontSave;
                    go.transform.localPosition = new Vector3(b.Dx, b.Dy, b.Dz);
                    go.transform.localRotation = new Quaternion(b.QuatX, b.QuatY, b.QuatZ, b.QuatW);
                    go.transform.localScale = new Vector3(b.HalfX * 2f, b.HalfY * 2f, b.HalfZ * 2f);

                    var mf = UguiCanvasHelper.AddComp<MeshFilter>(go) ?? throw new InvalidOperationException("MeshFilter missing on " + b.Id);
                    mf.sharedMesh = cubeMesh;
                    var mr = UguiCanvasHelper.AddComp<MeshRenderer>(go) ?? throw new InvalidOperationException("MeshRenderer missing on " + b.Id);
                    if (!roleMaterials.TryGetValue(b.MaterialRole, out Material mat) || mat == null)
                        throw new InvalidOperationException("Missing material for role " + b.MaterialRole);
                    mr.sharedMaterial = mat;
                }

                BuildRulerGridQuad(tempRoot.transform, plan, unlitShader, tempResources);
                BuildElevatorVisuals(tempRoot.transform, plan.Elevator, cubeMesh, litShader, unlitShader, tempResources, out tempElevRing, out tempElevPlat);
                BuildPressurePlateVisuals(tempRoot.transform, plan.Plates, cubeMesh, litShader, unlitShader ?? litShader, tempResources, tempSlabs, tempBaseY, tempBeacons);

                if (TestRoomMod.Config.EnableAudio)
                {
                    EnsureRoomAudioHost(new Vector3(cmd.AnchorX + plan.Elevator.DockDx, cmd.AnchorY + 1.2f, cmd.AnchorZ + plan.Elevator.DockDz));
                }

                // Commit atomically ONLY after all meshes, shaders, renderers, plates, and audio host succeed.
                _roomRoot = tempRoot;
                _elevatorRingGo = tempElevRing;
                _elevatorPlatformGo = tempElevPlat;
                OwnedResources.AddRange(tempResources);
                PlateSlabObjects.AddRange(tempSlabs);
                PlateBaseY.AddRange(tempBaseY);
                AssistBeacons.AddRange(tempBeacons);

                TestRoomMod.Log("[views] built Test Room visuals atomically gen=" + cmd.RoomGeneration + " boxes=" + plan.Boxes.Length + " plates=" + plan.Plates.Length);
                HealthGuard.MarkBuildCommitted(cmd.RoomGeneration);
                TestRoomSimulation.NotifyViewBuildResult(cmd.RoomGeneration, true, "");
            }
            catch (Exception e)
            {
                TestRoomMod.Error("[views] BuildRoomVisualsAtomic failed gen=" + cmd.RoomGeneration + ": " + e.Message);
                // R3-P2-05: Always tear down partially created audio host & Unity objects on construction error.
                DestroyAudioHost(ref _roomAudioHostGo, ref _roomAudioHost, ref _roomAudioHostId);
                if (tempRoot != null)
                {
                    try { UnityObject.Destroy(tempRoot); } catch { }
                }
                for (int i = 0; i < tempResources.Count; i++)
                {
                    if (tempResources[i] != null)
                    {
                        try { UnityObject.Destroy(tempResources[i]); } catch { }
                    }
                }
                GenGuard.Retire(cmd.RoomGeneration);
                TestRoomSimulation.NotifyViewBuildResult(cmd.RoomGeneration, false, e.GetType().Name + ": " + e.Message);
            }
        }

        private static void BuildRulerGridQuad(Transform parent, TestRoomLayoutPlan plan, Shader unlitShader, List<UnityObject> res)
        {
            Texture2D tex = BuildRulerAndRingsTextureBulk(256, plan.RulerHalfExtentMeters, res);
            UnityMesh quad = BuildHorizontalQuadMesh(plan.RulerHalfExtentMeters, res);

            var mat = new Material(unlitShader);
            res.Add(mat);
            mat.hideFlags = HideFlags.DontSave;
            if (mat.HasProperty("_MainTex")) mat.SetTexture("_MainTex", tex);
            if (mat.HasProperty("_BaseMap")) mat.SetTexture("_BaseMap", tex);
            if (mat.HasProperty("_Color")) mat.SetColor("_Color", new Color(1f, 1f, 1f, 0.72f));
            if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", new Color(1f, 1f, 1f, 0.72f));

            var rulerGo = new GameObject("RulerGridQuad");
            rulerGo.transform.parent = parent;
            rulerGo.hideFlags = HideFlags.DontSave;
            rulerGo.transform.localPosition = new Vector3(plan.RulerCenterDx, plan.RulerCenterDy + 0.028f, plan.RulerCenterDz);
            rulerGo.transform.localRotation = Quaternion.identity;
            rulerGo.transform.localScale = Vector3.one;

            var mf = UguiCanvasHelper.AddComp<MeshFilter>(rulerGo) ?? throw new InvalidOperationException("Ruler MeshFilter failed");
            mf.sharedMesh = quad;
            var mr = UguiCanvasHelper.AddComp<MeshRenderer>(rulerGo) ?? throw new InvalidOperationException("Ruler MeshRenderer failed");
            mr.sharedMaterial = mat;
        }

        private static void BuildElevatorVisuals(
            Transform parent,
            ElevatorLayoutSpec elev,
            UnityMesh cubeMesh,
            Shader litShader,
            Shader unlitShader,
            List<UnityObject> res,
            out GameObject ringGo,
            out GameObject platGo)
        {
            _elevatorDockY = elev.DockDy + 0.05f;
            _elevatorTopOffsetY = elev.TopOffsetY;

            Material ringMat = CreateSolidMaterial(unlitShader ?? litShader, new Color(0.95f, 0.65f, 0.20f, 0.85f), res);
            ringGo = new GameObject("ElevatorDockRing");
            ringGo.transform.parent = parent;
            ringGo.hideFlags = HideFlags.DontSave;
            ringGo.transform.localPosition = new Vector3(elev.DockDx, elev.DockDy + 0.032f, elev.DockDz);
            ringGo.transform.localScale = new Vector3(elev.PlatformHalfX * 2.15f, 0.04f, elev.PlatformHalfZ * 2.15f);
            (UguiCanvasHelper.AddComp<MeshFilter>(ringGo) ?? throw new InvalidOperationException("Ring MeshFilter")).sharedMesh = cubeMesh;
            (UguiCanvasHelper.AddComp<MeshRenderer>(ringGo) ?? throw new InvalidOperationException("Ring MeshRenderer")).sharedMaterial = ringMat;

            Material cageMat = CreateSolidMaterial(litShader, new Color(0.76f, 0.56f, 0.24f, 0.96f), res);
            platGo = new GameObject("CrucibleElevatorPlatform");
            platGo.transform.parent = parent;
            platGo.hideFlags = HideFlags.DontSave;
            platGo.transform.localPosition = new Vector3(elev.DockDx, _elevatorDockY + _elevatorTopOffsetY, elev.DockDz);
            platGo.transform.localScale = new Vector3(elev.PlatformHalfX * 2f, 0.22f, elev.PlatformHalfZ * 2f);
            (UguiCanvasHelper.AddComp<MeshFilter>(platGo) ?? throw new InvalidOperationException("Cage MeshFilter")).sharedMesh = cubeMesh;
            (UguiCanvasHelper.AddComp<MeshRenderer>(platGo) ?? throw new InvalidOperationException("Cage MeshRenderer")).sharedMaterial = cageMat;
        }

        private static void BuildPressurePlateVisuals(
            Transform parent,
            PressurePlateSpec[] plates,
            UnityMesh cubeMesh,
            Shader litShader,
            Shader beaconShader,
            List<UnityObject> res,
            List<GameObject> slabs,
            List<float> baseYList,
            List<(int MaskBit, GameObject BeaconGo)> beacons)
        {
            Material rimMat = CreateSolidMaterial(litShader, new Color(0.20f, 0.22f, 0.26f, 0.98f), res);
            Material returnRimMat = CreateSolidMaterial(litShader, new Color(0.08f, 0.35f, 0.32f, 0.98f), res);
            Material beaconMat = CreateSolidMaterial(beaconShader, new Color(0.98f, 0.85f, 0.28f, 0.92f), res);

            for (int i = 0; i < plates.Length; i++)
            {
                PressurePlateSpec p = plates[i];

                var rim = new GameObject("PlateRim_" + p.Id);
                rim.transform.parent = parent;
                rim.hideFlags = HideFlags.DontSave;
                rim.transform.localPosition = new Vector3(p.Dx, p.Dy + 0.02f, p.Dz);
                rim.transform.localScale = new Vector3(p.HalfX * 2.18f, 0.04f, p.HalfZ * 2.18f);
                (UguiCanvasHelper.AddComp<MeshFilter>(rim) ?? throw new InvalidOperationException("PlateRim MeshFilter")).sharedMesh = cubeMesh;
                (UguiCanvasHelper.AddComp<MeshRenderer>(rim) ?? throw new InvalidOperationException("PlateRim MeshRenderer")).sharedMaterial =
                    p.Action == PressurePlateAction.ReturnToOrigin ? returnRimMat : rimMat;

                Material slabMat = CreateSolidMaterial(litShader, new Color(p.AccentR, p.AccentG, p.AccentB, 0.95f), res);
                var slab = new GameObject("PlateSlab_" + p.Id);
                slab.transform.parent = parent;
                slab.hideFlags = HideFlags.DontSave;
                float baseY = p.Dy + 0.075f;
                slab.transform.localPosition = new Vector3(p.Dx, baseY, p.Dz);
                slab.transform.localScale = new Vector3(p.HalfX * 1.92f, 0.06f, p.HalfZ * 1.92f);
                (UguiCanvasHelper.AddComp<MeshFilter>(slab) ?? throw new InvalidOperationException("PlateSlab MeshFilter")).sharedMesh = cubeMesh;
                (UguiCanvasHelper.AddComp<MeshRenderer>(slab) ?? throw new InvalidOperationException("PlateSlab MeshRenderer")).sharedMaterial = slabMat;

                slabs.Add(slab);
                baseYList.Add(baseY);

                // Persistent active-state beacon pillar beside toggle plates (R2-P2-03).
                int maskBit = p.Action switch
                {
                    PressurePlateAction.ToggleGodMode => 1,
                    PressurePlateAction.ToggleInfiniteFocusStamina => 2,
                    PressurePlateAction.CycleSlowMo => 4,
                    PressurePlateAction.ToggleWaveMode => 8,
                    _ => 0,
                };
                if (maskBit != 0)
                {
                    var beacon = new GameObject("PlateBeacon_" + p.Id);
                    beacon.transform.parent = parent;
                    beacon.hideFlags = HideFlags.DontSave;
                    beacon.transform.localPosition = new Vector3(p.Dx, p.Dy + 0.45f, p.Dz - p.HalfZ - 0.16f);
                    beacon.transform.localScale = new Vector3(0.24f, 0.85f, 0.24f);
                    (UguiCanvasHelper.AddComp<MeshFilter>(beacon) ?? throw new InvalidOperationException("Beacon MeshFilter")).sharedMesh = cubeMesh;
                    (UguiCanvasHelper.AddComp<MeshRenderer>(beacon) ?? throw new InvalidOperationException("Beacon MeshRenderer")).sharedMaterial = beaconMat;
                    beacon.SetActive(false);
                    beacons.Add((maskBit, beacon));
                }
            }
        }

        private static void ApplyLatestRenderUpdate()
        {
            RoomRenderUpdateSnapshot snap = _latestUpdate;
            if (snap == null || _roomRoot == null || snap.RoomGeneration != GenGuard.ActiveGen || GenGuard.ActiveGen == 0)
                return;

            if (_elevatorPlatformGo != null)
            {
                Vector3 lp = _elevatorPlatformGo.transform.localPosition;
                float targetY = _elevatorDockY + Math.Clamp(snap.ElevatorHeight01, 0f, 1f) * _elevatorTopOffsetY;
                _elevatorPlatformGo.transform.localPosition = new Vector3(lp.x, targetY, lp.z);
            }

            if (_elevatorRingGo != null)
            {
                bool active = snap.ElevatorPhase != ElevatorPhase.Idle;
                float pulse = active ? (1.0f + 0.08f * MathF.Sin(Time.unscaledTime * 8f)) : 1.0f;
                Vector3 baseScale = _elevatorRingGo.transform.localScale;
                _elevatorRingGo.transform.localScale = new Vector3(baseScale.x, active ? 0.08f * pulse : 0.03f, baseScale.z);
            }

            for (int i = 0; i < PlateSlabObjects.Count; i++)
            {
                GameObject slab = PlateSlabObjects[i];
                if (slab == null) continue;
                bool depressed = (snap.DepressedPlateMask & (1 << i)) != 0;
                Vector3 lp = slab.transform.localPosition;
                float targetY = PlateBaseY[i] - (depressed ? 0.045f : 0f);
                if (MathF.Abs(lp.y - targetY) > 0.001f)
                    slab.transform.localPosition = new Vector3(lp.x, targetY, lp.z);
            }

            for (int i = 0; i < AssistBeacons.Count; i++)
            {
                var (bit, go) = AssistBeacons[i];
                if (go == null) continue;
                bool active = (snap.ActiveAssistMask & bit) != 0;
                if (go.activeSelf != active)
                    go.SetActive(active);
            }
        }

        private static void DestroyRoomVisualsOnMainThread(string reason, bool resetActiveGen = true)
        {
            _ = reason;
            HealthGuard.MarkRetiredOrReset();
            if (resetActiveGen && GenGuard.ActiveGen > 0)
                GenGuard.Retire(GenGuard.ActiveGen);

            ReleaseTimeScaleOwner();
            DestroyAudioHost(ref _roomAudioHostGo, ref _roomAudioHost, ref _roomAudioHostId);

            _latestUpdate = null;
            _elevatorPlatformGo = null;
            _elevatorRingGo = null;
            PlateSlabObjects.Clear();
            PlateBaseY.Clear();
            AssistBeacons.Clear();

            if (_roomRoot != null)
            {
                try { UnityObject.Destroy(_roomRoot); } catch { }
                _roomRoot = null;
            }

            for (int i = 0; i < OwnedResources.Count; i++)
            {
                if (OwnedResources[i] != null)
                {
                    try { UnityObject.Destroy(OwnedResources[i]); } catch { }
                }
            }
            OwnedResources.Clear();
        }

        private static void EnsureRoomAudioHost(Vector3 worldPos)
        {
            if (_roomAudioHostGo != null && _roomAudioHost != null)
            {
                _roomAudioHostGo.transform.position = worldPos;
                return;
            }

            DestroyAudioHost(ref _roomAudioHostGo, ref _roomAudioHost, ref _roomAudioHostId);
            _roomAudioHostGo = new GameObject("NRFW_TestRoom_RoomSoundHost");
            _roomAudioHostGo.hideFlags = HideFlags.DontSave;
            UnityObject.DontDestroyOnLoad(_roomAudioHostGo);
            _roomAudioHostGo.transform.position = worldPos;

            _roomAudioHost = UguiCanvasHelper.AddComp<SoundHost>(_roomAudioHostGo);
            if (_roomAudioHost != null)
            {
                _roomAudioHost.SyncPosition = true;
                _roomAudioHost.UseSpatialRoomReverb = false;
                _roomAudioHostId = _roomAudioHost.Id != 0UL ? _roomAudioHost.Id : _roomAudioHost.GameObject;
            }
        }

        private static void EnsureUiAudioHost()
        {
            if (_uiAudioHostGo != null && _uiAudioHost != null) return;

            DestroyAudioHost(ref _uiAudioHostGo, ref _uiAudioHost, ref _uiAudioHostId);
            _uiAudioHostGo = new GameObject("NRFW_TestRoom_UiSoundHost");
            _uiAudioHostGo.hideFlags = HideFlags.DontSave;
            UnityObject.DontDestroyOnLoad(_uiAudioHostGo);

            _uiAudioHost = UguiCanvasHelper.AddComp<SoundHost>(_uiAudioHostGo);
            if (_uiAudioHost != null)
            {
                _uiAudioHost.SyncPosition = false;
                _uiAudioHost.UseSpatialRoomReverb = false;
                _uiAudioHostId = _uiAudioHost.Id != 0UL ? _uiAudioHost.Id : _uiAudioHost.GameObject;
            }
        }

        private static void StopRoomAudioOnMainThread()
        {
            if (_roomAudioHostId == 0UL) return;
            try
            {
                if (AkSoundEngine.IsInitialized())
                    AkSoundEngine.StopAll(_roomAudioHostId);
            }
            catch { }
        }

        private static void DispatchRoomAudioCue(uint eventId)
        {
            if (!TestRoomMod.Config.EnableAudio || eventId == 0u) return;
            try
            {
                if (!AkSoundEngine.IsInitialized()) return;
                if (_roomAudioHost == null || !_roomAudioHost.IsActive || _roomAudioHostId == 0UL) return;

                uint playingId = AkSoundEngine.PostEvent(eventId, _roomAudioHostId);
                if (playingId == 0u && UnresolvedAudioEvents.Add(eventId))
                {
                    TestRoomMod.Warn("[audio] unresolved Wwise eventId=" + eventId + " goId=" + _roomAudioHostId);
                }
            }
            catch (Exception e)
            {
                TestRoomMod.Warn("[audio] DispatchRoomAudioCue error: " + e.Message);
            }
        }

        private static void DestroyAudioHost(ref GameObject hostGo, ref SoundHost host, ref ulong hostId)
        {
            if (hostId != 0UL)
            {
                try
                {
                    if (AkSoundEngine.IsInitialized())
                        AkSoundEngine.StopAll(hostId);
                }
                catch { }
                hostId = 0UL;
            }
            host = null;
            if (hostGo != null)
            {
                try { UnityObject.Destroy(hostGo); } catch { }
                hostGo = null;
            }
            UnresolvedAudioEvents.Clear();
        }

        private static void SyncHudOverlay()
        {
            if (_hudFailed) return;

            RoomHudSnapshot snap = TestRoomSimulation.GetHudSnapshot();
            bool shouldShow = TestRoomMod.Config.EnableHud &&
                              snap != null &&
                              snap.Lifecycle != RoomLifecycleState.Idle &&
                              snap.Lifecycle != RoomLifecycleState.SessionDisabled;

            if (!shouldShow)
            {
                if (_hudCanvas != null && _hudCanvas.IsAlive)
                    _hudCanvas.SetVisible(false);
                return;
            }

            try
            {
                EnsureHudCreated();
                if (_hudCanvas == null || !_hudCanvas.IsAlive) return;
                _hudCanvas.SetVisible(true);

                float actualScale = 1.0f;
                try { actualScale = Time.timeScale; } catch { }

                string distStr = snap.NearestEnemyHorizMeters >= 0f
                    ? string.Create(CultureInfo.InvariantCulture, $"{snap.NearestEnemyHorizMeters:0.0}m(Δ{snap.NearestEnemyVertDelta:+0.0;-0.0;0.0}m)")
                    : "--";
                string elevStr = string.Create(CultureInfo.InvariantCulture, $"{snap.ElevationMeters:+0.0;-0.0;0.0}m");
                string slopeStr = string.Create(CultureInfo.InvariantCulture, $"{snap.SlopeDeg:0}°");

                int quietHalfSec = snap.WaveQuietRemainingSec > 0f ? (int)MathF.Ceiling(snap.WaveQuietRemainingSec * 2f) : 0;
                string key = string.Concat(
                    snap.Lifecycle.ToString(), "|", snap.HostId, "|", snap.ZoneName, "|",
                    snap.PresetName, "|", snap.WaveModeName, "|Q", quietHalfSec.ToString(), "|", snap.ElevatorPhase.ToString(), "|",
                    snap.ActiveSpawns.ToString(), "/", snap.CorpseSpawns.ToString(), "/", snap.PendingCleanupCount.ToString(), "|",
                    snap.GodMode ? "G1" : "G0", snap.InfiniteFocusStamina ? "F1" : "F0",
                    actualScale.ToString("0.##"), "|", snap.DockNavValidated ? "DN1" : "DN0", "|",
                    snap.SurvivalModeDetected ? "S1" : "S0", snap.EmergencyExitEnabled ? "E1" : "E0", "|",
                    snap.LayoutScale.ToString("0.##"), "|", snap.CorridorWidthMeters.ToString("0.##"), "|", snap.StealthWallWidthMeters.ToString("0.##"), "|",
                    snap.IsGrounded ? "GR1" : "GR0", "|", snap.NearestPlateLabel, "|",
                    elevStr, "|", slopeStr, "|", distStr, "|", snap.LastEvent);

                if (string.Equals(key, _lastHudKey, StringComparison.Ordinal)) return;
                _lastHudKey = key;

                if (_hudTitleText != null)
                {
                    string navBadge = snap.DockNavValidated ? "<color=#4EE89E>DockNav ✓</color>" : "<color=#FF6B6B>DockNav ✗</color>";
                    string groundBadge = snap.IsGrounded ? "地面" : "腾空";
                    string survBadge = snap.SurvivalModeDetected ? " · <color=#FFA94D>Survival!</color>" : "";
                    _hudTitleText.text = $"<b>游戏测试房</b> · {snap.HostId}(x{snap.LayoutScale:0.##}) · {navBadge}{survBadge} · [{groundBadge}] {snap.ZoneName}";
                }

                if (_hudBodyText != null)
                {
                    string elevLabel = snap.ElevatorPhase switch
                    {
                        ElevatorPhase.Preparing => "蓄能准备",
                        ElevatorPhase.Delivering => "升降梯降落中",
                        ElevatorPhase.Docking => "着陆投放",
                        ElevatorPhase.Cooldown => "升降梯回升",
                        _ => "待机就绪",
                    };
                    string assists = (snap.GodMode ? "[无敌 ON] " : "") +
                                     (snap.InfiniteFocusStamina ? "[无限专注/体力 ON] " : "") +
                                     (MathF.Abs(actualScale - 1.0f) > 0.01f ? $"[实测时间 {actualScale:0.##}x]" : "");
                    if (string.IsNullOrEmpty(assists)) assists = "无辅助增益";
                    string quietInfo = snap.WaveQuietRemainingSec > 0.05f ? $" (静默{snap.WaveQuietRemainingSec:0.0}s)" : "";
                    string plateHint = string.IsNullOrEmpty(snap.NearestPlateLabel) ? "前排: [切换][召唤][波次] 后排: [三角木桩][无敌][专注][慢动作][清场][长按退出]" : $"脚边石板: 【{snap.NearestPlateLabel}】";
                    string exitHint = snap.EmergencyExitEnabled ? " (紧急退出: Ctrl+Shift+Backspace)" : "";

                    _hudBodyText.text =
                        $"预设：{snap.PresetName}  |  波次：{snap.WaveModeName}{quietInfo}  |  活体/尸体/回收：{snap.ActiveSpawns}/{snap.CorpseSpawns}/{snap.PendingCleanupCount} (上限{snap.MaxSpawns})  |  升降梯：{elevLabel}\n" +
                        $"动作遥测：高度 {elevStr} · 坡度 {slopeStr} · 最近活体 {distStr} · 窄巷 {snap.CorridorWidthMeters:0.##}m · 潜行墙 {snap.StealthWallWidthMeters:0.##}m  |  {assists}\n" +
                        $"{plateHint}\n" +
                        $"状态：{snap.LastEvent}{exitHint}";
                }
            }
            catch (Exception e)
            {
                _hudFailed = true;
                DestroyHudOnMainThread();
                TestRoomMod.Error("[hud] disabled uGUI HUD after error: " + e.Message);
            }
        }

        private static void EnsureHudCreated()
        {
            if (_hudCanvas != null && _hudCanvas.IsAlive) return;

            _hudCanvas = UguiCanvasHelper.CreateOverlayCanvas(
                "NRFW_TestRoom_HudCanvas",
                sortingOrder: 28500,
                interactive: false);

            var panel = UguiCanvasHelper.CreatePanel(
                _hudCanvas.RootRect,
                "TestRoomHudPanel",
                new Color(0.06f, 0.08f, 0.12f, 0.86f),
                raycastTarget: false);
            UguiCanvasHelper.AnchorTopLeft(panel.rectTransform, 18f, 18f, 820f, 134f);
            UguiCanvasHelper.AddBorder(panel.rectTransform, new Color(0.92f, 0.68f, 0.25f, 0.85f), 2f);

            _hudTitleText = UguiCanvasHelper.CreateText(
                panel.rectTransform,
                "HudTitle",
                "游戏测试房",
                fontSize: 16,
                color: new Color(0.98f, 0.86f, 0.52f, 1f),
                alignCode: UguiCanvasHelper.AlignUpperLeft,
                wrap: false,
                bold: true);
            UguiCanvasHelper.AnchorTopLeft(_hudTitleText.rectTransform, 12f, 8f, 796f, 24f);

            _hudBodyText = UguiCanvasHelper.CreateText(
                panel.rectTransform,
                "HudBody",
                "",
                fontSize: 13,
                color: new Color(0.92f, 0.95f, 0.98f, 1f),
                alignCode: UguiCanvasHelper.AlignUpperLeft,
                wrap: true,
                bold: false);
            UguiCanvasHelper.AnchorTopLeft(_hudBodyText.rectTransform, 12f, 32f, 796f, 96f);
        }

        private static void DestroyHudOnMainThread()
        {
            try { _hudCanvas?.Destroy(); } catch { }
            _hudCanvas = null;
            _hudTitleText = null;
            _hudBodyText = null;
            _lastHudKey = "";
        }

        private static Dictionary<BoxMaterialRole, Material> BuildRoleMaterials(Shader shader, List<UnityObject> res)
        {
            return new Dictionary<BoxMaterialRole, Material>
            {
                [BoxMaterialRole.PlatformDeck] = CreateSolidMaterial(shader, new Color(0.28f, 0.34f, 0.40f, 0.96f), res),
                [BoxMaterialRole.ClimbLedge] = CreateSolidMaterial(shader, new Color(0.24f, 0.52f, 0.72f, 0.96f), res),
                [BoxMaterialRole.RampGentle] = CreateSolidMaterial(shader, new Color(0.24f, 0.62f, 0.42f, 0.96f), res),
                [BoxMaterialRole.RampSteep] = CreateSolidMaterial(shader, new Color(0.84f, 0.62f, 0.22f, 0.96f), res),
                [BoxMaterialRole.RampLimit] = CreateSolidMaterial(shader, new Color(0.84f, 0.26f, 0.24f, 0.96f), res),
                [BoxMaterialRole.StealthWall] = CreateSolidMaterial(shader, new Color(0.40f, 0.36f, 0.52f, 0.96f), res),
                [BoxMaterialRole.CorridorWall] = CreateSolidMaterial(shader, new Color(0.32f, 0.42f, 0.46f, 0.96f), res),
                [BoxMaterialRole.Pillar] = CreateSolidMaterial(shader, new Color(0.46f, 0.44f, 0.38f, 0.96f), res),
                [BoxMaterialRole.Bridge] = CreateSolidMaterial(shader, new Color(0.58f, 0.42f, 0.22f, 0.98f), res),
                [BoxMaterialRole.ElevatorGantry] = CreateSolidMaterial(shader, new Color(0.62f, 0.46f, 0.20f, 0.98f), res),
                [BoxMaterialRole.TrimFloor] = CreateSolidMaterial(shader, new Color(0.20f, 0.22f, 0.26f, 0.90f), res),
                [BoxMaterialRole.SafetyCatch] = CreateSolidMaterial(shader, new Color(0.14f, 0.36f, 0.38f, 0.75f), res),
            };
        }

        private static Shader FindPreferredShader(bool preferUnlit)
        {
            if (preferUnlit)
            {
                return Shader.Find("Sprites/Default")
                    ?? Shader.Find("Unlit/Texture")
                    ?? Shader.Find("Universal Render Pipeline/Unlit")
                    ?? Shader.Find("Hidden/Internal-Colored")
                    ?? Shader.Find("Universal Render Pipeline/Lit")
                    ?? Shader.Find("Standard");
            }

            return Shader.Find("Universal Render Pipeline/Lit")
                ?? Shader.Find("Standard")
                ?? Shader.Find("Sprites/Default")
                ?? Shader.Find("Hidden/Internal-Colored")
                ?? Shader.Find("Unlit/Color");
        }

        private static Material CreateSolidMaterial(Shader shader, Color color, List<UnityObject> res)
        {
            if (shader == null) throw new InvalidOperationException("Null shader in CreateSolidMaterial.");
            var mat = new Material(shader);
            res.Add(mat);
            mat.hideFlags = HideFlags.DontSave;
            if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", color);
            if (mat.HasProperty("_Color")) mat.SetColor("_Color", color);
            return mat;
        }

        private static UnityMesh BuildUnitCubeMesh(List<UnityObject> res)
        {
            CubeFaceSpec[] faces = TestRoomLayout.UnitCubeFaces;
            var mesh = new UnityMesh();
            res.Add(mesh);
            mesh.name = "NRFWTestRoomUnitCube";
            var verts = new Il2CppStructArray<Vector3>(faces.Length * 4);
            var norms = new Il2CppStructArray<Vector3>(faces.Length * 4);
            var uvs = new Il2CppStructArray<Vector2>(faces.Length * 4);
            var tris = new Il2CppStructArray<int>(faces.Length * 6);

            for (int fi = 0; fi < faces.Length; fi++)
            {
                CubeFaceSpec f = faces[fi];
                int v = fi * 4;
                int t = fi * 6;
                var n = new Vector3(f.Normal.X, f.Normal.Y, f.Normal.Z);
                verts[v + 0] = new Vector3(f.P0.X, f.P0.Y, f.P0.Z);
                verts[v + 1] = new Vector3(f.P1.X, f.P1.Y, f.P1.Z);
                verts[v + 2] = new Vector3(f.P2.X, f.P2.Y, f.P2.Z);
                verts[v + 3] = new Vector3(f.P3.X, f.P3.Y, f.P3.Z);
                norms[v + 0] = n; norms[v + 1] = n; norms[v + 2] = n; norms[v + 3] = n;
                uvs[v + 0] = new Vector2(0, 0); uvs[v + 1] = new Vector2(0, 1); uvs[v + 2] = new Vector2(1, 1); uvs[v + 3] = new Vector2(1, 0);
                tris[t + 0] = v + 0; tris[t + 1] = v + 1; tris[t + 2] = v + 2;
                tris[t + 3] = v + 0; tris[t + 4] = v + 2; tris[t + 5] = v + 3;
            }

            mesh.vertices = verts;
            mesh.normals = norms;
            mesh.uv = uvs;
            mesh.triangles = tris;
            mesh.RecalculateBounds();
            return mesh;
        }

        private static UnityMesh BuildHorizontalQuadMesh(float halfSize, List<UnityObject> res)
        {
            var mesh = new UnityMesh();
            res.Add(mesh);
            mesh.name = "NRFWTestRoomRulerQuad";
            var verts = new Il2CppStructArray<Vector3>(4);
            verts[0] = new Vector3(-halfSize, 0f, -halfSize);
            verts[1] = new Vector3(-halfSize, 0f, halfSize);
            verts[2] = new Vector3(halfSize, 0f, halfSize);
            verts[3] = new Vector3(halfSize, 0f, -halfSize);

            var norms = new Il2CppStructArray<Vector3>(4);
            for (int i = 0; i < 4; i++) norms[i] = Vector3.up;

            var uvs = new Il2CppStructArray<Vector2>(4);
            uvs[0] = new Vector2(0f, 0f);
            uvs[1] = new Vector2(0f, 1f);
            uvs[2] = new Vector2(1f, 1f);
            uvs[3] = new Vector2(1f, 0f);

            var tris = new Il2CppStructArray<int>(6);
            tris[0] = 0; tris[1] = 1; tris[2] = 2;
            tris[3] = 0; tris[4] = 2; tris[5] = 3;

            mesh.vertices = verts;
            mesh.normals = norms;
            mesh.uv = uvs;
            mesh.triangles = tris;
            mesh.RecalculateBounds();
            return mesh;
        }

        // R2-P2-07 & R3-P2-05: Record Texture2D before pixel mutation, populate managed buffer, upload via single SetPixels32 call.
        private static Texture2D BuildRulerAndRingsTextureBulk(int size, float metersPerHalf, List<UnityObject> res)
        {
            var tex = new Texture2D(size, size);
            res.Add(tex);
            tex.hideFlags = HideFlags.DontSave;
            var pixels = new Il2CppStructArray<Color32>(size * size);
            float half = size * 0.5f;
            float clampedMetersPerHalf = MathF.Max(2.0f, metersPerHalf);
            float pxPerMeter = half / clampedMetersPerHalf;

            var cRing = new Color32(242, 199, 77, 184);
            var cMajor = new Color32(89, 217, 242, 140);
            var cMinor = new Color32(191, 209, 230, 56);
            var cClear = new Color32(0, 0, 0, 0);

            for (int y = 0; y < size; y++)
            {
                int rowOffset = y * size;
                for (int x = 0; x < size; x++)
                {
                    float mx = (x + 0.5f - half) / pxPerMeter;
                    float mz = (y + 0.5f - half) / pxPerMeter;
                    float dist = MathF.Sqrt(mx * mx + mz * mz);

                    float gx = MathF.Abs(mx - MathF.Round(mx));
                    float gz = MathF.Abs(mz - MathF.Round(mz));
                    bool majorLine = (MathF.Abs(mx) < 0.05f || MathF.Abs(mz) < 0.05f) ||
                                     (gx < 0.045f && MathF.Abs(MathF.Round(mx) % 5f) < 0.01f) ||
                                     (gz < 0.045f && MathF.Abs(MathF.Round(mz) % 5f) < 0.01f);
                    bool minorLine = gx < 0.03f || gz < 0.03f;

                    bool ring2 = MathF.Abs(dist - 2f) < 0.05f;
                    bool ring4 = MathF.Abs(dist - 4f) < 0.05f;
                    bool ring6 = MathF.Abs(dist - 6f) < 0.055f;

                    pixels[rowOffset + x] = (ring6 || ring4 || ring2) ? cRing
                        : majorLine ? cMajor
                        : minorLine ? cMinor
                        : cClear;
                }
            }

            tex.SetPixels32(pixels);
            tex.Apply();
            return tex;
        }
    }
}
