using System;
using System.Runtime.InteropServices;

namespace ExcavationHub
{
    public sealed partial class ExcavationHubMod
    {
        [DllImport("user32.dll")]
        private static extern short GetAsyncKeyState(int vKey);

        [DllImport("user32.dll")]
        private static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

        private static bool IsGameWindowFocused()
        {
            try
            {
                IntPtr hwnd = GetForegroundWindow();
                if (hwnd == IntPtr.Zero) return false;
                GetWindowThreadProcessId(hwnd, out uint pid);
                return pid == (uint)Environment.ProcessId;
            }
            catch
            {
                return false;
            }
        }

        [StructLayout(LayoutKind.Explicit, Size = 16)]
        private struct PadState { [FieldOffset(4)] internal ushort Buttons; }
        [DllImport("xinput1_4.dll")]
        private static extern uint XInputGetState(uint index, out PadState state);
        private static bool _padHeld;
        private static bool PadCancelPressed()
        {
            bool down = false;
            for (uint i = 0; i < 4 && !down; i++) down = XInputGetState(i, out var state) == 0 && (state.Buttons & 0x2000) != 0;
            bool edge = down && !_padHeld;
            _padHeld = down;
            return edge;
        }

        private static bool IsKeyDown(int vKey) => (GetAsyncKeyState(vKey) & 0x8000) != 0;
    }
}
