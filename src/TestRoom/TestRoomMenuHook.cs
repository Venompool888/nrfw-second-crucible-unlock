using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using Il2CppMoon.Forsaken;
using Il2CppQuantum;
using UnityEngine;

namespace TestRoom
{
    internal static class TestRoomMenuHook
    {
        private sealed class OriginalPreviewState
        {
            public bool Captured;
            public string LocationText = "";
            public bool MapSnippetWasActive;
            public bool PreviewImageWasActive;
            public bool TopContainerWasActive;
            public bool AvailableContainerWasActive;
            public bool UnavailableContainerWasActive;
            public float CanvasAlpha = 1f;
        }

        private static readonly TestRoomCircuitBreaker Breaker = new("menu", 6);
        private static readonly Dictionary<IntPtr, HashSet<IntPtr>> VirtualInfoPointersPerScreen = new();
        private static readonly Dictionary<IntPtr, FastTravelMenuScreen> TrackedScreens = new();
        private static readonly Dictionary<IntPtr, OriginalPreviewState> SavedPreviewStates = new();
        private static readonly Dictionary<IntPtr, long> InjectedCategoryPerScreen = new();
        private static readonly object RegistryLock = new();
        private static PropertyInfo _mapSnippetProp;

        internal static void ResetSession()
        {
            RemoveVirtualEntriesOnDisable();
            lock (RegistryLock)
            {
                VirtualInfoPointersPerScreen.Clear();
                TrackedScreens.Clear();
                SavedPreviewStates.Clear();
                InjectedCategoryPerScreen.Clear();
            }
            Breaker.Reset();
        }

        internal static void RemoveVirtualEntriesOnDisable()
        {
            List<FastTravelMenuScreen> screens;
            lock (RegistryLock)
            {
                screens = new List<FastTravelMenuScreen>(TrackedScreens.Values);
            }

            foreach (FastTravelMenuScreen screen in screens)
            {
                if (screen == null || screen.Pointer == IntPtr.Zero) continue;
                try
                {
                    RestoreNativePreviewUi(screen);
                    var map = screen.m_fastTravelLocationsMap;
                    bool removedAny = false;
                    if (map != null)
                    {
                        var candidateCats = new HashSet<long>();
                        if (screen.m_currentAreaID != 0L) candidateCats.Add(screen.m_currentAreaID);
                        try
                        {
                            long sacId = screen.SacramentChunk.Id.Value;
                            if (sacId != 0L) candidateCats.Add(sacId);
                        }
                        catch { }

                        var catButtons = screen.m_categoryButtons;
                        if (catButtons != null)
                        {
                            for (int i = 0; i < catButtons.Count; i++)
                            {
                                if (catButtons[i] != null && catButtons[i].CategoryId != 0L)
                                    candidateCats.Add(catButtons[i].CategoryId);
                            }
                        }

                        foreach (long catId in candidateCats)
                        {
                            if (!map.ContainsKey(catId)) continue;
                            var list = map[catId];
                            if (list == null) continue;
                            for (int i = list.Count - 1; i >= 0; i--)
                            {
                                if (ClassifyLocationInfo(screen, list[i]) == WhisperRowKind.Virtual)
                                {
                                    list.RemoveAt(i);
                                    removedAny = true;
                                }
                            }
                        }
                    }

                    if (removedAny && screen.m_currentAreaID != 0L && screen.gameObject != null && screen.gameObject.activeInHierarchy)
                    {
                        screen.SetCategory(screen.m_currentAreaID, false);
                        screen.ForceLayoutRebuild();
                    }
                }
                catch { }
            }
        }

        internal static bool IsTrackedVirtualPointer(IntPtr screenPtr, IntPtr infoPtr)
        {
            if (screenPtr == IntPtr.Zero || infoPtr == IntPtr.Zero) return false;
            lock (RegistryLock)
            {
                return VirtualInfoPointersPerScreen.TryGetValue(screenPtr, out var ptrSet) &&
                       ptrSet != null &&
                       ptrSet.Contains(infoPtr);
            }
        }

