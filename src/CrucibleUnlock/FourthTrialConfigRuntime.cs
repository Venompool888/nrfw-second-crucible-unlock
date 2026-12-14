using System;
using System.IO;
using MelonLoader.Utils;

namespace CrucibleUnlock
{
    internal static class FourthTrialConfigRuntime
    {
        private static readonly object Sync = new object();
        private static string _configPath;
        private static bool _defaultToKeepers;
        private static DateTime _lastWriteUtc;
        private static FourthTrialOpeningConfig _current;
        private static bool _initialized;

        internal static string ConfigPath
        {
            get { lock (Sync) return _configPath; }
        }

        internal static void Initialize(
            string modsBaseDirectory,
            bool defaultToKeepers,
            Action<string> log,
            Action<string> warn)
        {
            lock (Sync)
            {
                _defaultToKeepers = defaultToKeepers;
                _configPath = ResolveConfigPath(modsBaseDirectory);
                EnsureDefaultFileExists(_configPath, defaultToKeepers, log, warn);
                LoadLocked(_configPath, defaultToKeepers, log, warn);
                _initialized = true;
            }
        }

        internal static FourthTrialOpeningConfig GetCurrentOrReload(Action<string> log, Action<string> warn)
        {
            lock (Sync)
            {
                if (!_initialized)
                    return FourthTrialOpeningConfigPolicy.CreateDefault(_defaultToKeepers);

                try
                {
                    if (!string.IsNullOrEmpty(_configPath))
                    {
                        if (File.Exists(_configPath))
                        {
                            DateTime writeUtc = File.GetLastWriteTimeUtc(_configPath);
                            if (writeUtc != _lastWriteUtc)
                            {
                                log?.Invoke("[fourth-config] detected change in " + FourthTrialOpeningConfigPolicy.ConfigFileName + "; reloading");
                                LoadLocked(_configPath, _defaultToKeepers, log, warn);
                            }
                        }
                        else if (_lastWriteUtc != DateTime.MinValue)
                        {
                            log?.Invoke("[fourth-config] config file removed; reverting to default preset");
                            _current = FourthTrialOpeningConfigPolicy.CreateDefault(_defaultToKeepers);
                            _lastWriteUtc = DateTime.MinValue;
                        }
                    }
                }
                catch (Exception ex)
                {
                    warn?.Invoke("[fourth-config] reload check failed; keeping cached config: " + ex.Message);
                }

                return _current ?? FourthTrialOpeningConfigPolicy.CreateDefault(_defaultToKeepers);
            }
        }

        private static string ResolveConfigPath(string modsBaseDirectory)
        {
            try
            {
                string userData = MelonEnvironment.UserDataDirectory;
                if (!string.IsNullOrWhiteSpace(userData))
                    return Path.Combine(userData, FourthTrialOpeningConfigPolicy.ConfigFileName);
            }
            catch (Exception) { }

            string root = !string.IsNullOrWhiteSpace(modsBaseDirectory)
                ? (Path.GetDirectoryName(modsBaseDirectory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)) ?? modsBaseDirectory)
                : AppDomain.CurrentDomain.BaseDirectory;
            return Path.Combine(root, "UserData", FourthTrialOpeningConfigPolicy.ConfigFileName);
        }

        private static void EnsureDefaultFileExists(string path, bool defaultToKeepers, Action<string> log, Action<string> warn)
        {
            try
            {
                if (!File.Exists(path))
                {
                    string dir = Path.GetDirectoryName(path);
                    if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                    File.WriteAllText(path, FourthTrialOpeningConfigPolicy.SerializeDefaultJson(defaultToKeepers));
                    log?.Invoke("[fourth-config] created default config at UserData/" + FourthTrialOpeningConfigPolicy.ConfigFileName +
                        " (preset=" + (defaultToKeepers ? FourthTrialOpeningConfigPolicy.DefaultExcavationPreset : "broken_vow") +
                        ", schema_version=" + FourthTrialOpeningConfigPolicy.CurrentSchemaVersion + ")");
                    return;
                }

                if (defaultToKeepers)
                {
                    string existingJson = File.ReadAllText(path);
                    if (FourthTrialOpeningConfigPolicy.IsUntouchedLegacyKeepersDefaultJson(existingJson))
                    {
                        File.WriteAllText(path, FourthTrialOpeningConfigPolicy.SerializeDefaultJson(defaultToKeepers));
                        log?.Invoke("[fourth-config] migrated untouched legacy v1 default config to UserData/" +
                            FourthTrialOpeningConfigPolicy.ConfigFileName +
                            " (preset=" + FourthTrialOpeningConfigPolicy.DefaultExcavationPreset +
                            ", schema_version=" + FourthTrialOpeningConfigPolicy.CurrentSchemaVersion + ")");
                    }
                }
            }
            catch (Exception ex)
            {
                warn?.Invoke("[fourth-config] could not create default config file (" + ex.GetType().Name + ": " + ex.Message + "); using in-memory default");
            }
        }

        private static void LoadLocked(string path, bool defaultToKeepers, Action<string> log, Action<string> warn)
        {
            try
            {
                if (!File.Exists(path))
                {
                    _current = FourthTrialOpeningConfigPolicy.CreateDefault(defaultToKeepers);
                    _lastWriteUtc = DateTime.MinValue;
                    return;
                }
                _lastWriteUtc = File.GetLastWriteTimeUtc(path);
                string json = File.ReadAllText(path);
                _current = FourthTrialOpeningConfigPolicy.ParseJson(json, defaultToKeepers, out string parseWarning);
                if (!string.IsNullOrEmpty(parseWarning))
                    warn?.Invoke("[fourth-config] " + parseWarning);
                log?.Invoke("[fourth-config] loaded UserData/" + FourthTrialOpeningConfigPolicy.ConfigFileName +
                    ": enabled=" + _current.Enabled +
                    "; preset=" + _current.Preset +
                    "; includeBrokenVow=" + _current.IncludeBrokenVow +
                    "; members=" + (_current.Members?.Count ?? 0));
            }
            catch (Exception ex)
            {
                warn?.Invoke("[fourth-config] read failed (" + ex.GetType().Name + ": " + ex.Message + "); using default");
                _current = FourthTrialOpeningConfigPolicy.CreateDefault(defaultToKeepers);
            }
        }
    }
}
