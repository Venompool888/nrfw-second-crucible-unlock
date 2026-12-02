using System;
using System.Collections.Generic;
using System.Threading;
using Il2CppInterop.Runtime;
using Il2CppMoon.Forsaken.RewiredInput;
using MelonLoader;
using Nrfw.Ui;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace ExcavationHub
{
    public sealed partial class ExcavationHubMod
    {
        private static GameObject _fallbackEventSystemGo;
        private static ForsakenStandaloneInputModule _savedForsakenModule;
        private static bool _savedAllowMouse;
        private static bool _mouseOverrideApplied;
        private static void SyncHubCanvasUi()
        {
            if (_hubUiFailed)
            {
                ForceHubClosedAndRestoreInput();
                return;
            }

            bool welcomeEligible = !_hubOpen && IsWelcomeToastEligible();
            if (!_hubOpen && !welcomeEligible && (_hubCanvas == null || !_hubCanvas.IsAlive))
                return;

            EnsureHubCanvasCreated();
            if (_hubCanvas == null || !_hubCanvas.IsAlive)
            {
                TripHubUiCircuitBreaker("EnsureHubCanvasCreated",
                    new InvalidOperationException("Hub uGUI Canvas is unavailable or not alive."));
                return;
            }

            if (_hubModalRoot != null && _hubModalRoot.activeSelf != _hubOpen)
                _hubModalRoot.SetActive(_hubOpen);
            if (_toastModalRoot != null && _toastModalRoot.activeSelf != welcomeEligible)
                _toastModalRoot.SetActive(welcomeEligible);

            if (!_hubOpen)
            {
                if (_mouseOverrideApplied) RestoreEventSystemMouse();
                return;
            }

            EnsureEventSystemMouseEnabled();
            RefreshTopAndBottomChrome();
            RefreshLeftRail();

            // Determine active pane
            if (_activeCategory == HubPolicy.CatOverview)
            {
                ShowPane(_overviewRoot);
                bool needOverview = _builtCategory != HubPolicy.CatOverview || _lastRegistryCount != Registry.Count;
                if (needOverview)
                {
                    _builtCategory = HubPolicy.CatOverview;
                    _lastRegistryCount = Registry.Count;
                    RebuildOverviewContent();
                }
                if (Environment.TickCount64 >= _nextSlowRefreshTick)
                {
                    _nextSlowRefreshTick = Environment.TickCount64 + 1200;
                    RefreshOverviewSummaries();
                }
            }
            else if (_activeCategory == HubPolicy.CatArchaeology)
            {
                ShowPane(_archRoot);
                SyncArchaeologyPane();
            }
            else
            {
                ShowPane(_dockedRoot);
                SyncDockedCategoryPane();
            }
        }

        private static void EnsureHubCanvasCreated()
        {
            if (_hubCanvas != null && _hubCanvas.IsAlive) return;

            try
            {
                _hubCanvas = UguiCanvasHelper.CreateOverlayCanvas(
                    "NRFW_ExcavationHub_Canvas",
                    sortingOrder: 30000,
                    interactive: true);

                BuildHubModal();
                BuildWelcomeToastModal();

                _hubModalRoot.SetActive(false);
                _toastModalRoot.SetActive(false);

                if (!_canvasInitLogged)
                {
                    _canvasInitLogged = true;
                    Write("uGUI ScreenSpaceOverlay Canvas ready (1920x1080 ref, cjk=" + UguiCanvasHelper.HasCjkFont + ")");
                }
            }
            catch
            {
                DestroyHubCanvasUi();
                throw;
            }
        }

        private static Action BindCapturedAction(CapturedNode node) => () =>
        {
            if (Ownership.OwnsInput) ImguiCaptureBridge.QueueButtonClick(node);
        };

        private static GameObject _firstHubButton;
        private static GameObject _previousSelection;
        private static EventSystem _selectionOwner;
        private static bool _savedNavigationEvents;
        private static void SelectFirstHubButton()
        {
            var es = EventSystem.current ?? throw new InvalidOperationException("no Hub EventSystem");
            if (_selectionOwner?.Pointer != es.Pointer)
            {
                RestoreSelection();
                _selectionOwner = es;
                _previousSelection = es.currentSelectedGameObject;
                _savedNavigationEvents = es.sendNavigationEvents;
                if (!_savedNavigationEvents) es.sendNavigationEvents = true;
            }
            es.SetSelectedGameObject(_firstHubButton);
        }

        private static void EnsureEventSystemMouseEnabled()
        {
            {
                EventSystem es = EventSystem.current;
                if (_fallbackEventSystemGo != null && _fallbackEventSystemGo.activeSelf && EventSystem.m_EventSystems.Count > 1)
                {
                    _fallbackEventSystemGo.SetActive(false);
                    es = EventSystem.current;
                }
                if (es == null)
                {
                    if (_fallbackEventSystemGo == null)
                    {
                        _fallbackEventSystemGo = new GameObject("NRFW_Hub_EventSystem");
                        _fallbackEventSystemGo.hideFlags = HideFlags.DontSave;
                        UnityEngine.Object.DontDestroyOnLoad(_fallbackEventSystemGo);
                        UguiCanvasHelper.AddComp<EventSystem>(_fallbackEventSystemGo);
                        UguiCanvasHelper.AddComp<StandaloneInputModule>(_fallbackEventSystemGo);
                    }
                    else if (!_fallbackEventSystemGo.activeSelf)
                    {
                        _fallbackEventSystemGo.SetActive(true);
                    }
                    return;
                }

                if (_fallbackEventSystemGo != null && _fallbackEventSystemGo.activeSelf && es.gameObject.Pointer != _fallbackEventSystemGo.Pointer)
                {
                    _fallbackEventSystemGo.SetActive(false);
                }


                if (Ownership.OwnsInput && (_selectionOwner?.Pointer != es.Pointer || es.currentSelectedGameObject == null)) SelectFirstHubButton();
                BaseInputModule mod = es.currentInputModule;
                ForsakenStandaloneInputModule forsakenMod = mod != null ? mod.TryCast<ForsakenStandaloneInputModule>() : null;
                if (forsakenMod == null)
                    forsakenMod = es.GetComponent(Il2CppType.Of<ForsakenStandaloneInputModule>())?.TryCast<ForsakenStandaloneInputModule>();
                if (_mouseOverrideApplied && forsakenMod != null && _savedForsakenModule?.Pointer == forsakenMod.Pointer) return;
                RestoreModuleMouse();
                if (forsakenMod != null)
                {
                    _savedForsakenModule = forsakenMod;
                    _savedAllowMouse = forsakenMod.allowMouseInput;
                    _mouseOverrideApplied = true;
                    if (!_savedAllowMouse) forsakenMod.allowMouseInput = true;
                }
            }
        }

        private static void RestoreEventSystemMouse()
        {
            RestoreModuleMouse();
            try { if (_fallbackEventSystemGo != null) _fallbackEventSystemGo.SetActive(false); } catch (Exception e) { RecordError("release-event-system", e); }
            RestoreSelection();
        }

        private static void RestoreSelection()
        {
            try { if (_selectionOwner != null && !_savedNavigationEvents) _selectionOwner.sendNavigationEvents = false; }
            catch (Exception e) { RecordError("release-navigation", e); }
            try { if (_selectionOwner != null) _selectionOwner.SetSelectedGameObject(_previousSelection); }
            catch (Exception e) { RecordError("release-selection", e); }
            _selectionOwner = null;
            _previousSelection = null;
        }

        private static void RestoreModuleMouse()
        {
            try
            {
                if (_mouseOverrideApplied && _savedForsakenModule != null)
                {
                    _savedForsakenModule.allowMouseInput = _savedAllowMouse;
                }
            }
            catch (Exception e) { RecordError("release-module", e); }
            _mouseOverrideApplied = false;
            _savedForsakenModule = null;
        }
    }
}
