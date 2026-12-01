using System;
using System.Collections.Generic;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Il2CppQuantum;

namespace Stealth
{
    // Module C: Expands humanoidRiposteFinisherConfig (1329251254093988863) and
    // bruiserRiposteFinisherConfig (2304334566342820840) from 8 weapon classes to all 29 melee weapon classes.
    public sealed partial class StealthMod
    {
        private static readonly HashSet<long> ExpandedRiposteConfigs = new();
        private static readonly Dictionary<long, (int WeaponClass, long ActionGuid)[]> VanillaRiposteSnapshots = new();
        private static bool _riposteActionsVerified;

        private static void ResetRiposteSession()
        {
            ExpandedRiposteConfigs.Clear();
            _riposteActionsVerified = false;
        }

        private static void ExpandAllRiposteConfigs(Frame f)
        {
            if (!VerifyRiposteActions(f))
            {
                Write("riposte SKIP: one or more shipped Riposte FinisherPairedActionData assets failed to resolve");
                return;
            }
            _riposteActionsVerified = true;

            TryExpandRiposteByGuid(f, StealthPolicy.HumanoidRiposteConfigGuid, isBruiser: false, label: "humanoid");
            TryExpandRiposteByGuid(f, StealthPolicy.BruiserRiposteConfigGuid, isBruiser: true, label: "bruiser");
        }

        private static bool VerifyRiposteActions(Frame f)
        {
            foreach (long actionGuid in StealthPolicy.RequiredRiposteActionGuids)
            {
                var action = Asset<FinisherPairedActionData>(f, actionGuid);
                if (action == null || action.Type != FinisherType.Riposte)
                {
                    Write("riposte action check FAILED guid=" + actionGuid +
                          (action == null ? " (missing)" : " (Type=" + action.Type + ")"));
                    return false;
                }
            }
            Write("riposte verified all " + StealthPolicy.RequiredRiposteActionGuids.Length + " shipped Riposte action assets");
            return true;
        }

        private static void TryExpandRiposteByGuid(Frame f, long configGuid, bool isBruiser, string label)
        {
            var config = Asset<FinisherWeaponConfig>(f, configGuid);
            if (config == null)
            {
                Write("riposte " + label + " FinisherWeaponConfig missing: guid=" + configGuid);
                return;
            }
            ExpandRiposteConfig(config, isBruiser, label, "OnInit");
        }

        private static void BeforeFinisherGetAction(FinisherWeaponConfig __instance, WeaponClass __0)
        {
            if (!_enabled || !_riposteAllMeleeEnabled || !_riposteActionsVerified || __instance == null) return;
            try
            {
                long guid = __instance.Guid.Value;
                if (!StealthPolicy.IsRiposteConfig(guid) || ExpandedRiposteConfigs.Contains(guid)) return;
                bool isBruiser = guid == StealthPolicy.BruiserRiposteConfigGuid;
                ExpandRiposteConfig(__instance, isBruiser, isBruiser ? "bruiser" : "humanoid", "GetAction");
            }
            catch (Exception e) { Error("riposte-lazy-expand", e); }
        }

        private static void ExpandRiposteConfig(FinisherWeaponConfig config, bool isBruiser, string label, string stage)
        {
            long guid = config.Guid.Value;
            if (!ExpandedRiposteConfigs.Add(guid)) return;

            if (!VanillaRiposteSnapshots.TryGetValue(guid, out var existing))
            {
                existing = SnapshotFinisherPairs(config.FinisherPairs);
                VanillaRiposteSnapshots[guid] = existing;
            }

            var expanded = StealthPolicy.BuildExpandedRipostePairs(isBruiser, existing);
            var pairs = new Il2CppReferenceArray<FinisherWeaponConfig.WeaponFinisherPair>(expanded.Length);
            for (int i = 0; i < expanded.Length; ++i)
            {
                pairs[i] = new FinisherWeaponConfig.WeaponFinisherPair
                {
                    Class = (WeaponClass)expanded[i].WeaponClass,
                    PairedAction = new AssetRefFinisherPairedActionData { Id = new AssetGuid { Value = expanded[i].ActionGuid } },
                };
            }

            config.FinisherPairs = pairs;
            var readback = config.FinisherPairs;
            if (readback == null || readback.Length != expanded.Length)
                throw new InvalidOperationException("FinisherPairs readback length mismatch for " + label);

            Write("riposte expanded " + label + " (" + stage + ") guid=" + guid +
                  " pairs " + existing.Length + " -> " + readback.Length);
        }

        private static (int WeaponClass, long ActionGuid)[] SnapshotFinisherPairs(
            Il2CppReferenceArray<FinisherWeaponConfig.WeaponFinisherPair> source)
        {
            if (source == null || source.Length == 0)
                return Array.Empty<(int, long)>();
            var list = new List<(int, long)>(source.Length);
            for (int i = 0; i < source.Length; ++i)
            {
                var p = source[i];
                if (p == null) continue;
                long act = p.PairedAction.Id.Value;
                if (act > 0) list.Add(((int)p.Class, act));
            }
            return list.ToArray();
        }
    }
}
