using Il2Cpp;
using Il2CppMoon;
using Il2CppMoon.Forsaken;
using Il2CppMoon.Wwise.MoonWwiseTypes;

namespace CrucibleUnlock
{
    // PlayBlockerImpactSound and PlayDamageVisualSound both consult this
    // selector. No attack, hit or blocked event is fired by this repair.
    internal sealed class FourthKeeperBlade
    {
        private WwiseWeaponCompanion _host;
        private SwitchReference _original, _installed;

        internal static bool BelongsTo(WwiseWeaponCompanion host, HumanoidEnemyView owner)
        {
            if (host == null) return false;
            var equipped = host.Owner;
            return equipped != null ? equipped.Pointer == owner.Pointer : host.transform.IsChildOf(owner.transform);
        }

        internal void Bind(HumanoidEnemyView owner)
        {
            var weapon = owner.MainWeaponView;
            var host = weapon != null && weapon.WeaponData.Id.Value == KeepersCoordinatorPolicy.SwordShieldWeaponGuid
                ? weapon.AudioCompanion : null;
            if (!BelongsTo(host, owner)) host = null;
            if (_host != null && _host.Pointer == host?.Pointer) return;
            Release();
            if (host == null) return;

            var original = host.WeaponTypeSwitch;
            if (original != null && (!Empty(original.SerializedGuid) || !Empty(original.m_mediaGroupGuid))) return;
            // enemySwordView / EnemyStraightSword. The shield already has its own
            // EnemyBuckler switch, and the damage type is chosen per impact.
            var fresh = new SwitchReference
            {
                SerializedGuid = new SerializableGuid("7b5cef8c-e5c7-422b-8bf1-843c63fd0b9f"),
                m_mediaGroupGuid = new SerializableGuid("8e6175ed-d322-4bc7-8d4e-c8b70792dc55")
            };
            _original = original;
            _installed = fresh;
            _host = host;
            host.WeaponTypeSwitch = fresh;
        }

        private static bool Empty(SerializableGuid guid) => guid.m_data1 == 0 && guid.m_data2 == 0;

        internal void Release()
        {
            var host = _host;
            var installed = _installed;
            var original = _original;
            _host = null;
            _original = _installed = null;
            if (host != null && installed != null && host.WeaponTypeSwitch?.Pointer == installed.Pointer)
                host.WeaponTypeSwitch = original;
        }
    }
}
