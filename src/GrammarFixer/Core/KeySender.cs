using System.Runtime.InteropServices;

namespace GrammarFixer.Core;

/// <summary>Sends Ctrl+key to the focused app as one uninterrupted batch.</summary>
internal static class KeySender
{
    private const ushort VK_SHIFT = 0x10, VK_CONTROL = 0x11, VK_MENU = 0x12;
    private const uint INPUT_KEYBOARD = 1, KEYEVENTF_KEYUP = 2;

    [StructLayout(LayoutKind.Sequential)]
    private struct KEYBDINPUT { public ushort wVk; public ushort wScan; public uint dwFlags; public uint time; public IntPtr dwExtraInfo; }

    [StructLayout(LayoutKind.Sequential)]
    private struct MOUSEINPUT { public int dx; public int dy; public uint mouseData; public uint dwFlags; public uint time; public IntPtr dwExtraInfo; }

    [StructLayout(LayoutKind.Explicit)]
    private struct INPUTUNION { [FieldOffset(0)] public MOUSEINPUT mi; [FieldOffset(0)] public KEYBDINPUT ki; }

    [StructLayout(LayoutKind.Sequential)]
    private struct INPUT { public uint type; public INPUTUNION u; }

    [DllImport("user32.dll", SetLastError = true)] private static extern uint SendInput(uint count, INPUT[] inputs, int size);
    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int vk);

    private static bool IsDown(int vk) => (GetAsyncKeyState(vk) & 0x8000) != 0;

    /// <summary>
    /// Waits until Ctrl/Alt/Shift are up, so a held hotkey does not turn Ctrl+C into Ctrl+Alt+C.
    /// Returns at once when nothing is held (the usual case for a click on the widget).
    /// </summary>
    public static void WaitForModifiersReleased(int maxMs = 600)
    {
        var limit = Environment.TickCount64 + maxMs;
        while ((IsDown(VK_CONTROL) || IsDown(VK_MENU) || IsDown(VK_SHIFT)) && Environment.TickCount64 < limit)
            Thread.Sleep(5);
    }

    public static bool SendCtrl(char key)
    {
        WaitForModifiersReleased();
        ushort vk = char.ToUpperInvariant(key);
        INPUT[] inputs = [Key(VK_CONTROL, false), Key(vk, false), Key(vk, true), Key(VK_CONTROL, true)];
        return SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<INPUT>()) == inputs.Length;
    }

    private static INPUT Key(ushort vk, bool up) => new()
    {
        type = INPUT_KEYBOARD,
        u = new INPUTUNION { ki = new KEYBDINPUT { wVk = vk, dwFlags = up ? KEYEVENTF_KEYUP : 0 } }
    };
}
