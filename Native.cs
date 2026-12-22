using System.ComponentModel;
using System.Runtime.InteropServices;

namespace VoiceTyper;

static class Native
{
    [StructLayout(LayoutKind.Explicit, Size = 40)]
    struct Input
    {
        [FieldOffset(0)] public uint Type;
        [FieldOffset(8)] public ushort Vk;
        [FieldOffset(10)] public ushort Scan;
        [FieldOffset(12)] public uint Flags;
    }

    [DllImport("user32.dll", SetLastError = true)] static extern uint SendInput(uint count, Input[] inputs, int size);
    [DllImport("user32.dll")] static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll", SetLastError = true)] public static extern bool RegisterHotKey(IntPtr hwnd, int id, uint modifiers, uint key);
    [DllImport("user32.dll")] public static extern bool UnregisterHotKey(IntPtr hwnd, int id);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] static extern IntPtr GetWindowLongPtr(IntPtr hwnd, int index);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] static extern IntPtr SetWindowLongPtr(IntPtr hwnd, int index, IntPtr value);

    // Never focused, not in Alt+Tab, and clicks go to the window below.
    public static void MakeClickThrough(IntPtr hwnd)
    {
        const int exStyle = -20, noActivate = 0x08000000, toolWindow = 0x80, transparent = 0x20;
        SetWindowLongPtr(hwnd, exStyle, GetWindowLongPtr(hwnd, exStyle) | noActivate | toolWindow | transparent);
    }

    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    // Windows 11 only, older versions ignore it. The colour is 0xBBGGRR.
    public static void SetTitleBarColor(IntPtr hwnd, int color) => DwmSetWindowAttribute(hwnd, 35, ref color, sizeof(int));

    const uint KeyUp = 0x2, Unicode = 0x4;
    static readonly int[] ModifierKeys = [0x10, 0x11, 0x12, 0x5B, 0x5C];

    public static async Task WaitForModifiersReleased()
    {
        while (ModifierKeys.Any(k => (GetAsyncKeyState(k) & 0x8000) != 0)) await Task.Delay(20);
    }

    public static void TypeText(string text)
    {
        var inputs = new Input[text.Length * 2];
        for (var i = 0; i < text.Length; i++)
        {
            inputs[i * 2] = new Input { Type = 1, Scan = text[i], Flags = Unicode };
            inputs[i * 2 + 1] = new Input { Type = 1, Scan = text[i], Flags = Unicode | KeyUp };
        }
        if (SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<Input>()) != inputs.Length)
            throw new Win32Exception(Marshal.GetLastWin32Error());
    }
}
