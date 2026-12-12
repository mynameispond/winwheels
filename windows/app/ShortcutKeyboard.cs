using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace MouseWheels
{
    internal static class ShortcutKeyboard
    {
        private const uint Extended = 1;
        private const uint KeyUp = 2;
        private const uint UseScanCode = 8;
        private const Keys MenuMaskKey = (Keys)0xE8;
        internal static readonly nuint SuspensionTag = (nuint)Random.Shared.NextInt64(1, long.MaxValue);

        private static readonly (ShortcutModifiers Flag, Keys Default, Keys Left, Keys Right,
            ushort LeftScan, ushort RightScan)[] Modifiers =
        {
            (ShortcutModifiers.Control, Keys.ControlKey, Keys.LControlKey, Keys.RControlKey, 0x1D, 0x1D),
            (ShortcutModifiers.Alt, Keys.Menu, Keys.LMenu, Keys.RMenu, 0x38, 0x38),
            (ShortcutModifiers.Shift, Keys.ShiftKey, Keys.LShiftKey, Keys.RShiftKey, 0x2A, 0x36),
            (ShortcutModifiers.Windows, Keys.LWin, Keys.LWin, Keys.RWin, 0x5B, 0x5C),
        };

        public static bool Send(IReadOnlyList<Shortcut> shortcuts, Shortcut? activation = null)
        {
            if (!TryBuildSequence(shortcuts, activation, IsDown, out KeyboardInput[] input, out int suspendedCount))
            {
                return false;
            }
            if (input.Length == 0) { return true; }
            int size = Marshal.SizeOf(typeof(KeyboardInput));
            uint sent = SendInput((uint)input.Length, input, size);
            if (sent == input.Length) { return true; }

            KeyboardInput[] recovery = BuildRecovery(input, suspendedCount, (int)sent);
            if (recovery.Length != 0)
            {
                SendInput((uint)recovery.Length, recovery, size);
            }
            return false;
        }

        internal static bool TryBuildSequence(IReadOnlyList<Shortcut> shortcuts, Shortcut? activation,
            Func<Keys, bool> isDown, out KeyboardInput[] input, out int suspendedCount)
        {
            input = [];
            suspendedCount = 0;
            if (shortcuts.Count == 0) { return true; }

            var suspended = new List<KeyboardInput>();
            ShortcutModifiers held = ShortcutModifiers.None;
            ShortcutModifiers activationModifiers = activation?.Modifiers ?? ShortcutModifiers.None;
            foreach (var modifier in Modifiers)
            {
                if ((activationModifiers & modifier.Flag) != 0)
                {
                    if (isDown(modifier.Left)) { suspended.Add(Press(modifier.Left, modifier.LeftScan)); }
                    if (isDown(modifier.Right)) { suspended.Add(Press(modifier.Right, modifier.RightScan)); }
                }
                else if (isDown(modifier.Default) || (modifier.Flag == ShortcutModifiers.Windows && isDown(modifier.Right)))
                {
                    held |= modifier.Flag;
                }
            }
            if (activation is { Key: var mainKey } && shortcuts.Any(shortcut => shortcut.Key == mainKey) && isDown(mainKey))
            {
                // Restoring in reverse order puts the main key back before the suspended modifiers.
                suspended.Add(Press(mainKey));
            }

            // A neutral key keeps a temporary Alt or Win transition from activating a menu.
            bool maskMenu = suspended.Exists(IsMenuModifier);
            var sequence = new List<KeyboardInput>();
            if (maskMenu) { AddMenuMask(sequence); }
            for (int index = 0; index < suspended.Count; index++)
            {
                KeyboardInput key = suspended[index];
                key.ExtraInfo = SuspensionTag;
                suspended[index] = key;
                sequence.Add(Release(key));
            }
            foreach (Shortcut shortcut in shortcuts)
            {
                if ((held & ~shortcut.Modifiers) != 0
                    || (!suspended.Exists(key => key.VirtualKey == (ushort)shortcut.Key) && isDown(shortcut.Key)))
                {
                    return false;
                }
                sequence.AddRange(BuildInput(shortcut, held));
            }
            for (int index = suspended.Count - 1; index >= 0; index--)
            {
                sequence.Add(suspended[index]);
            }
            if (maskMenu) { AddMenuMask(sequence); }

            input = sequence.ToArray();
            suspendedCount = suspended.Count;
            return true;
        }

        internal static KeyboardInput[] BuildRecovery(KeyboardInput[] input, int suspendedCount, int sent)
        {
            if (sent == 0 || sent == input.Length) { return []; }

            int maskSize = suspendedCount != 0 && input[0].VirtualKey == (ushort)MenuMaskKey ? 2 : 0;
            int commandStart = maskSize + suspendedCount;
            int restoreEnd = input.Length - maskSize;
            int restoreStart = restoreEnd - suspendedCount;

            var recovery = new List<KeyboardInput>();
            // Only the command owns these key-downs. The final section restores physical holds.
            for (int index = commandStart; index < Math.Min(sent, restoreStart); index++)
            {
                KeyboardInput entry = input[index];
                if ((entry.Flags & KeyUp) == 0)
                {
                    recovery.Add(Release(entry));
                }
                else
                {
                    recovery.RemoveAll(key => key.VirtualKey == entry.VirtualKey);
                }
            }
            recovery.Reverse();
            if (maskSize != 0 && sent == 1) { recovery.Add(input[1]); }

            int released = Math.Clamp(sent - maskSize, 0, suspendedCount);
            int firstRestore = restoreEnd - released;
            bool maskMenu = false;
            for (int index = firstRestore; index < restoreEnd; index++)
            {
                if (index >= sent) { recovery.Add(input[index]); }
                maskMenu |= IsMenuModifier(input[index]);
            }
            if (maskMenu)
            {
                recovery.AddRange(input[Math.Max(sent, restoreEnd)..]);
            }
            return recovery.ToArray();
        }

        internal static KeyboardInput[] BuildInput(Shortcut shortcut, ShortcutModifiers held)
        {
            var input = new List<KeyboardInput>();
            foreach (var modifier in Modifiers)
            {
                if ((shortcut.Modifiers & ~held & modifier.Flag) != 0)
                {
                    input.Add(Press(modifier.Default));
                }
            }
            KeyboardInput mainKey = Press(shortcut.Key);
            if (shortcut.IsNumpad)
            {
                mainKey.ScanCode = Shortcut.NumpadScanCode(shortcut.Key);
                // Keep the recorded navigation virtual key even if Num Lock changes before replay.
                mainKey.Flags = shortcut.Key == Keys.Enter ? Extended | UseScanCode : 0;
            }
            input.Add(mainKey);
            for (int index = input.Count - 1; index >= 0; index--)
            {
                input.Add(Release(input[index]));
            }
            return input.ToArray();
        }

        private static bool IsMenuModifier(KeyboardInput key)
        {
            return (Keys)key.VirtualKey is Keys.LMenu or Keys.RMenu or Keys.LWin or Keys.RWin;
        }

        private static void AddMenuMask(List<KeyboardInput> input)
        {
            KeyboardInput mask = Press(MenuMaskKey);
            input.Add(mask);
            input.Add(Release(mask));
        }

        private static KeyboardInput Release(KeyboardInput input)
        {
            input.Flags |= KeyUp;
            return input;
        }

        private static KeyboardInput Press(Keys key, ushort scanCode = 0)
        {
            bool extended = (key >= Keys.PageUp && key <= Keys.Down)
                || (key >= Keys.BrowserBack && key <= Keys.LaunchApplication2)
                || key is Keys.Insert or Keys.Delete or Keys.LWin or Keys.RWin or Keys.Apps or Keys.Divide
                    or Keys.NumLock or Keys.RControlKey or Keys.RMenu;
            return new KeyboardInput
            {
                Type = 1,
                VirtualKey = (ushort)key,
                ScanCode = scanCode,
                Flags = (extended ? Extended : 0) | (scanCode != 0 ? UseScanCode : 0),
            };
        }

        private static bool IsDown(Keys key)
        {
            return GetAsyncKeyState((int)key) < 0;
        }

        // x64 INPUT with its KEYBDINPUT union member, including the full mouse union size.
        [StructLayout(LayoutKind.Explicit, Size = 40)]
        internal struct KeyboardInput
        {
            [FieldOffset(0)] public uint Type;
            [FieldOffset(8)] public ushort VirtualKey;
            [FieldOffset(10)] public ushort ScanCode;
            [FieldOffset(12)] public uint Flags;
            [FieldOffset(24)] public nuint ExtraInfo;
        }

        [DllImport("user32.dll")]
        private static extern short GetAsyncKeyState(int key);

        [DllImport("user32.dll")]
        private static extern uint SendInput(uint count, [In] KeyboardInput[] input, int size);
    }
}