        internal static bool HasAnyTrackedVirtualRows()
        {
            lock (RegistryLock)
            {
                if (InjectedCategoryPerScreen.Count > 0) return true;
                foreach (var kv in VirtualInfoPointersPerScreen)
                {
                    if (kv.Value != null && kv.Value.Count > 0)
                        return true;
                }
                return false;
            }
        }

        internal static WhisperRowKind ClassifyLocationInfo(FastTravelMenuScreen screen, FastTravelMenuScreen.FastTravelLocationInfo info)
        {
            IntPtr screenPtr = screen != null ? screen.Pointer : IntPtr.Zero;
            bool screenMayHold = (screenPtr != IntPtr.Zero && ScreenHasVirtualRows(screenPtr)) || HasAnyTrackedVirtualRows();
            bool wrapperPresent = info != null && info.Pointer != IntPtr.Zero;
            bool matchesPtr = wrapperPresent && IsTrackedVirtualPointer(screenPtr, info.Pointer);
            bool idOk = false;
            long pureId = 0L;

            if (wrapperPresent)
            {
                try
                {
                    pureId = info.WhisperID.Value;
                    idOk = true;
                }
                catch
                {
                    idOk = false;
                }
            }

            return MenuVirtualRowPolicy.ClassifyRowIdentity(screenMayHold, wrapperPresent, idOk, pureId, matchesPtr);
        }

        internal static void BeforeSetupWhisperListCallback(
            FastTravelMenuScreen __instance,
            PureId __0,
            Il2CppSystem.Collections.Generic.Dictionary<PureId, bool> __1,
            Il2CppSystem.Collections.Generic.List<AssetRefHouseData> __2)
        {
            _ = __0;
            _ = __1;
            _ = __2;

            // P2-01: Restore preview UI BEFORE clearing saved snapshot on list refresh!
            if (__instance != null && __instance.Pointer != IntPtr.Zero)
            {
                try { RestoreNativePreviewUi(__instance); } catch { }
            }

            lock (RegistryLock)
            {
                PruneDeadScreensLocked();
                if (__instance != null && __instance.Pointer != IntPtr.Zero)
                {
                    VirtualInfoPointersPerScreen.Remove(__instance.Pointer);
                    SavedPreviewStates.Remove(__instance.Pointer);
                    InjectedCategoryPerScreen.Remove(__instance.Pointer);
                    TrackedScreens[__instance.Pointer] = __instance;
                }
            }
        }

        internal static void AfterSetupWhisperListCallback(
            FastTravelMenuScreen __instance,
            PureId __0,
            Il2CppSystem.Collections.Generic.Dictionary<PureId, bool> __1,
            Il2CppSystem.Collections.Generic.List<AssetRefHouseData> __2)
        {
            if (!TestRoomMod.IsEnabled || __instance == null || Breaker.IsTripped) return;

            try
            {
                TrackScreen(__instance);
                long preferredCat = ResolveSingleInjectionCategory(__instance, 0L);
                if (preferredCat != 0L && EnsureVirtualEntryInMap(__instance, preferredCat))
                {
                    var buttons = __instance.m_fastTravelButtons;
                    bool alreadyListed = false;
                    if (buttons != null)
                    {
                        for (int i = 0; i < buttons.Count; i++)
                        {
                            var b = buttons[i];
                            if (b != null && ClassifyLocationInfo(__instance, b.Info) == WhisperRowKind.Virtual)
                            {
                                alreadyListed = true;
                                break;
                            }
                        }
                    }

                    if (!alreadyListed && __instance.m_currentAreaID == preferredCat)
                    {
                        __instance.SetCategory(preferredCat, true);
                        __instance.ForceLayoutRebuild();
                    }
                }
            }
            catch (Exception e)
            {
                if (Breaker.Record(e, TestRoomMod.Error))
                    RemoveVirtualEntriesOnDisable();
            }
        }

