using System.Runtime.InteropServices;
using Avalonia.Controls;

namespace LitTS;

internal static class WindowsSnap
{
    private const ushort LeftWindows = 0x5B;
    private const ushort LeftArrow = 0x25;
    private const uint Extended = 1;
    private const uint KeyUp = 2;

    // INPUT includes a union whose largest member is MOUSEINPUT (32 bytes on Windows x64).
    [StructLayout(LayoutKind.Sequential, Size = 32)]
    private struct KeyboardInput
    {
        public ushort Key;
        public ushort Scan;
        public uint Flags;
        public uint Time;
        public nuint ExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Input
    {
        public uint Type;
        public KeyboardInput Keyboard;
    }

    [DllImport("user32.dll")]
    private static extern nint GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int key);

    [DllImport("user32.dll")]
    private static extern uint SendInput(uint count, Input[] inputs, int size);

    private static Input Key(ushort key, uint flags) =>
        new() { Type = 1, Keyboard = new KeyboardInput { Key = key, Flags = flags } };

    public static bool TryLeft(Window window)
    {
        if (!Environment.Is64BitProcess || !window.IsActive ||
            window.TryGetPlatformHandle()?.Handle is not { } handle || handle == 0) return false;

        // Don't combine the shortcut with a modifier the user is holding.
        foreach (int key in new[] { 0x10, 0x11, 0x12, LeftWindows, 0x5C, LeftArrow })
            if (GetAsyncKeyState(key) < 0) return false;

        Input[] shortcut = [Key(LeftWindows, Extended), Key(LeftArrow, Extended),
            Key(LeftArrow, Extended | KeyUp), Key(LeftWindows, Extended | KeyUp)];
        if (GetForegroundWindow() != handle) return false;
        return SendInput((uint)shortcut.Length, shortcut, Marshal.SizeOf<Input>()) == shortcut.Length;
    }
}
