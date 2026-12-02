using System;

namespace CrucibleUnlock
{
    public enum KeepersCouncilState
    {
        Idle = 0,
        Active = 1,
        Victory = 2,
    }

    public sealed record KeepersMemberStatus(
        string Role,
        string DisplayName,
        ulong EntityRaw,
        long PureId,
        bool Alive,
        double CurrentHp,
        double MaxHp);

    public sealed class KeepersCouncilSnapshot
    {
        public KeepersCouncilState State { get; init; } = KeepersCouncilState.Idle;
        public ulong CoordinatorRaw { get; init; }
        public int CoordinatorPhase { get; init; }
        public bool ExcavationReady { get; init; }
        public bool IsOffline { get; init; }
        public bool CoordinatorAssetReady { get; init; }
        public string StatusMessage { get; init; } = "待命（按下方按钮召唤守誓者三人议会）";
        public KeepersMemberStatus[] Members { get; init; } = Array.Empty<KeepersMemberStatus>();
    }

    public readonly struct KeepersTriangleFormation
    {
        public float GreatSwordX { get; }
        public float GreatSwordY { get; }
        public float GreatSwordZ { get; }
        public float SwordShield1X { get; }
        public float SwordShield1Y { get; }
        public float SwordShield1Z { get; }
        public float SwordShield2X { get; }
        public float SwordShield2Y { get; }
        public float SwordShield2Z { get; }
        public float ArenaCenterX { get; }
        public float ArenaCenterY { get; }
        public float ArenaCenterZ { get; }

        public KeepersTriangleFormation(
            float greatSwordX, float greatSwordY, float greatSwordZ,
            float swordShield1X, float swordShield1Y, float swordShield1Z,
            float swordShield2X, float swordShield2Y, float swordShield2Z,
            float arenaCenterX, float arenaCenterY, float arenaCenterZ)
        {
            GreatSwordX = greatSwordX;
            GreatSwordY = greatSwordY;
            GreatSwordZ = greatSwordZ;
            SwordShield1X = swordShield1X;
            SwordShield1Y = swordShield1Y;
            SwordShield1Z = swordShield1Z;
            SwordShield2X = swordShield2X;
            SwordShield2Y = swordShield2Y;
            SwordShield2Z = swordShield2Z;
            ArenaCenterX = arenaCenterX;
            ArenaCenterY = arenaCenterY;
            ArenaCenterZ = arenaCenterZ;
        }
    }

    /// <summary>
    /// Pure managed policy, formation math, and ephemeral entity tracker for the live
    /// Keepers 3-Boss Council encounter (BossBattleType=110, AiCoordinatorSystem::UpdateKeepers).
    /// Zero Unity/IL2CPP dependencies so unit tests and audits compile standalone.
    /// </summary>
    public static class KeepersCouncilPolicy
    {
        public const string GreatSwordProfileKey = "keeper_greatsword";
        public const string SwordShieldProfileKey = "keeper_sword_shield_left";

        public const long SwordShield1PureId = KeepersCoordinatorPolicy.DefaultSwordShield1PureId;
        public const long SwordShield2PureId = KeepersCoordinatorPolicy.DefaultSwordShield2PureId;
        public const long GreatSwordPureId = KeepersCoordinatorPolicy.DefaultGreatSwordPureId;

        public const float DefaultSpawnForwardMeters = 7.5f;
        public const float DefaultFlankSpreadMeters = 3.2f;
        public const float DefaultFlankBackMeters = 1.6f;
        public const double DefaultSummonCooldownSeconds = 2.0;

        // Verified against public 22928553 metadata & GameAssembly.dll (HealthComponent unboxed offsets).
        public const int HealthAmountOffset = 0x10;
        public const int HealthMaxAmountOffset = 0x40;

        public static bool ValidateHealthOffsets(int amountOffset, int maxAmountOffset) =>
            amountOffset == HealthAmountOffset && maxAmountOffset == HealthMaxAmountOffset;

        public static bool CanSummon(
            bool featureEnabled,
            bool excavationReady,
            bool isOffline,
            bool enemiesReady,
            bool coordinatorAssetReady,
            double elapsedSinceLastSummonSeconds,
            out string reason)
        {
            if (!featureEnabled)
            {
                reason = "守誓者协同器配置未开启（enable_keepers_coordinator=false）";
                return false;
            }
            if (!excavationReady)
            {
                reason = "挖掘模式自检未就绪，已禁止召唤";
                return false;
            }
            if (!isOffline)
            {
                reason = "联机模式下禁止召唤守誓者三人议会（防同步分歧）";
                return false;
            }
            if (!enemiesReady)
            {
                reason = "守誓者模型/视图尚在加载，请稍候再试";
                return false;
            }
            if (!coordinatorAssetReady)
            {
                reason = "KeepersBossAiCoordinatorData 尚未注册";
                return false;
            }
            if (elapsedSinceLastSummonSeconds < DefaultSummonCooldownSeconds)
            {
                reason = "召唤冷却中，请稍候";
                return false;
            }
            reason = null;
            return true;
        }