        internal static void BeforeSetCategory(FastTravelMenuScreen __instance, long __0, bool __1)
        {
            if (!TestRoomMod.IsEnabled || __instance == null || Breaker.IsTripped) return;

            try
            {
                TrackScreen(__instance);
                long preferredCat = ResolveSingleInjectionCategory(__instance, __0);
                if (preferredCat != 0L && __0 == preferredCat)
                {
                    EnsureVirtualEntryInMap(__instance, preferredCat);
                }
            }
            catch (Exception e)
            {
                if (Breaker.Record(e, TestRoomMod.Error))
                    RemoveVirtualEntriesOnDisable();
            }
        }

        internal static void AfterSetCategory(FastTravelMenuScreen __instance, long __0, bool __1)
        {
            if (__instance == null) return;
            _ = __0;
            _ = __1;

            try
            {
                var buttons = __instance.m_fastTravelButtons;
                if (buttons == null) return;

                for (int i = 0; i < buttons.Count; i++)
                {
                    var entry = buttons[i];
                    var btnComp = entry?.Button;
                    var info = entry?.Info ?? btnComp?.m_info;
                    if (btnComp != null && info != null && ClassifyLocationInfo(__instance, info) == WhisperRowKind.Virtual)
                    {
                        if (btnComp.LocationText != null &&
                            !string.Equals(btnComp.LocationText.text, TestRoomCatalog.MenuEntryDisplayName, StringComparison.Ordinal))
                        {
                            btnComp.LocationText.text = TestRoomCatalog.MenuEntryDisplayName;
                        }
                    }
                }
            }
            catch (Exception e)
            {
                if (!Breaker.IsTripped && Breaker.Record(e, TestRoomMod.Error))
                    RemoveVirtualEntriesOnDisable();
            }
        }

        internal static bool BeforeUpdateWhisperPreview(
            FastTravelMenuScreen __instance,
            FastTravelMenuScreen.FastTravelLocationInfo __0)
        {
            if (__instance == null) return true;

            try
            {
                WhisperRowKind rowKind = ClassifyLocationInfo(__instance, __0);
                if (rowKind == WhisperRowKind.Unknown)
                {
                    TestRoomMod.Warn("[menu] blocking Whisper preview update for Unknown row identity.");
                    return false;
                }
                if (rowKind == WhisperRowKind.Virtual)
                {
                    ApplyVirtualPreviewUi(__instance);
                    return false;
                }

                RestoreNativePreviewUi(__instance);
                return true;
            }
            catch (Exception e)
            {
                if (!Breaker.IsTripped && Breaker.Record(e, TestRoomMod.Error))
                    RemoveVirtualEntriesOnDisable();
                // Fail closed if virtual state is uncertain on this screen.
                return !ScreenHasVirtualRows(__instance.Pointer);
            }
        }

        internal static bool BeforeTeleport(
            FastTravelMenuScreen __instance,
            FastTravelMenuScreen.FastTravelLocationButton __0)
        {
            if (__instance == null) return true;

            FastTravelMenuScreen.FastTravelLocationInfo info = null;
            try
            {
                info = __0?.Info ?? __0?.Button?.m_info;
            }
            catch
            {
                info = null;
            }

            // R6-P1-05: Unresolved/null wrapper on a potentially injected screen classifies as Unknown -> fail closed!
            MenuVirtualRowPolicy.EvaluateTeleportDispatch(ClassifyLocationInfo(__instance, info), out bool blockNative, out bool authorizeEnter);
            if (!blockNative)
                return true;

            if (!authorizeEnter)
            {
                TestRoomMod.Warn("[menu] fail-closed Teleport block for Unknown Whisper row (neither native teleport nor TestRoom entry authorized).");
                TryCloseScreenSafely(__instance);
                return false;
            }

            if (!TestRoomMod.IsEnabled || Breaker.IsTripped)
            {
                TestRoomMod.Warn("[menu] blocked virtual Test Room row because plugin is disabled or tripped.");
                TryCloseScreenSafely(__instance);
                return false;
            }

            TestRoomCoordinator.EnterRequestToken enterToken = default;
            bool tokenDispatched = false;
            try
            {
                if (!Nrfw.ExcavationModeGate.Check(TestRoomMod.Warn))
                {
                    TestRoomMod.Warn("[menu] blocked Test Room entry: ExcavationModeGate not active.");
                    TryCloseScreenSafely(__instance);
                    return false;
                }

                if (!TestRoomSimulation.TryAcquireEnterToken(out enterToken, out string rejectReason))
                {
                    TestRoomMod.Warn("[menu] blocked Test Room entry: " + rejectReason);
                    TryCloseScreenSafely(__instance);
                    return false;
                }

                TestRoomMod.Log("[menu] FastTravel -> 请求进入动作测试房 (" + TestRoomMod.Config.HostChunkId + ")");
                TryPlayUiConfirmCue();
                TryCloseScreenSafely(__instance);
                TestRoomSimulation.RequestEnterTestRoom(enterToken);
                tokenDispatched = true;
            }
            catch (Exception e)
            {
                if (Breaker.Record(e, TestRoomMod.Error))
                    RemoveVirtualEntriesOnDisable();
                TryCloseScreenSafely(__instance);
            }
            finally
            {
                if (!tokenDispatched && enterToken.IsValid)
                    TestRoomSimulation.ReleaseEnterToken(enterToken);
            }

            return false;
        }

