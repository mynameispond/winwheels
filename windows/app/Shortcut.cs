namespace MouseWheels;

[Flags]
internal enum ShortcutModifiers { None = 0, Control = 1, Alt = 2, Shift = 4, Windows = 8 }

internal readonly record struct Shortcut(ShortcutModifiers Modifiers, Keys Key);
