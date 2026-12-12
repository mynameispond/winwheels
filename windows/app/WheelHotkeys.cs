using System.ComponentModel;
using System.Runtime.InteropServices;

namespace MouseWheels;

internal sealed class WheelHotkeys : NativeWindow, IDisposable
{
    private const int HotkeyMessage = 0x0312;
    private const uint NoRepeat = 0x4000;
    private readonly Func<Guid, Shortcut, bool> open;
    private readonly Action<Shortcut> release;
    private readonly KeyboardCallback callback;
    private readonly Dictionary<Shortcut, int> ids = [];
    private Dictionary<int, WheelHotkey> registered = [];
    private ActiveHotkey? active;
    private readonly HashSet<Keys> releasedBeforeSuspension = new();
    private nint hook;
    private int nextId;

    internal WheelHotkeys(Func<Guid, Shortcut, bool> open, Action<Shortcut> release)
    {
        this.open = open;
        this.release = release;
        callback = HandleKeyboard;
        CreateHandle(new CreateParams { Parent = new nint(-3) });
    }

    internal string? Apply(IEnumerable<WheelHotkey> hotkeys, Action? save = null, Func<WheelHotkey, bool>? allowConflict = null)
    {
        WheelHotkey[] requested = hotkeys.ToArray();
        var next = new Dictionary<int, WheelHotkey>();
        var added = new List<Shortcut>();
        var conflicts = new List<string>();
        try
        {
            if (requested.Length > 0 && hook == 0)
            {
                hook = SetWindowsHookEx(13, callback, GetModuleHandle(null), 0);
                if (hook == 0)
                {
                    throw new InvalidDataException("Could not monitor keyboard hotkey release.", new Win32Exception());
                }
            }
            foreach (WheelHotkey binding in requested)
            {
                Shortcut chord = binding.Chord;
                if (ids.TryGetValue(chord, out int id))
                {
                    next.Add(id, binding);
                    continue;
                }
                if (ids.Count == 0xBFFF) { throw new InvalidDataException("Windows has no more wheel shortcut IDs available."); }
                id = NextId(next);
                if (!RegisterHotKey(Handle, id, NativeModifiers(chord.Modifiers) | NoRepeat, (uint)chord.Key))
                {
                    string message = $"{binding.Name}: Windows could not reserve {ActionCatalog.FormatKeys([chord])}. It may be in use or reserved.";
                    if (allowConflict?.Invoke(binding) != true) { throw new InvalidDataException(message); }
                    conflicts.Add(message);
                    continue;
                }
                ids.Add(chord, id);
                added.Add(chord);
                next.Add(id, binding);
            }
            save?.Invoke();
        }
        catch
        {
            foreach (Shortcut chord in added) { Unregister(chord); }
            StopHookIfUnused();
            throw;
        }

        foreach (var obsolete in ids.Where(entry => !next.ContainsKey(entry.Value)).ToArray()) { Unregister(obsolete.Key); }
        registered = next;
        if (active is { } current && !ids.ContainsKey(current.Chord)) { Cancel(); }
        StopHookIfUnused();
        return conflicts.Count == 0 ? null : conflicts.Count == 1 ? conflicts[0]
            : $"{conflicts[0]} {conflicts.Count - 1} more shortcuts are unavailable. See the Wheels settings.";
    }

    internal void Cancel() => active = null;

    internal string? FindCommandConflict(MouseAction action)
    {
        if (ids.Count == 0) { return null; }
        foreach (Shortcut shortcut in ActionCatalog.KeysFor(action))
        {
            if (ids.TryGetValue(shortcut with { IsNumpad = false }, out int id))
            {
                WheelHotkey binding = registered[id];
                return $"{ActionCatalog.LabelFor(action)} uses {ActionCatalog.FormatKeys([binding.Chord])}, which is reserved to open {binding.Name}. Choose a different wheel hotkey.";
            }
        }
        return null;
    }

    protected override void WndProc(ref Message message)
    {
        if (message.Msg == HotkeyMessage && active == null && registered.TryGetValue((int)message.WParam, out WheelHotkey binding))
        {
            ActiveHotkey? started = ActiveHotkey.Start(binding.Chord, IsKeyDown);
            if (started != null && open(binding.WheelId, binding.Chord)) { active = started; }
            return;
        }
        base.WndProc(ref message);
    }