        private static bool ScreenHasVirtualRows(IntPtr screenPtr)
        {
            lock (RegistryLock)
            {
                if (screenPtr != IntPtr.Zero &&
                    VirtualInfoPointersPerScreen.TryGetValue(screenPtr, out var set) &&
                    set != null && set.Count > 0)
                    return true;
                return (screenPtr != IntPtr.Zero && InjectedCategoryPerScreen.ContainsKey(screenPtr));
            }
        }

        private static long ResolveSingleInjectionCategory(FastTravelMenuScreen screen, long requestedCategoryId)
        {
            if (screen == null || screen.Pointer == IntPtr.Zero) return 0L;

            lock (RegistryLock)
            {
                if (InjectedCategoryPerScreen.TryGetValue(screen.Pointer, out long lockedCat) && lockedCat != 0L)
                    return lockedCat;
            }

            var map = screen.m_fastTravelLocationsMap;
            var cats = screen.m_categoryButtons;
            if (map == null || cats == null) return 0L;

            long sacId = 0L;
            try { sacId = screen.SacramentChunk.Id.Value; } catch { }

            var buttonIds = new List<long>(cats.Count);
            var mapKeys = new HashSet<long>();
            for (int i = 0; i < cats.Count; i++)
            {
                if (cats[i] == null) continue;
                long cid = cats[i].CategoryId;
                buttonIds.Add(cid);
                if (cid != 0L && map.ContainsKey(cid)) mapKeys.Add(cid);
            }
            if (sacId != 0L && map.ContainsKey(sacId)) mapKeys.Add(sacId);
            if (requestedCategoryId != 0L && map.ContainsKey(requestedCategoryId)) mapKeys.Add(requestedCategoryId);

            return MenuVirtualRowPolicy.ResolveSingleInjectionCategory(sacId, requestedCategoryId, mapKeys, buttonIds);
        }

