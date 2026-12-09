using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.UI.Dispatching;

namespace MouseWheels;

internal sealed class ShortcutRecorder
{
    private const int LowLevelKeyboard = 13;
    private const uint Extended = 0x01, Injected = 0x10, KeyUp = 0x80;

    private readonly DispatcherQueue dispatcher;
    private readonly Action update;
    private readonly HookProcedure callback;
    private ShortcutRecordingState? state;
    private nint owner, hook;
    private bool updateQueued;

    internal ShortcutRecorder(DispatcherQueue dispatcher, Action update)
    {
        this.dispatcher = dispatcher;
        this.update = update;
        callback = HandleKeyboard;
    }

    internal bool IsRecording => state?.IsRecording == true;
    internal bool HasCapturedKeysDown => state?.HasCapturedKeysDown == true;
    internal bool OwnerIsForeground => owner != 0 && owner == GetForegroundWindow();
    internal IReadOnlyList<Shortcut> Chords => state?.Chords ?? [];

    internal bool TryStart(nint window)
    {
        if (hook != 0 || window == 0 || window != GetForegroundWindow()) { return false; }

        state = new ShortcutRecordingState(KeysAlreadyDown());
        owner = window;
        hook = SetWindowsHookEx(LowLevelKeyboard, callback, GetModuleHandle(null), 0);
        if (hook == 0)
        {
            int error = Marshal.GetLastWin32Error();
            state = null;
            owner = 0;
            throw new Win32Exception(error);
        }
        return true;
    }

    internal void Stop()
    {
        state?.Stop();
        UnhookAfterReleases();
    }

    internal void Interrupt()
    {
        if (hook == 0) { return; }

        UnhookWindowsHookEx(hook);
        hook = 0;
        owner = 0;
        state = null;
    }

    private nint HandleKeyboard(int code, nint message, nint data)
    {
        if (code != 0 || state is not { } recording) { return CallNextHookEx(0, code, message, data); }

        bool wasRecording = recording.IsRecording;
        if (wasRecording && !OwnerIsForeground) { recording.Stop(); }

        int previousCount = recording.Chords.Count;
        var input = Marshal.PtrToStructure<KeyboardEvent>(data);
        bool swallow = false;
        if ((input.Flags & Injected) == 0)
        {
            bool extended = (input.Flags & Extended) != 0;
            Keys key = (Keys)input.Key switch
            {
                Keys.ShiftKey => input.ScanCode == 0x36 ? Keys.RShiftKey : Keys.LShiftKey,
                Keys.ControlKey => extended ? Keys.RControlKey : Keys.LControlKey,
                Keys.Menu => extended ? Keys.RMenu : Keys.LMenu,
                Keys keyCode => keyCode,
            };
            swallow = recording.HandleKey(key, (input.Flags & KeyUp) == 0, input.ScanCode, extended);
        }

        if (wasRecording != recording.IsRecording || previousCount != recording.Chords.Count)
        {
            QueueUpdate();
        }
        UnhookAfterReleases();
        return swallow ? 1 : CallNextHookEx(0, code, message, data);
    }

    private void QueueUpdate()
    {
        if (updateQueued) { return; }
        updateQueued = dispatcher.TryEnqueue(() =>
        {
            updateQueued = false;
            update();
        });
    }

    private void UnhookAfterReleases()
    {
        if (!IsRecording && !HasCapturedKeysDown) { Interrupt(); }
    }

    private static IEnumerable<Keys> KeysAlreadyDown()
    {
        for (int value = (int)Keys.Back; value < byte.MaxValue; value++)
        {
            var key = (Keys)value;
            if (key is Keys.ShiftKey or Keys.ControlKey or Keys.Menu) { continue; }
            if (GetAsyncKeyState(value) < 0) { yield return key; }
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct KeyboardEvent
    {
        public uint Key, ScanCode, Flags, Time;
        public nuint ExtraInfo;
    }

    private delegate nint HookProcedure(int code, nint message, nint data);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern nint SetWindowsHookEx(int type, HookProcedure callback, nint module, uint thread);

    [DllImport("user32.dll")]
    private static extern nint CallNextHookEx(nint hook, int code, nint message, nint data);

    [DllImport("user32.dll")]
    private static extern bool UnhookWindowsHookEx(nint hook);

    [DllImport("user32.dll")]
    private static extern nint GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int key);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern nint GetModuleHandle(string? name);
}
