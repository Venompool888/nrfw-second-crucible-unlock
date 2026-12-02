using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.InteropServices;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Il2CppQuantum;

namespace Nrfw
{
    // T-074. The only place allowed to write an ArmamentActionSelectionSetNew slot.
    //
    // The generated proxy EnumMap<TKey,TValue>.set_Item passes a class-typed TValue as IL2CPP.Il2CppObjectBaseToPtr(value),
    // i.e. the BOXED object, with no il2cpp_object_unbox. il2cpp_runtime_invoke wants a pointer to the struct payload, so
    // native set_Item copied the first 8 bytes of the box (its Il2CppClass*) into the slot as ActionSelectionData2.Actions.
    // The game's own RuntimeArmamentActionSelection..ctor then read a garbage array length from that class pointer and
    // world load died with OverflowException (issue #118). Never use the map indexer setter, Add or Fill for this type.
    //
    // This helper calls the native set_Item by hand with args[1] pointing at an 8-byte { Actions } payload, then reads the
    // slot back the way the native constructor will (class at +0, length dword at +0x18).
    internal static unsafe class SelectionMapWriter
    {
        private const string SetItemField = "NativeMethodInfoPtr_set_Item_Public_Virtual_Final_New_set_Void_TKey_TValue_0";

        private static bool _ready;
        private static string _abiError;
        private static IntPtr _setItem;
        private static IntPtr _arrayClass;
        private static string _setItemSource;

        internal sealed class SlotSnapshot
        {
            internal int Key;
            internal bool WasPresent;
            internal bool HadValidArray;
            internal IntPtr OriginalPointer;
            internal Il2CppReferenceArray<ActionAndOverride> Original; // keeps the vanilla array alive for a later restore
        }

        internal static string Describe() =>
            _ready ? "set_Item=" + _setItemSource + " arrayClass=0x" + _arrayClass.ToInt64().ToString("X") : "not ready" + (_abiError != null ? " (" + _abiError + ")" : "");

        private static void EnsureReady(ArmamentActionSelectionSetNew map)
        {
            if (_ready) return;
            if (_abiError != null) throw new InvalidOperationException(_abiError);
            try
            {
                IntPtr valueClass = Il2CppClassPointerStore<ActionSelectionData2>.NativeClassPtr;
                if (valueClass == IntPtr.Zero) throw new InvalidOperationException("ActionSelectionData2 class pointer missing");
                bool isValueType = IL2CPP.il2cpp_class_is_valuetype(valueClass);
                int instanceSize = IL2CPP.il2cpp_class_instance_size(valueClass);
                IntPtr actionsField = IL2CPP.GetIl2CppField(valueClass, "Actions");
                int actionsOffset = actionsField == IntPtr.Zero ? -1 : (int)IL2CPP.il2cpp_field_get_offset(actionsField);
                if (!SelectionSlotPolicy.AbiHolds(isValueType, instanceSize, actionsOffset))
                    throw new InvalidOperationException("ActionSelectionData2 ABI mismatch valueType=" + isValueType +
                        " instanceSize=" + instanceSize + " actionsOffset=" + actionsOffset);

                IntPtr elementClass = Il2CppClassPointerStore<ActionAndOverride>.NativeClassPtr;
                if (elementClass == IntPtr.Zero) throw new InvalidOperationException("ActionAndOverride class pointer missing");
                IntPtr arrayClass = IL2CPP.il2cpp_array_class_get(elementClass, 1);
                if (arrayClass == IntPtr.Zero) throw new InvalidOperationException("ActionAndOverride[] class missing");

                // The MethodInfo the generated proxy itself invokes; resolved from the closed generic base of the map type.
                IntPtr method = IntPtr.Zero;
                string source = null;
                Type closed = typeof(ArmamentActionSelectionSetNew).BaseType;
                Type[] typeArgs = closed != null && closed.IsGenericType ? closed.GetGenericArguments() : Type.EmptyTypes;
                if (typeArgs.Length != 2 || typeArgs[0] != typeof(ArmamentActionType) || typeArgs[1] != typeof(ActionSelectionData2))
                    throw new InvalidOperationException("ArmamentActionSelectionSetNew is not EnumMap<ArmamentActionType, ActionSelectionData2>");
                FieldInfo field = closed.GetField(SetItemField, BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Static);
                if (field != null && field.GetValue(null) is IntPtr fromProxy && fromProxy != IntPtr.Zero)
                {
                    method = fromProxy;
                    source = "proxy-field";
                }
                if (method == IntPtr.Zero)
                {
                    method = IL2CPP.il2cpp_class_get_method_from_name(IL2CPP.il2cpp_object_get_class(map.Pointer), "set_Item", 2);
                    source = "class-lookup";
                }
                if (method == IntPtr.Zero) throw new InvalidOperationException("native EnumMap.set_Item not found");
                string nativeName = Marshal.PtrToStringAnsi(IL2CPP.il2cpp_method_get_name(method));
                uint paramCount = IL2CPP.il2cpp_method_get_param_count(method);
                if (nativeName != "set_Item" || paramCount != 2)
                    throw new InvalidOperationException("native set_Item lookup returned " + nativeName + "/" + paramCount);

                _setItem = method;
                _setItemSource = source;
                _arrayClass = arrayClass;
                _ready = true;
            }
            catch (Exception e)
            {
                _abiError = "selection writer unavailable: " + e.GetType().Name + ": " + e.Message;
                throw new InvalidOperationException(_abiError);
            }
        }

