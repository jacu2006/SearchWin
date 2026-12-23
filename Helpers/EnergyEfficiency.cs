using System.Runtime.InteropServices;

namespace SearchWin.Helpers;

internal static class EnergyEfficiency
{
    [StructLayout(LayoutKind.Sequential)]
    private struct PowerThrottling
    {
        public uint Version, ControlMask, StateMask;
    }

    [DllImport("kernel32.dll")]
    private static extern bool SetProcessInformation(IntPtr process, int informationClass,
        ref PowerThrottling state, int size);

    // Solo el proceso WPF. Al restaurar, Windows vuelve a decidir la política.
    internal static bool SetEcoQoS(bool enabled)
    {
        if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000)) return false;
        const int processPowerThrottling = 4;
        const uint executionSpeed = 1;
        uint mask = enabled ? executionSpeed : 0;
        var state = new PowerThrottling { Version = 1, ControlMask = mask, StateMask = mask };
        return SetProcessInformation(new IntPtr(-1), processPowerThrottling, ref state, Marshal.SizeOf<PowerThrottling>());
    }
}
