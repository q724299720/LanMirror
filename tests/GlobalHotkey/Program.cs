using System.ComponentModel;
using System.Runtime.InteropServices;
using LanMirror;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        ApplicationConfiguration.Initialize();
        using var first = new GlobalHotkey();
        using var second = new GlobalHotkey();
        var key = Keys.Control | Keys.Alt | Keys.Shift | Keys.F9;
        first.Enable(key);
        var conflict = false;
        try { second.Enable(key); } catch (Win32Exception) { conflict = true; }
        Check(conflict, "a globally registered key cannot be claimed by a second receiver");
        var presses = 0;
        first.Pressed += () => presses++;
        PostMessage(first.Handle, GlobalHotkey.MessageId, GlobalHotkey.RegistrationId, 0);
        Application.DoEvents();
        Check(presses == 1, "message-only receiver handles a shortcut without an active application window");
        first.Disable();
        PostMessage(first.Handle, GlobalHotkey.MessageId, GlobalHotkey.RegistrationId, 0);
        Application.DoEvents();
        Check(presses == 1, "disabled shortcut cannot trigger an action");
        second.Enable(key);
        Check(second.Enabled, "disabling a shortcut releases it for another registration");
    }

    private static void Check(bool value, string message) { if (!value) throw new Exception(message); Console.WriteLine("PASS: " + message); }
    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool PostMessage(nint window, int message, nint wParam, nint lParam);
}