        // Builds the native ActionAndOverride[] and proves it is a real array of the expected length before anyone stores it.
        internal static Il2CppReferenceArray<ActionAndOverride> NewActions(
            ArmamentActionSelectionSetNew map, Il2CppStructArray<AssetRefActionData> refs, int expectedLength, string label)
        {
            if (map == null) throw new InvalidOperationException("SelectionData missing for " + label);
            if (refs == null) throw new InvalidOperationException("action refs missing for " + label);
            EnsureReady(map);
            var actions = ActionAndOverride.New(refs);
            if (actions == null || actions.Pointer == IntPtr.Zero)
                throw new InvalidOperationException("ActionAndOverride.New returned null for " + label);
            string problem = PointerProblem(actions.Pointer, expectedLength, SelectionSlotPolicy.MaxActionsPerKey);
            if (problem != null) throw new InvalidOperationException(label + ": new array rejected: " + problem);
            return actions;
        }

        internal static void Set(ArmamentActionSelectionSetNew map, ArmamentActionType key,
            Il2CppReferenceArray<ActionAndOverride> actions, string label, int expectedLength = -1)
        {
            if (map == null) throw new InvalidOperationException("SelectionData missing for " + label);
            if (actions == null || actions.Pointer == IntPtr.Zero) throw new InvalidOperationException("Actions missing for " + label);
            EnsureReady(map);

            int k = (int)key;
            if (!SelectionSlotPolicy.IsKey(k)) throw new InvalidOperationException(label + ": ArmamentActionType " + k + " out of range");
            int maxLength = SelectionSlotPolicy.MaxLengthFor(k);
            string problem = PointerProblem(actions.Pointer, expectedLength, maxLength);
            if (problem != null) throw new InvalidOperationException(label + ": refusing to write: " + problem);

            IntPtr payload = actions.Pointer;      // the whole 8-byte ActionSelectionData2 payload: { Actions }
            IntPtr* args = stackalloc IntPtr[2];
            args[0] = (IntPtr)(&k);
            args[1] = (IntPtr)(&payload);
            IntPtr exception = IntPtr.Zero;
            IL2CPP.il2cpp_runtime_invoke(_setItem, map.Pointer, (void**)args, ref exception);
            Il2CppException.RaiseExceptionIfNecessary(exception);
            GC.KeepAlive(actions);
            GC.KeepAlive(map);

            if (!map.ContainsKey(key)) throw new InvalidOperationException(label + ": key missing after set_Item");
            IntPtr stored = ReadActionsPointer(map, key);
            if (stored != payload)
                throw new InvalidOperationException(label + ": read-back pointer 0x" + stored.ToInt64().ToString("X") +
                    " != written 0x" + payload.ToInt64().ToString("X"));
            problem = PointerProblem(stored, expectedLength, maxLength);
            if (problem != null) throw new InvalidOperationException(label + ": read-back rejected: " + problem);
        }

        // Raw Actions pointer of a present key. The proxy get path is safe: it returns a boxed copy of the slot.
        internal static IntPtr ReadActionsPointer(ArmamentActionSelectionSetNew map, ArmamentActionType key)
        {
            var boxed = map[key];
            if (boxed == null || boxed.Pointer == IntPtr.Zero) return IntPtr.Zero;
            IntPtr value = Marshal.ReadIntPtr(boxed.Pointer + SelectionSlotPolicy.BoxedPayloadOffset);
            GC.KeepAlive(boxed);
            return value;
        }

