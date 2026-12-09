namespace MouseWheels;

[Flags]
internal enum ShortcutModifiers { None = 0, Control = 1, Alt = 2, Shift = 4, Windows = 8 }

internal readonly record struct Shortcut(ShortcutModifiers Modifiers, Keys Key, bool IsNumpad = false)
{
    internal static ushort NumpadScanCode(Keys key) => key switch
    {
        Keys.Enter => 0x1C,
        Keys.Home => 0x47,
        Keys.Up => 0x48,
        Keys.PageUp => 0x49,
        Keys.Left => 0x4B,
        Keys.Clear => 0x4C,
        Keys.Right => 0x4D,
        Keys.End => 0x4F,
        Keys.Down => 0x50,
        Keys.PageDown => 0x51,
        Keys.Insert => 0x52,
        Keys.Delete => 0x53,
        _ => 0,
    };
}
