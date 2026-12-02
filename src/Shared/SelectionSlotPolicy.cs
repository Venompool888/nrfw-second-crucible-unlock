using System;
using System.Collections.Generic;

namespace Nrfw
{
    // T-074. Pure-managed rules for one ArmamentActionSelectionSetNew slot (EnumMap<ArmamentActionType, ActionSelectionData2>).
    // No Unity/IL2CPP dependency, so the offline test suites compile this file alone.
    //
    // Why this exists: Quantum.RuntimeArmamentActionSelection..ctor takes every slot value as an ActionAndOverride[] pointer,
    // reads the 32-bit length at array+0x18 and allocates a result array of that size. A slot that holds anything but a real
    // array (the T-059/T-049 bug stored a boxed object's Il2CppClass*) makes that length garbage: >= 0x80000000 raises
    // OverflowException inside the game's own BuildArmaments and content init aborts; below that the allocator is asked for
    // gigabytes. A null pointer raises NullReferenceException at the same place.
    internal static class SelectionSlotPolicy
    {
        internal const int KeyCount = 16;            // ArmamentActionType: Specials(0) .. BrokenBlockNoStaminas(15)
        internal const int SpecialsKey = 0;
        internal const int MaxSpecials = 4;          // ArmamentActionSelectionSetNew.AdditionalValidation rejects Specials > 4
        internal const int MaxActionsPerKey = 256;   // sanity bound; shipped lists are a handful of actions
        internal const int ArrayLengthOffset = 0x18; // il2cpp_array_length == mov eax,[rcx+0x18]
        internal const int BoxedPayloadOffset = 0x10; // il2cpp_object_unbox == lea rax,[rcx+0x10]
        internal const int ExpectedPayloadSize = 8;  // ActionSelectionData2 { ActionAndOverride[] Actions }

        internal enum RestoreOp { Set, Remove }

        internal readonly record struct SlotState(int Key, bool WasPresent, bool HadValidArray);

        internal static bool IsKey(int key) => key >= 0 && key < KeyCount;

        internal static bool SameMap(IntPtr previous, IntPtr current) => previous != IntPtr.Zero && previous == current;

        internal static int MaxLengthFor(int key) => key == SpecialsKey ? MaxSpecials : MaxActionsPerKey;

        // The proxy-independent ABI the manual set_Item call relies on: an 8-byte struct whose only field sits right
        // after the 0x10-byte object header when boxed.
        internal static bool AbiHolds(bool isValueType, int instanceSize, int actionsFieldOffset) =>
            isValueType && instanceSize - BoxedPayloadOffset == ExpectedPayloadSize && actionsFieldOffset == BoxedPayloadOffset;

        // rawLength is the dword the native constructor reads at array+0x18, zero-extended exactly as the native code does.
        // Returns null when the slot is safe to hand to the game, otherwise the reason.
        internal static string SlotProblem(bool pointerIsNull, bool classMatches, uint rawLength, int expectedLength, int maxLength)
        {
            if (pointerIsNull) return "Actions pointer is null (native ctor would throw NullReferenceException)";
            if (!classMatches) return "Actions is not an ActionAndOverride[] (class mismatch; length dword is garbage)";
            if (rawLength > int.MaxValue)
                return "length 0x" + rawLength.ToString("X8") + " >= 0x80000000 (native ctor would throw OverflowException)";
            if (rawLength > (uint)Math.Max(0, maxLength))
                return "length " + rawLength + " exceeds limit " + maxLength;
            if (expectedLength >= 0 && rawLength != (uint)expectedLength)
                return "length " + rawLength + " != expected " + expectedLength;
            return null;
        }

        // Signed view of the same check: a negative length is the 0x80000000+ case that produced the T-074 OverflowException.
        internal static bool IsPlausible(bool classMatches, int length, int expectedLength, int maxLength) =>
            SlotProblem(false, classMatches, unchecked((uint)length), expectedLength, maxLength) == null;

        // Rollback of a shipped asset: a key that held a real array gets that array back; a key that was absent, or that
        // held something we cannot trust, is removed. Never restores a null Actions pointer.
        internal static List<(int Key, RestoreOp Op)> RestorePlan(IEnumerable<SlotState> vanilla, IEnumerable<int> touchedKeys)
        {
            var byKey = new Dictionary<int, SlotState>();
            if (vanilla != null)
                foreach (var s in vanilla) byKey[s.Key] = s;

            var plan = new List<(int, RestoreOp)>();
            var seen = new HashSet<int>();
            if (touchedKeys == null) return plan;
            foreach (int key in touchedKeys)
            {
                if (!IsKey(key) || !seen.Add(key)) continue;
                bool restore = byKey.TryGetValue(key, out var state) && state.WasPresent && state.HadValidArray;
                plan.Add((key, restore ? RestoreOp.Set : RestoreOp.Remove));
            }
            return plan;
        }
    }
}
