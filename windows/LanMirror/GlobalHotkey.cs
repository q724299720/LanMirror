using System.ComponentModel;
using System.Runtime.InteropServices;

namespace LanMirror;

public sealed class GlobalHotkey : NativeWindow, IDisposable
{
    public const int MessageId = 0x0312, RegistrationId = 0x4c4d;
    public event Action? Pressed;
    public bool Enabled { get; private set; }

    public GlobalHotkey() => CreateHandle(new CreateParams { Caption = "LanMirrorHotkey", Parent = (nint)(-3) });

    public void Enable(Keys key)
    {
        if (!Valid(key)) throw new ArgumentException("请选择普通按键或 Ctrl/Alt/Shift 组合键，不能使用 Esc、Tab 或系统保留的 F12。");
        Disable();
        var modifiers = 0x4000u;
        if ((key & Keys.Alt) != 0) modifiers |= 1;
        if ((key & Keys.Control) != 0) modifiers |= 2;
        if ((key & Keys.Shift) != 0) modifiers |= 4;
        if (!RegisterHotKey(Handle, RegistrationId, modifiers, (uint)(key & Keys.KeyCode)))
            throw new Win32Exception(Marshal.GetLastWin32Error(), "快捷键注册失败，可能已被其他软件占用，请换一个按键。");
        Enabled = true;
    }

    public void Disable()
    {
        if (Enabled) UnregisterHotKey(Handle, RegistrationId);
        Enabled = false;
    }

    public static bool Valid(Keys key)
    {
        var code = key & Keys.KeyCode;
        return (int)code is >= 8 and <= 254 && code is not (Keys.Escape or Keys.Tab or Keys.F12 or Keys.ShiftKey or Keys.ControlKey or Keys.Menu or Keys.LWin or Keys.RWin) &&
            (key & ~(Keys.KeyCode | Keys.Alt | Keys.Control | Keys.Shift)) == 0;
    }

    public static string Describe(Keys key) => (new KeysConverter().ConvertToString(key) ?? key.ToString()).Replace("Return", "Enter");

    protected override void WndProc(ref Message message)
    {
        if (message.Msg == MessageId && message.WParam == RegistrationId && Enabled) Pressed?.Invoke();
        base.WndProc(ref message);
    }

    public void Dispose() { Disable(); if (Handle != 0) DestroyHandle(); }

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool RegisterHotKey(nint window, int id, uint modifiers, uint key);
    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnregisterHotKey(nint window, int id);
}