        private static bool EnsureVirtualEntryInMap(FastTravelMenuScreen screen, long categoryId)
        {
            if (screen == null || categoryId == 0L || !TestRoomMod.IsEnabled || Breaker.IsTripped) return false;
            var map = screen.m_fastTravelLocationsMap;
            if (map == null || !map.ContainsKey(categoryId))
                return false;

            var list = map[categoryId];
            if (list == null) return false;

            for (int i = 0; i < list.Count; i++)
            {
                if (ClassifyLocationInfo(screen, list[i]) == WhisperRowKind.Virtual)
                {
                    lock (RegistryLock)
                    {
                        if (screen.Pointer != IntPtr.Zero)
                        {
                            if (!VirtualInfoPointersPerScreen.TryGetValue(screen.Pointer, out var existingSet))
                            {
                                existingSet = new HashSet<IntPtr>();
                                VirtualInfoPointersPerScreen[screen.Pointer] = existingSet;
                            }
                            if (list[i] != null && list[i].Pointer != IntPtr.Zero)
                                existingSet.Add(list[i].Pointer);
                            InjectedCategoryPerScreen[screen.Pointer] = categoryId;
                        }
                    }
                    return true;
                }
            }

            FastTravelScreenCategoryButton matchingCategoryBtn = null;
            var catButtons = screen.m_categoryButtons;
            if (catButtons != null)
            {
                for (int i = 0; i < catButtons.Count; i++)
                {
                    if (catButtons[i] != null && catButtons[i].CategoryId == categoryId)
                    {
                        matchingCategoryBtn = catButtons[i];
                        break;
                    }
                }
            }

            if (matchingCategoryBtn == null)
                return false;

            var virtualInfo = new FastTravelMenuScreen.FastTravelLocationInfo
            {
                WhisperID = new PureId(TestRoomCatalog.VirtualWhisperPureId),
                WhisperName = TestRoomCatalog.MenuEntryDisplayName,
                IsCurrentWhisper = TestRoomSimulation.IsInsideTestRoom,
                Unverified = false,
                CategoryButton = matchingCategoryBtn,
            };

            list.Add(virtualInfo);
            lock (RegistryLock)
            {
                if (!VirtualInfoPointersPerScreen.TryGetValue(screen.Pointer, out var ptrSet))
                {
                    ptrSet = new HashSet<IntPtr>();
                    VirtualInfoPointersPerScreen[screen.Pointer] = ptrSet;
                }
                ptrSet.Add(virtualInfo.Pointer);
                InjectedCategoryPerScreen[screen.Pointer] = categoryId;
            }

            TestRoomMod.Log("[menu] injected single virtual FastTravel entry '" + TestRoomCatalog.MenuEntryDisplayName + "' under category=" + categoryId);
            return true;
        }

        private static void ApplyVirtualPreviewUi(FastTravelMenuScreen screen)
        {
            CaptureOriginalPreviewUiOnce(screen);

            if (screen.LocationText != null)
                screen.LocationText.text = TestRoomCatalog.MenuPreviewDescription;

            if (screen.PreviewLocationTopContainer != null)
                screen.PreviewLocationTopContainer.SetActive(true);
            if (screen.FastTravelAvailableContainer != null)
                screen.FastTravelAvailableContainer.SetActive(true);
            if (screen.FastTravelUnavailableContainer != null)
                screen.FastTravelUnavailableContainer.SetActive(false);

            if (screen.LocationPreviewCanvasGroup != null)
                screen.LocationPreviewCanvasGroup.alpha = 1f;

            SetMapSnippetActive(screen, false);

            if (screen.WhisperPreviewImage != null && screen.WhisperPreviewImage.gameObject != null)
                screen.WhisperPreviewImage.gameObject.SetActive(false);
        }

        private static void CaptureOriginalPreviewUiOnce(FastTravelMenuScreen screen)
        {
            if (screen == null || screen.Pointer == IntPtr.Zero) return;

            OriginalPreviewState state;
            lock (RegistryLock)
            {
                if (SavedPreviewStates.TryGetValue(screen.Pointer, out state) && state.Captured)
                    return;
                state = new OriginalPreviewState();
                SavedPreviewStates[screen.Pointer] = state;
            }

            state.Captured = true;
            state.LocationText = screen.LocationText != null ? (screen.LocationText.text ?? "") : "";
            GameObject mapSnippetGo = TryGetMapSnippetGameObject(screen);
            state.MapSnippetWasActive = mapSnippetGo != null && mapSnippetGo.activeSelf;
            state.PreviewImageWasActive = screen.WhisperPreviewImage != null && screen.WhisperPreviewImage.gameObject != null && screen.WhisperPreviewImage.gameObject.activeSelf;
            state.TopContainerWasActive = screen.PreviewLocationTopContainer != null && screen.PreviewLocationTopContainer.activeSelf;
            state.AvailableContainerWasActive = screen.FastTravelAvailableContainer != null && screen.FastTravelAvailableContainer.activeSelf;
            state.UnavailableContainerWasActive = screen.FastTravelUnavailableContainer != null && screen.FastTravelUnavailableContainer.activeSelf;
            state.CanvasAlpha = screen.LocationPreviewCanvasGroup != null ? screen.LocationPreviewCanvasGroup.alpha : 1f;
        }