        public static KeepersTriangleFormation ComputeTriangleFormation(
            float heroX,
            float heroY,
            float heroZ,
            float forwardX,
            float forwardZ)
        {
            double fx = forwardX;
            double fz = forwardZ;
            double len = Math.Sqrt(fx * fx + fz * fz);
            if (len < 0.001 || double.IsNaN(len) || double.IsInfinity(len))
            {
                fx = 0.0;
                fz = 1.0;
            }
            else
            {
                fx /= len;
                fz /= len;
            }

            // Right vector perpendicular to forward in XZ plane.
            double rx = fz;
            double rz = -fx;

            float gsX = (float)(heroX + fx * (DefaultSpawnForwardMeters + 1.2));
            float gsZ = (float)(heroZ + fz * (DefaultSpawnForwardMeters + 1.2));

            float flankForward = DefaultSpawnForwardMeters - DefaultFlankBackMeters;
            float ss1X = (float)(heroX + fx * flankForward - rx * DefaultFlankSpreadMeters);
            float ss1Z = (float)(heroZ + fz * flankForward - rz * DefaultFlankSpreadMeters);

            float ss2X = (float)(heroX + fx * flankForward + rx * DefaultFlankSpreadMeters);
            float ss2Z = (float)(heroZ + fz * flankForward + rz * DefaultFlankSpreadMeters);

            float centerX = (gsX + ss1X + ss2X) / 3.0f;
            float centerZ = (gsZ + ss1Z + ss2Z) / 3.0f;

            return new KeepersTriangleFormation(
                gsX, heroY, gsZ,
                ss1X, heroY, ss1Z,
                ss2X, heroY, ss2Z,
                centerX, heroY, centerZ);
        }

        public static bool TryResolvePureId(
            ulong entityRaw,
            ulong greatSwordRaw,
            ulong swordShield1Raw,
            ulong swordShield2Raw,
            out long pureId)
        {
            if (entityRaw != 0UL)
            {
                if (entityRaw == greatSwordRaw)
                {
                    pureId = GreatSwordPureId;
                    return true;
                }
                if (entityRaw == swordShield1Raw)
                {
                    pureId = SwordShield1PureId;
                    return true;
                }
                if (entityRaw == swordShield2Raw)
                {
                    pureId = SwordShield2PureId;
                    return true;
                }
            }
            pureId = 0L;
            return false;
        }
    }

    public sealed class KeepersCouncilTracker
    {
        public KeepersCouncilState State { get; private set; } = KeepersCouncilState.Idle;
        public ulong GreatSwordRaw { get; private set; }
        public ulong SwordShield1Raw { get; private set; }
        public ulong SwordShield2Raw { get; private set; }
        public ulong CoordinatorRaw { get; private set; }
        public int CoordinatorPhase { get; private set; }
        public KeepersMemberStatus[] Members { get; private set; } = Array.Empty<KeepersMemberStatus>();

        public bool HasActiveEntities =>
            GreatSwordRaw != 0UL || SwordShield1Raw != 0UL || SwordShield2Raw != 0UL || CoordinatorRaw != 0UL;

        public void Start(ulong greatSwordRaw, ulong swordShield1Raw, ulong swordShield2Raw, ulong coordinatorRaw)
        {
            if (greatSwordRaw == 0UL || swordShield1Raw == 0UL || swordShield2Raw == 0UL)
                throw new ArgumentException("All 3 Keeper entity IDs must be non-zero.");
            if (greatSwordRaw == swordShield1Raw || greatSwordRaw == swordShield2Raw || swordShield1Raw == swordShield2Raw)
                throw new ArgumentException("All 3 Keeper entity IDs must be distinct.");

            GreatSwordRaw = greatSwordRaw;
            SwordShield1Raw = swordShield1Raw;
            SwordShield2Raw = swordShield2Raw;
            CoordinatorRaw = coordinatorRaw;
            CoordinatorPhase = 0;
            State = KeepersCouncilState.Active;

            Members = new[]
            {
                new KeepersMemberStatus("great_sword", "大剑守誓者", greatSwordRaw, KeepersCouncilPolicy.GreatSwordPureId, true, 1, 1),
                new KeepersMemberStatus("sword_shield_1", "左翼剑盾守誓者", swordShield1Raw, KeepersCouncilPolicy.SwordShield1PureId, true, 1, 1),
                new KeepersMemberStatus("sword_shield_2", "右翼剑盾守誓者", swordShield2Raw, KeepersCouncilPolicy.SwordShield2PureId, true, 1, 1),
            };
        }

        public bool IsEphemeralEntity(ulong entityRaw) =>
            entityRaw != 0UL &&
            (entityRaw == GreatSwordRaw || entityRaw == SwordShield1Raw || entityRaw == SwordShield2Raw || entityRaw == CoordinatorRaw);

        public bool Update(
            Func<ulong, (bool Alive, double CurrentHp, double MaxHp)> probeMember,
            int coordinatorPhase)
        {
            if (State != KeepersCouncilState.Active || probeMember == null) return false;
            CoordinatorPhase = coordinatorPhase;

            int aliveCount = 0;
            for (int i = 0; i < Members.Length; ++i)
            {
                var m = Members[i];
                var (alive, cur, max) = probeMember(m.EntityRaw);
                if (alive) ++aliveCount;
                Members[i] = m with
                {
                    Alive = alive,
                    CurrentHp = alive ? cur : 0.0,
                    MaxHp = max > 0 ? max : m.MaxHp,
                };
            }

            if (aliveCount == 0)
            {
                State = KeepersCouncilState.Victory;
                CoordinatorRaw = 0UL;
                return true;
            }
            return false;
        }

        public void Reset()
        {
            State = KeepersCouncilState.Idle;
            GreatSwordRaw = 0UL;
            SwordShield1Raw = 0UL;
            SwordShield2Raw = 0UL;
            CoordinatorRaw = 0UL;
            CoordinatorPhase = 0;
            Members = Array.Empty<KeepersMemberStatus>();
        }
    }
}
