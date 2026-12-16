using System;

namespace CrucibleUnlock
{
    public partial class ModMain
    {
        private readonly Arsenal.ArsenalMod _arsenal = new();
        private readonly BowgunRepair.Repair _bowgunRepair = new();
        private readonly EchoCombo.EchoComboMod _echoCombo = new();
        private readonly Necromancy.NecromancyMod _necromancy = new();
        private readonly Spectre.SpectreMod _spectre = new();
        private readonly TieShanKao.TieMod _tieShanKao = new();

        private void LogBundledError(string name, string stage, Exception ex)
        {
            LoggerInstance.Error($"[bundled:{name}] {stage} failed: {ex}");
        }

        partial void InitializeBundledModules()
        {
            // Arsenal runs first so PreloadVirtualHookMetadata() completes before any Harmony patch.
            try { _arsenal.OnInitializeMelon(); } catch (Exception ex) { LogBundledError("Arsenal", nameof(OnInitializeMelon), ex); }
            try { _bowgunRepair.OnInitializeMelon(); } catch (Exception ex) { LogBundledError("BowgunRepair", nameof(OnInitializeMelon), ex); }
            try { _echoCombo.OnInitializeMelon(); } catch (Exception ex) { LogBundledError("EchoCombo", nameof(OnInitializeMelon), ex); }
            try { _necromancy.OnInitializeMelon(); } catch (Exception ex) { LogBundledError("Necromancy", nameof(OnInitializeMelon), ex); }
            try { _spectre.OnInitializeMelon(); } catch (Exception ex) { LogBundledError("Spectre", nameof(OnInitializeMelon), ex); }
            try { _tieShanKao.OnInitializeMelon(); } catch (Exception ex) { LogBundledError("TieShanKao", nameof(OnInitializeMelon), ex); }
        }

        partial void LateInitializeBundledModules()
        {
            try { _necromancy.OnLateInitializeMelon(); } catch (Exception ex) { LogBundledError("Necromancy", nameof(OnLateInitializeMelon), ex); }
        }

        partial void UpdateBundledModules()
        {
            try { _arsenal.OnUpdate(); } catch (Exception ex) { LogBundledError("Arsenal", nameof(OnUpdate), ex); }
            try { _echoCombo.OnUpdate(); } catch (Exception ex) { LogBundledError("EchoCombo", nameof(OnUpdate), ex); }
            try { _necromancy.OnUpdate(); } catch (Exception ex) { LogBundledError("Necromancy", nameof(OnUpdate), ex); }
            try { _spectre.OnUpdate(); } catch (Exception ex) { LogBundledError("Spectre", nameof(OnUpdate), ex); }
            try { _tieShanKao.OnUpdate(); } catch (Exception ex) { LogBundledError("TieShanKao", nameof(OnUpdate), ex); }
        }

        partial void LateUpdateBundledModules()
        {
            try { _bowgunRepair.OnLateUpdate(); } catch (Exception ex) { LogBundledError("BowgunRepair", nameof(OnLateUpdate), ex); }
            try { _necromancy.OnLateUpdate(); } catch (Exception ex) { LogBundledError("Necromancy", nameof(OnLateUpdate), ex); }
            try { _tieShanKao.OnLateUpdate(); } catch (Exception ex) { LogBundledError("TieShanKao", nameof(OnLateUpdate), ex); }
        }

        partial void QuitBundledModules()
        {
            try { _arsenal.OnApplicationQuit(); } catch (Exception ex) { LogBundledError("Arsenal", nameof(OnApplicationQuit), ex); }
            try { _spectre.OnApplicationQuit(); } catch (Exception ex) { LogBundledError("Spectre", nameof(OnApplicationQuit), ex); }
        }

        public override void OnGUI()
        {
            try { _tieShanKao.OnGUI(); } catch (Exception ex) { LogBundledError("TieShanKao", nameof(OnGUI), ex); }
        }

        public override void OnSceneWasUnloaded(int buildIndex, string sceneName)
        {
            try { _tieShanKao.OnSceneWasUnloaded(buildIndex, sceneName); } catch (Exception ex) { LogBundledError("TieShanKao", nameof(OnSceneWasUnloaded), ex); }
        }

        public override void OnDeinitializeMelon()
        {
            try { _tieShanKao.OnDeinitializeMelon(); } catch (Exception ex) { LogBundledError("TieShanKao", nameof(OnDeinitializeMelon), ex); }
            try { _spectre.OnDeinitializeMelon(); } catch (Exception ex) { LogBundledError("Spectre", nameof(OnDeinitializeMelon), ex); }
            try { _necromancy.OnDeinitializeMelon(); } catch (Exception ex) { LogBundledError("Necromancy", nameof(OnDeinitializeMelon), ex); }
            try { _echoCombo.OnDeinitializeMelon(); } catch (Exception ex) { LogBundledError("EchoCombo", nameof(OnDeinitializeMelon), ex); }
            try { _bowgunRepair.OnDeinitializeMelon(); } catch (Exception ex) { LogBundledError("BowgunRepair", nameof(OnDeinitializeMelon), ex); }
            try { _arsenal.OnDeinitializeMelon(); } catch (Exception ex) { LogBundledError("Arsenal", nameof(OnDeinitializeMelon), ex); }
        }
    }
}