        // Applies the native constructor's own view (class, then the length dword) to every present key.
        // Returns the number of present keys; throws naming the first bad key.
        internal static int Validate(ArmamentActionSelectionSetNew map, string label)
        {
            if (map == null) throw new InvalidOperationException("SelectionData missing for " + label);
            EnsureReady(map);
            int present = 0;
            for (int k = 0; k < SelectionSlotPolicy.KeyCount; ++k)
            {
                var key = (ArmamentActionType)k;
                if (!map.ContainsKey(key)) continue;
                ++present;
                string problem = PointerProblem(ReadActionsPointer(map, key), -1, SelectionSlotPolicy.MaxLengthFor(k));
                if (problem != null) throw new InvalidOperationException(label + " key=" + key + "(" + k + "): " + problem);
            }
            return present;
        }

        internal static SlotSnapshot[] Snapshot(ArmamentActionSelectionSetNew map, string label)
        {
            if (map == null) throw new InvalidOperationException("SelectionData missing for " + label);
            EnsureReady(map);
            var result = new SlotSnapshot[SelectionSlotPolicy.KeyCount];
            for (int k = 0; k < SelectionSlotPolicy.KeyCount; ++k)
            {
                var key = (ArmamentActionType)k;
                var slot = new SlotSnapshot { Key = k, WasPresent = map.ContainsKey(key) };
                if (slot.WasPresent)
                {
                    slot.OriginalPointer = ReadActionsPointer(map, key);
                    slot.HadValidArray = PointerProblem(slot.OriginalPointer, -1, SelectionSlotPolicy.MaxLengthFor(k)) == null;
                    if (slot.HadValidArray) slot.Original = new Il2CppReferenceArray<ActionAndOverride>(slot.OriginalPointer);
                }
                result[k] = slot;
            }
            return result;
        }

        // Puts the touched keys of a shipped asset back to their snapshot. Never throws; returns false when the map could
        // not be proven clean afterwards (it is then cleared as a last resort so the game cannot read a bad slot).
        internal static bool Restore(ArmamentActionSelectionSetNew map, SlotSnapshot[] vanilla, IEnumerable<int> touchedKeys,
            string label, Action<string> log)
        {
            if (map == null || vanilla == null) return false;
            bool clean = true;
            var states = new List<SelectionSlotPolicy.SlotState>();
            foreach (var slot in vanilla)
                if (slot != null) states.Add(new SelectionSlotPolicy.SlotState(slot.Key, slot.WasPresent, slot.HadValidArray));

            foreach (var (k, op) in SelectionSlotPolicy.RestorePlan(states, touchedKeys))
            {
                var key = (ArmamentActionType)k;
                try
                {
                    if (op == SelectionSlotPolicy.RestoreOp.Set) Set(map, key, vanilla[k].Original, label + ".restore." + key);
                    else if (map.ContainsKey(key)) map.Remove(key);
                }
                catch (Exception e)
                {
                    clean = false;
                    log?.Invoke("ERROR[selection-guard] " + label + " restore key=" + key + " failed: " + e.GetType().Name + ": " + e.Message);
                    try { if (map.ContainsKey(key)) map.Remove(key); } catch { }
                }
            }

            try
            {
                Validate(map, label + ".restore");
                return clean;
            }
            catch (Exception e)
            {
                log?.Invoke("ERROR[selection-guard] " + label + " still invalid after restore: " + e.Message + " -> clearing the map");
                try { map.Clear(); } catch (Exception clearError) { log?.Invoke("ERROR[selection-guard] " + label + " Clear failed: " + clearError.Message); }
                return false;
            }
        }

        private static string PointerProblem(IntPtr pointer, int expectedLength, int maxLength)
        {
            bool isNull = pointer == IntPtr.Zero;
            // Check the class before trusting +0x18: a non-array there is exactly the corruption this guards against.
            bool classMatches = !isNull && Marshal.ReadIntPtr(pointer) == _arrayClass;
            uint rawLength = classMatches ? unchecked((uint)Marshal.ReadInt32(pointer + SelectionSlotPolicy.ArrayLengthOffset)) : 0u;
            return SelectionSlotPolicy.SlotProblem(isNull, classMatches, rawLength, expectedLength, maxLength);
        }
    }
}
