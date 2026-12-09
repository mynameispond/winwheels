namespace MouseWheels;

internal sealed class ShortcutRecordingState(IEnumerable<Keys>? initiallyDown = null)
{
    private readonly HashSet<Keys> passedKeysDown = initiallyDown == null ? [] : new(initiallyDown);
    private readonly Dictionary<(uint ScanCode, bool Extended, Keys Fallback), Keys> capturedKeysDown = [];
    private readonly List<Shortcut> chords = [];

    internal IReadOnlyList<Shortcut> Chords => chords;
    internal bool IsRecording { get; private set; } = true;
    internal bool IsCanceled { get; private set; }
    internal bool HasCapturedKeysDown => capturedKeysDown.Count != 0;

    internal void Stop() => IsRecording = false;

    internal bool HandleKey(Keys key, bool isDown, uint scanCode = 0, bool extended = false)
    {
        // Distinguish physical keys such as Enter and numeric keypad Enter.
        var physicalKey = (scanCode, extended, scanCode == 0 ? key : Keys.None);
        if (!isDown)
        {
            passedKeysDown.Remove(key);
            return capturedKeysDown.Remove(physicalKey);
        }
        if (capturedKeysDown.ContainsKey(physicalKey)) { return true; }
        if (!IsRecording || passedKeysDown.Contains(key)) { return false; }

        capturedKeysDown.Add(physicalKey, key);
        if (ModifierForKey(key) != ShortcutModifiers.None) { return true; }

        ShortcutModifiers modifiers = ShortcutModifiers.None;
        foreach (Keys heldKey in passedKeysDown) { modifiers |= ModifierForKey(heldKey); }
        foreach (Keys heldKey in capturedKeysDown.Values) { modifiers |= ModifierForKey(heldKey); }

        if (key == Keys.Escape && modifiers == ShortcutModifiers.None)
        {
            IsCanceled = true;
            Stop();
        }
        else if (chords.Count < ActionCatalog.MaxKeyChords && ActionCatalog.CanRecordKey(key))
        {
            bool isNumpad = key == Keys.Enter ? extended : !extended && scanCode != 0 && scanCode == Shortcut.NumpadScanCode(key);
            chords.Add(new Shortcut(modifiers, key, IsNumpad: isNumpad));
        }
        return true;
    }

    private static ShortcutModifiers ModifierForKey(Keys key) => key switch
    {
        Keys.ControlKey or Keys.LControlKey or Keys.RControlKey => ShortcutModifiers.Control,
        Keys.Menu or Keys.LMenu or Keys.RMenu => ShortcutModifiers.Alt,
        Keys.ShiftKey or Keys.LShiftKey or Keys.RShiftKey => ShortcutModifiers.Shift,
        Keys.LWin or Keys.RWin => ShortcutModifiers.Windows,
        _ => ShortcutModifiers.None,
    };
}
