using Avalonia.Input;
using System;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

namespace AlbionDataAvalonia.Hotkeys;

/// <summary>Windows posts the key press to the thread that registered the hotkey, so it has a thread of its own that waits for it.</summary>
internal sealed class WindowsHotkey : SystemHotkey
{
    private const uint NoRepeat = 0x4000;
    private const uint HotkeyMessage = 0x0312;
    private const uint QuitMessage = 0x0012;
    private readonly Thread thread;
    private readonly uint threadId;

    private WindowsHotkey(Thread thread, uint threadId) => (this.thread, this.threadId) = (thread, threadId);

    public static new WindowsHotkey? TryRegister(Hotkey hotkey, Action pressed)
    {
        // Avalonia's Alt, Control and Shift have the values of MOD_ALT, MOD_CONTROL and MOD_SHIFT.
        var modifiers = (uint)(hotkey.Modifiers & (KeyModifiers.Alt | KeyModifiers.Control | KeyModifiers.Shift)) | NoRepeat;
        var key = HotkeyCodes.Windows(hotkey.Key);
        var registered = new TaskCompletionSource<uint>();
        var thread = new Thread(() =>
        {
            if (!RegisterHotKey(0, 1, modifiers, key))
            {
                registered.SetResult(0);
                return;
            }

            registered.SetResult(GetCurrentThreadId());
            while (GetMessage(out var message, 0, 0, 0) > 0)
                if (message.Id == HotkeyMessage) pressed();
            UnregisterHotKey(0, 1);
        })
        { IsBackground = true, Name = "Hotkey" };
        thread.Start();
        return registered.Task.GetAwaiter().GetResult() is > 0 and var id ? new(thread, id) : null;
    }

    // Waits, so the same keys can be registered again right after.
    public override void Dispose()
    {
        PostThreadMessage(threadId, QuitMessage, 0, 0);
        thread.Join(TimeSpan.FromSeconds(1));
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Message
    {
        public nint Window;
        public uint Id;
        public nint WParam, LParam;
        public uint Time;
        public int X, Y;
        public uint Private;
    }

    [DllImport("user32.dll")]
    private static extern bool RegisterHotKey(nint window, int id, uint modifiers, uint key);
    [DllImport("user32.dll")]
    private static extern bool UnregisterHotKey(nint window, int id);
    [DllImport("user32.dll", EntryPoint = "GetMessageW")]
    private static extern int GetMessage(out Message message, nint window, uint first, uint last);
    [DllImport("user32.dll", EntryPoint = "PostThreadMessageW")]
    private static extern bool PostThreadMessage(uint thread, uint message, nint wParam, nint lParam);
    [DllImport("kernel32.dll")]
    private static extern uint GetCurrentThreadId();
}