        private static void RestoreNativePreviewUi(FastTravelMenuScreen screen)
        {
            if (screen == null || screen.Pointer == IntPtr.Zero) return;

            OriginalPreviewState state;
            lock (RegistryLock)
            {
                if (!SavedPreviewStates.TryGetValue(screen.Pointer, out state) || !state.Captured)
                    return;
            }

            if (screen.LocationText != null)
                screen.LocationText.text = state.LocationText;
            SetMapSnippetActive(screen, state.MapSnippetWasActive);
            if (screen.WhisperPreviewImage != null && screen.WhisperPreviewImage.gameObject != null)
                screen.WhisperPreviewImage.gameObject.SetActive(state.PreviewImageWasActive);
            if (screen.PreviewLocationTopContainer != null)
                screen.PreviewLocationTopContainer.SetActive(state.TopContainerWasActive);
            if (screen.FastTravelAvailableContainer != null)
                screen.FastTravelAvailableContainer.SetActive(state.AvailableContainerWasActive);
            if (screen.FastTravelUnavailableContainer != null)
                screen.FastTravelUnavailableContainer.SetActive(state.UnavailableContainerWasActive);
            if (screen.LocationPreviewCanvasGroup != null)
                screen.LocationPreviewCanvasGroup.alpha = state.CanvasAlpha;

            lock (RegistryLock)
            {
                SavedPreviewStates.Remove(screen.Pointer);
            }
        }

        private static GameObject TryGetMapSnippetGameObject(FastTravelMenuScreen screen)
        {
            try
            {
                _mapSnippetProp ??= typeof(FastTravelMenuScreen).GetProperty("MapSnippet", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
                object val = _mapSnippetProp?.GetValue(screen);
                return val is Component comp && comp != null ? comp.gameObject : null;
            }
            catch
            {
                return null;
            }
        }

        private static void SetMapSnippetActive(FastTravelMenuScreen screen, bool active)
        {
            GameObject go = TryGetMapSnippetGameObject(screen);
            if (go != null)
                go.SetActive(active);
        }

        private static void TrackScreen(FastTravelMenuScreen screen)
        {
            if (screen == null || screen.Pointer == IntPtr.Zero) return;
            lock (RegistryLock)
            {
                PruneDeadScreensLocked();
                TrackedScreens[screen.Pointer] = screen;
            }
        }

        private static void PruneDeadScreensLocked()
        {
            var dead = new List<IntPtr>();
            foreach (var kv in TrackedScreens)
            {
                if (kv.Value == null || kv.Value.Pointer == IntPtr.Zero)
                    dead.Add(kv.Key);
            }
            for (int i = 0; i < dead.Count; i++)
            {
                TrackedScreens.Remove(dead[i]);
                SavedPreviewStates.Remove(dead[i]);
                InjectedCategoryPerScreen.Remove(dead[i]);
                VirtualInfoPointersPerScreen.Remove(dead[i]);
            }
        }

        private static void TryCloseScreenSafely(FastTravelMenuScreen screen)
        {
            try
            {
                RestoreNativePreviewUi(screen);
                screen.CloseCompletely();
            }
            catch (Exception e)
            {
                TestRoomMod.Warn("[menu] CloseCompletely warning: " + e.GetType().Name + ": " + e.Message);
                try { screen.CloseMenu(); } catch { }
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void TryPlayUiConfirmCue()
        {
            if (!TestRoomMod.Config.EnableAudio) return;
            TestRoomViews.PlayGlobalUiCue(TestRoomCatalog.WwiseWhisperOfferingEventId);
        }
    }
}