    private nint HandleKeyboard(int code, nint message, nint data)
    {
        if (code == 0)
        {
            var input = Marshal.PtrToStructure<KeyEvent>(data);
            var key = (Keys)input.Key;
            bool up = (int)message is 0x0101 or 0x0105;
            if (input.ExtraInfo == ShortcutKeyboard.SuspensionTag)
            {
                // The hook sees the state just before this event. A physical key-up may
                // have arrived between building the shortcut and processing SendInput.
                if (up)
                {
                    if (IsKeyDown(key)) { releasedBeforeSuspension.Remove(key); }
                    else { releasedBeforeSuspension.Add(key); }
                }
                else if (releasedBeforeSuspension.Remove(key)) { return 1; }
            }
            else if (up && active is { } current && current.Releases(key))
            {
                active = null;
                release(current.Chord);
            }
        }
        return CallNextHookEx(0, code, message, data);
    }

    private int NextId(Dictionary<int, WheelHotkey> next)
    {
        do { nextId = nextId % 0xBFFF + 1; } while (registered.ContainsKey(nextId) || next.ContainsKey(nextId));
        return nextId;
    }

    private void Unregister(Shortcut chord)
    {
        UnregisterHotKey(Handle, ids[chord]);
        ids.Remove(chord);
    }

    private void StopHookIfUnused()
    {
        if (ids.Count != 0 || hook == 0) { return; }
        UnhookWindowsHookEx(hook);
        hook = 0;
    }

    public void Dispose()
    {
        if (Handle == 0) { return; }
        Apply([]);
        DestroyHandle();
    }

    private static uint NativeModifiers(ShortcutModifiers modifiers)
    {
        uint native = 0;
        if (modifiers.HasFlag(ShortcutModifiers.Alt)) { native |= 1; }
        if (modifiers.HasFlag(ShortcutModifiers.Control)) { native |= 2; }
        if (modifiers.HasFlag(ShortcutModifiers.Shift)) { native |= 4; }
        if (modifiers.HasFlag(ShortcutModifiers.Windows)) { native |= 8; }
        return native;
    }

    private static bool IsKeyDown(Keys key) => GetAsyncKeyState((int)key) < 0;

    [StructLayout(LayoutKind.Sequential)]
    private struct KeyEvent
    {
        public uint Key, ScanCode, Flags, Time;
        public nuint ExtraInfo;
    }

    private delegate nint KeyboardCallback(int code, nint message, nint data);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RegisterHotKey(nint window, int id, uint modifiers, uint key);
    [DllImport("user32.dll")]
    private static extern bool UnregisterHotKey(nint window, int id);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern nint SetWindowsHookEx(int type, KeyboardCallback callback, nint module, uint thread);
    [DllImport("user32.dll")]
    private static extern bool UnhookWindowsHookEx(nint hook);
    [DllImport("user32.dll")]
    private static extern nint CallNextHookEx(nint hook, int code, nint message, nint data);
    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int key);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern nint GetModuleHandle(string? name);
}

internal sealed class ActiveHotkey
{
    private static readonly (ShortcutModifiers Flag, Keys Left, Keys Right)[] ModifierKeys =
    [
        (ShortcutModifiers.Windows, Keys.LWin, Keys.RWin),
        (ShortcutModifiers.Alt, Keys.LMenu, Keys.RMenu),
        (ShortcutModifiers.Control, Keys.LControlKey, Keys.RControlKey),
        (ShortcutModifiers.Shift, Keys.LShiftKey, Keys.RShiftKey),
    ];

    private readonly List<Keys> held;
    internal Shortcut Chord { get; }

    private ActiveHotkey(Shortcut chord, List<Keys> held) => (Chord, this.held) = (chord, held);

    internal static ActiveHotkey? Start(Shortcut chord, Func<Keys, bool> isDown)
    {
        if (!isDown(chord.Key)) { return null; }
        var held = new List<Keys> { chord.Key };
        foreach (var (flag, left, right) in ModifierKeys)
        {
            if (!chord.Modifiers.HasFlag(flag)) { continue; }
            bool leftDown = isDown(left), rightDown = isDown(right);
            if (!leftDown && !rightDown) { return null; }
            if (leftDown) { held.Add(left); }
            if (rightDown) { held.Add(right); }
        }
        return new ActiveHotkey(chord, held);
    }

    internal bool Releases(Keys key) => held.Contains(key);
}
