using System.Runtime.InteropServices;
using System.Runtime.ExceptionServices;
using System.Text.Json;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Media;
using MouseWheels;
using Shortcut = MouseWheels.Shortcut;
using Ui = Microsoft.UI.Xaml;
using UiControls = Microsoft.UI.Xaml.Controls;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        if (args.Contains("--cold-start"))
        {
            Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
            Application.EnableVisualStyles();
            ExceptionDispatchInfo? failure = null;
            WinUiHost.Run(async () =>
            {
                try { await CheckColdStart(args.Contains("--hotkey-input")); }
                catch (Exception error) { failure = ExceptionDispatchInfo.Capture(error); }
                finally { Ui.Application.Current.Exit(); }
            });
            failure?.Throw();
            return;
        }

        (string Name, Action Check)[] checks =
        [
            ("Eight wheel directions and center/rim cancellation", CheckSelection),
            ("Center on a monitor left and above primary", CheckMonitor),
            ("Both side buttons open and complete their own wheel", CheckButtons),
            ("Overlapping presses cannot switch or complete the first wheel", CheckOverlap),
            ("Pause retains ownership until release", CheckPause),
            ("Settings round trip keeps both wheels and arguments", CheckSettings),
            ("Custom names, emoji and per-wheel hotkeys survive a settings round trip", CheckWheelCustomization),
            ("Legacy settings migrate into independent wheels and side-button bindings", CheckLegacyMigration),
            ("A wheel hotkey suppresses its remaining modifier only during the selected shortcut", CheckImmediateHotkeyAction),
            ("Each held member can release a wheel hotkey", CheckHotkeyRelease),
            ("Built-in commands have icons and custom key sequences can omit them", CheckWheelIcons),
            ("Paste as plain text can be saved for a wheel and a direct mouse button", CheckPlainTextPaste),
            ("Invalid settings and arguments fail without replacing the file", CheckInvalidSettings),
            ("Win+period uses the Windows key and punctuation virtual key", CheckWindowsPeriod),
            ("Recording tracks Win chords, repeats, multiple steps and key releases", CheckShortcutRecording),
            ("Key sequences preserve the difference between keyboard Enter and Numpad Enter", CheckNumpadEnter),
            ("Key sequences preserve the difference between keypad navigation and arrow keys", CheckNumpadNavigation),
            ("The wheel composites the specified theme tints over one glass layer", CheckWheelGlass),
            ("Gaussian blur preserves large colored regions and suppresses fine detail", CheckBackdropBlur),
            ("Wheel motion closes without a rebound and honors interrupted and reduced motion", CheckWheelMotion),
        ];

        foreach (var (name, check) in checks)
        {
            check();
            Console.WriteLine($"PASS {name}");
        }

        if (args.Contains("--desktop"))
        {
            Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
            Application.EnableVisualStyles();
            ExceptionDispatchInfo? failure = null;
            WinUiHost.Run(async () =>
            {
                var keepAlive = new Ui.Window { Title = "MouseWheels desktop test host", Content = new UiControls.Grid() };
                keepAlive.Activate();
                keepAlive.AppWindow.Hide();
                try
                {
                    await Task.Yield();
                    CheckDesktop();
                    Console.WriteLine("PASS Windows overlay geometry and foreground preservation");
                    await CheckWheelCursor();
                    Console.WriteLine("PASS Wheel selection matches the native hand region through sector edges and restores the cursor on release");
                    await CheckAnimatedOverlay();
                    Console.WriteLine("PASS Wheel center stays click-through and the wheel can reopen during fade-out");
                    await CheckWheelReopensAboveTopmostWindow();
                    Console.WriteLine("PASS The wheel and hand region reopen above another topmost window without changing focus");
                    await CheckReopenedBackdrop();
                    Console.WriteLine("PASS Reopening during fade-out captures the new backdrop and keeps the last frame's motion");
                    await CheckBackdropPositionDuringZoom();
                    Console.WriteLine("PASS The glass samples the same desktop pixels throughout zoom");
                    await CheckDesktopBackdrop();
                    Console.WriteLine("PASS Windows wheel shows the blurred test window or an opaque surface according to Transparency effects");
                    CheckMalformedStartup();
                    Console.WriteLine("PASS Malformed settings startup preserves the file and passes buttons through");
                    CheckTrayStartup();
                    Console.WriteLine("PASS Startup shows the tray icon without opening settings, and its menu opens settings");
                    await CheckSettingsPages(args.Contains("--hotkey-input"));
                    Console.WriteLine("PASS WinUI settings button selection and command details survive switching pages and saving");
                    await CheckSaveWithUnavailableHotkey();
                    Console.WriteLine("PASS An unchanged unavailable hotkey does not block edits and a new conflict still rejects the save");
                    await CheckActionConflictWithWheelHotkey();
                    Console.WriteLine("PASS A registered wheel hotkey stops matching commands with a specific warning");
                    await CheckSettingsFooter();
                    Console.WriteLine("PASS Long status messages wrap without hiding the WinUI save button");
                    await CheckWheelWorkflow();
                    Console.WriteLine("PASS Both buttons recover from a raised window and covered releases cancel without dispatch");
                    await CheckDirectButton();
                    Console.WriteLine("PASS Mouse pass-through and direct command work independently without opening a wheel");
                    CheckNativeHotkeyRegistration();
                    Console.WriteLine("PASS Windows reserves separate wheel hotkeys and conflicts preserve the prior reservation");
                    if (args.Contains("--hotkey-input"))
                    {
                        await CheckWindowsHotkeyInput();
                        Console.WriteLine("PASS Native keyboard wheel preserves held modifiers and releases Win and Alt on rapid key-up");
                        await CheckPlainTextPasteShortcut();
                        Console.WriteLine("PASS Paste as plain text sends one Ctrl+Shift+V chord to the foreground app");
                        await CheckNumpadPlayback();
                        Console.WriteLine("PASS Windows receives distinct Enter and navigation keys from the main keyboard and keypad");
                    }
                }
                catch (Exception error) { failure = ExceptionDispatchInfo.Capture(error); }
                finally
                {
                    Ui.Application.Current.Exit();
                    GC.KeepAlive(keepAlive);
                }
            });
            failure?.Throw();
        }
    }

    private static void CheckLegacyMigration()
    {
        using var legacy = new TempSettings();
        using var current = new TempSettings();
        string slots = string.Join(",", Enumerable.Repeat("{\"Id\":\"copy\"}", 8));
        string json = $"{{\"ButtonFour\":[{slots}],\"ButtonFive\":[{slots}],\"HotkeyFive\":\"Win+Alt+Z\"}}";
        File.WriteAllText(legacy.Path, json);
        WheelSettings loaded = WheelSettings.Load(current.Path, legacy.Path);
        Equal(2, loaded.Wheels.Length);
        Equal("Win+Alt+Z", loaded.Wheels[1].Hotkey);
        Equal(loaded.Wheels[1].Id, loaded.ButtonFive.WheelId);
        Equal("copy", loaded.Wheels[0].Slots[0].Id);
        Equal(false, File.Exists(current.Path));
        WheelSettings.Save(current.Path, loaded);
        Equal(loaded.ButtonFour, WheelSettings.Load(current.Path, legacy.Path).ButtonFour);
        Equal(json, File.ReadAllText(legacy.Path));
    }

    private static void CheckImmediateHotkeyAction()
    {
        var activation = new Shortcut(ShortcutModifiers.Control | ShortcutModifiers.Shift, Keys.Q);
        Shortcut[] action = [new(ShortcutModifiers.None, Keys.A)];
        Equal(true, ShortcutKeyboard.TryBuildSequence(action, activation, key => key == Keys.RControlKey,
            out var input, out int suspendedCount));
        Equal(1, suspendedCount);
        Equal(4, input.Length);
        Equal((ushort)Keys.RControlKey, input[0].VirtualKey);
        Equal(3u, input[0].Flags & 3);
        Equal((ushort)Keys.A, input[1].VirtualKey);
        Equal(0u, input[1].Flags);
        Equal((ushort)Keys.A, input[2].VirtualKey);
        Equal(2u, input[2].Flags);
        Equal((ushort)Keys.RControlKey, input[3].VirtualKey);
        Equal(1u, input[3].Flags & 3);
        var recovery = ShortcutKeyboard.BuildRecovery(input, suspendedCount, 2);
        Equal(2, recovery.Length);
        Equal((ushort)Keys.A, recovery[0].VirtualKey);
        Equal(2u, recovery[0].Flags);
        Equal((ushort)Keys.RControlKey, recovery[1].VirtualKey);
        Equal(1u, recovery[1].Flags & 3);

        var sharedMainKey = new Shortcut(ShortcutModifiers.Control, Keys.Z);
        Equal(true, ShortcutKeyboard.TryBuildSequence([new Shortcut(ShortcutModifiers.None, Keys.Z)], sharedMainKey,
            key => key == Keys.Z, out var sameKey, out int suspendedMain));
        Equal(1, suspendedMain);
        Equal(true, sameKey.Select(key => key.Flags & 2).SequenceEqual(new uint[] { 2, 0, 2, 0 }));
    }

    private static void CheckHotkeyRelease()
    {
        var chord = new Shortcut(ShortcutModifiers.Windows | ShortcutModifiers.Alt, Keys.Z);
        Keys[] held = [Keys.LWin, Keys.RMenu, Keys.Z];
        Equal<ActiveHotkey?>(null, ActiveHotkey.Start(chord, key => key is Keys.Z or Keys.LWin));
        var active = ActiveHotkey.Start(chord, held.Contains) ?? throw new InvalidOperationException("Hotkey did not activate.");
        foreach (Keys key in held) { Equal(true, active.Releases(key)); }
        Equal(false, active.Releases(Keys.LMenu));
        Equal(false, active.Releases(Keys.X));
    }

    private static void CheckWheelIcons()
    {
        foreach (ActionOption option in ActionCatalog.Options.Where(option => option.Id is not ("none" or "keys")))
        {
            Equal(true, WheelIcons.For(new MouseAction(option.Id)) is { IsPreset: true });
        }
        Equal<WheelIcon?>(null, WheelIcons.For(new MouseAction("none")));
        Equal<WheelIcon?>(null, WheelIcons.For(new MouseAction("keys", "Ctrl+C", "Name")));
        Equal<WheelIcon?>(new WheelIcon("👩🏽‍💻", false), WheelIcons.For(new MouseAction("keys", "Ctrl+C", "Name", "👩🏽‍💻")));
        var wheel = new WheelGeometry(new Rectangle(0, 0, 520, 520), 214);
        string[] labels = ["เปิดอีโมจิ", "", "", "", "", "", "", ""];
        using Bitmap plain = WheelArtwork.Render(wheel, labels, null, highContrast: false);
        WheelIcon?[] icons = [new WheelIcon("👩🏽‍💻", false), null, null, null, null, null, null, null];
        using Bitmap withEmoji = WheelArtwork.Render(wheel, labels, null, highContrast: false, icons: icons);
        int iconCenterY = wheel.Center.Y - (int)Math.Round(wheel.OuterRadius * 0.69f + 10f);
        Equal(true, Enumerable.Range(iconCenterY - 10, 20).Any(y => Enumerable.Range(241, 38)
            .Any(x => plain.GetPixel(x, y) != withEmoji.GetPixel(x, y))));
    }

    private static void CheckPlainTextPaste()
    {
        var plain = new MouseAction("paste.plain");
        Equal(true, ActionCatalog.TryValidate(plain, out _));
        Equal(new ActionOption("paste.plain", "Paste as plain text", "Editing"),
            ActionCatalog.Options.Single(option => option.Id == plain.Id));
        Equal(true, WheelIcons.For(plain) is { IsPreset: true });

        using var temporary = new TempSettings();
        WheelSettings defaults = WheelSettings.Defaults();
        var settings = new WheelSettings
        {
            Wheels = defaults.Wheels, ButtonFour = defaults.ButtonFour,
            ButtonFive = new(MouseBindingMode.Action, Action: plain),
        };
        settings.Wheels[0].Slots[5] = plain;
        WheelSettings.Save(temporary.Path, settings);
        WheelSettings loaded = WheelSettings.Load(temporary.Path);
        Equal(plain, loaded.Wheels[0].ActionAt(5));
        Equal(plain, loaded.ButtonFive.Action);
    }

    private static async Task CheckPlainTextPasteShortcut()
    {
        using var target = new Form { Text = "MouseWheels plain paste test", TopMost = true, KeyPreview = true };
        using var input = new TextBox { Dock = DockStyle.Top };
        var received = new List<Keys>();
        target.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.V)
            {
                received.Add(e.KeyData);
                e.SuppressKeyPress = true;
            }
        };
        target.Controls.Add(input);
        target.Show();
        FocusTestWindow(target.Handle);
        input.Focus();
        await WaitFor(() => GetForegroundWindow() == target.Handle && input.Focused);
        Equal(true, ActionCatalog.Run(new MouseAction("paste.plain")));
        await WaitFor(() => received.Count > 0);
        await Task.Delay(80);
        Equal(Keys.Control | Keys.Shift | Keys.V, received.Single());
    }

    private static void CheckNativeHotkeyRegistration()
    {
        using var existing = new WheelHotkeys((_, _) => false, _ => { });
        using var contender = new WheelHotkeys((_, _) => false, _ => { });
        var four = new Shortcut(ShortcutModifiers.Control | ShortcutModifiers.Alt | ShortcutModifiers.Shift, Keys.F9);
        var five = four with { Key = Keys.F10 };
        var free = four with { Key = Keys.F11 };
        WheelHotkey one = new(Guid.NewGuid(), "First", four);
        WheelHotkey two = new(Guid.NewGuid(), "Second", five);
        WheelHotkey three = new(Guid.NewGuid(), "Third", free);
        existing.Apply([one, two]);
        Throws<InvalidDataException>(() => contender.Apply([three, one]));
        contender.Apply([three]);
        Throws<IOException>(() => existing.Apply([one], () => throw new IOException("Save failed.")));
        Throws<InvalidDataException>(() => contender.Apply([two]));
        Equal(true, existing.Apply([one, two, three], allowConflict: _ => true)?.Contains("Third") == true);
        existing.Apply([two, one]);
        existing.Apply([]);
        contender.Apply([one, two, three]);
    }

    private static async Task CheckNumpadPlayback()
    {
        using var target = new Form { Text = "MouseWheels keypad test", TopMost = true };
        using var input = new NumpadTestInput { Dock = DockStyle.Top };
        target.Controls.Add(input);
        target.Show();
        FocusTestWindow(target.Handle);
        input.Focus();
        await WaitFor(() => GetForegroundWindow() == target.Handle && input.Focused);
        Equal(true, ActionCatalog.Run(new MouseAction("keys", "Enter, Numpad Enter, Up, Numpad Up")));
        await WaitFor(() => input.KeyPresses.Count >= 4);
        Equal(true, input.KeyPresses.SequenceEqual(new[] { (Keys.Enter, false), (Keys.Enter, true), (Keys.Up, true), (Keys.Up, false) }));
    }

    private sealed class NumpadTestInput : TextBox
    {
        internal List<(Keys Key, bool Extended)> KeyPresses { get; } = [];

        protected override bool IsInputKey(Keys keyData) => keyData is Keys.Enter or Keys.Up || base.IsInputKey(keyData);

        protected override void WndProc(ref Message message)
        {
            Keys key = (Keys)(int)message.WParam;
            if (message.Msg == 0x0100 && key is Keys.Enter or Keys.Up)
            {
                KeyPresses.Add((key, (message.LParam.ToInt64() & (1L << 24)) != 0));
            }
            base.WndProc(ref message);
        }
    }

    private static async Task CheckSaveWithUnavailableHotkey()
    {
        const System.Reflection.BindingFlags privateInstance = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        var original = new Shortcut(ShortcutModifiers.Control | ShortcutModifiers.Alt | ShortcutModifiers.Shift, Keys.F20);
        var changed = original with { Key = Keys.F21 };
        foreach (bool paused in new[] { false, true })
        {
            using var temporary = new TempSettings();
            var source = WheelSettings.Defaults();
            source.Wheels[0] = source.Wheels[0] with { Hotkey = ActionCatalog.FormatKeys([original]) };
            WheelSettings.Save(temporary.Path, source);

            using var otherApp = new WheelHotkeys((_, _) => false, _ => { });
            WheelHotkey reserved = new(Guid.NewGuid(), "Other app", original);
            WheelHotkey otherReserved = new(Guid.NewGuid(), "Other app", changed);
            if (!paused) { otherApp.Apply([reserved, otherReserved]); }
            using var app = new WheelApplication(temporary.Path, (_, _) => true);
            if (paused)
            {
                typeof(WheelApplication).GetMethod("TogglePause", privateInstance)!.Invoke(app, null);
                otherApp.Apply([reserved, otherReserved]);
            }

            var settings = (SettingsWindow)typeof(WheelApplication).GetField("settingsWindow", privateInstance)!.GetValue(app)!;
            await Task.Yield();
            settings.Content.UpdateLayout();
            var controls = Descendants(settings.Content).ToArray();
            var wheelName = controls.OfType<UiControls.TextBox>().Single(box => AutomationProperties.GetName(box) == "Wheel name");
            var hotkey = controls.OfType<UiControls.TextBox>().Single(box => AutomationProperties.GetName(box) == "Wheel keyboard hotkey");
            var save = controls.OfType<UiControls.Button>().Single(button => Equals(button.Content, "Save changes"));
            bool HasStatus(string text) => controls.OfType<UiControls.TextBlock>().Any(block => block.Text.Contains(text, StringComparison.Ordinal));

            wheelName.Text = "Updated name";
            await InvokeButton(save);
            var saved = WheelSettings.Load(temporary.Path).Wheels[0];
            Equal("Updated name", saved.Name);
            Equal<Shortcut?>(original, saved.GetHotkey());
            Equal(true, HasStatus("Changes saved."));
            Equal(true, HasStatus("Windows could not reserve"));

            wheelName.Text = "Rejected name";
            hotkey.Text = ActionCatalog.FormatKeys([changed]);
            await InvokeButton(save);
            Equal("Updated name", WheelSettings.Load(temporary.Path).Wheels[0].Name);
            Equal(true, HasStatus("Could not save settings."));
        }
    }

    private static async Task CheckWindowsHotkeyInput()
    {
        using var temporary = new TempSettings();
        WheelSettings defaults = WheelSettings.Defaults();
        Shortcut chord = FindAvailableTestHotkey();
        string hotkeyText = ActionCatalog.FormatKeys([chord]);
        WheelDefinition keyboardOnly = WheelDefinition.Empty("Keyboard only") with { Hotkey = hotkeyText };
        var settings = new WheelSettings
        {
            Wheels = [.. defaults.Wheels, keyboardOnly],
            ButtonFour = new(),
            ButtonFive = new(),
        };
        var selected = new MouseAction("keys", "A", "Type A");
        keyboardOnly.Slots[2] = selected;
        WheelSettings.Save(temporary.Path, settings);
        int dispatches = 0;
        bool sentAction = false;
        using var app = new WheelApplication(temporary.Path, (action, activation) =>
        {
            if (action != selected || activation != keyboardOnly.GetHotkey()) { return false; }
            dispatches++;
            return sentAction = ActionCatalog.Run(action, activation);
        });
        using var target = new Form
        {
            Text = "MouseWheels keyboard test", Size = new Size(720, 480),
            StartPosition = FormStartPosition.CenterScreen, TopMost = true,
        };
        using var text = new TextBox { Dock = DockStyle.Top };
        int keyPresses = 0;
        text.KeyDown += (_, e) =>
        {
            if (e.KeyData == Keys.A) { keyPresses++; }
        };
        target.Controls.Add(text);
        target.Show();
        target.Activate();
        FocusTestWindow(target.Handle);
        text.Focus();
        await Task.Delay(70);
        Equal(target.Handle, GetForegroundWindow());
        ShortcutKeyboard.KeyboardInput[] sequence = ShortcutKeyboard.BuildInput(chord, ShortcutModifiers.None);
        Rectangle screen = Screen.FromControl(target).Bounds;
        using var measurement = new WheelOverlay(animationsEnabled: false);
        WheelGeometry wheel = measurement.Open(screen, keyboardOnly.Slots);
        measurement.Hide();
        var origin = new Point(screen.Left + 40, screen.Top + 40);
        var east = new Point(wheel.Center.X + (int)((wheel.InnerRadius + wheel.OuterRadius) / 2), wheel.Center.Y);
        Point previousPointer = Cursor.Position;
        try
        {
            int total = 0;
            foreach (int releaseIndex in new[] { 3, 4, 5 })
            {
                total++;
                Equal(target.Handle, GetForegroundWindow());
                Cursor.Position = origin;
                try
                {
                    SendTestKeys(sequence[..3]);
                    await WaitFor(() => Cursor.Position == wheel.Center);
                    Equal(true, IsWheelAbove(app, target.Handle));
                    await Task.Delay(410);
                    Equal(target.Handle, GetForegroundWindow());
                    Cursor.Position = east;
                    SendTestKeys([sequence[releaseIndex]]);
                    await WaitFor(() => dispatches == total && keyPresses == total && text.Text.Length == total,
                        () => $"Release {releaseIndex}: dispatches={dispatches}, SendInput={sentAction}, characters={text.Text.Length}, foreground={GetForegroundWindow() == target.Handle}, focused={text.Focused}");
                    Equal(releaseIndex != 4, GetAsyncKeyState((int)Keys.LWin) < 0);
                    Equal(releaseIndex != 5, GetAsyncKeyState((int)Keys.LMenu) < 0);
                    Equal(east, Cursor.Position);
                }
                finally
                {
                    SendTestKeys(sequence[3..]);
                    await Task.Delay(32);
                }
            }
            Equal(3, dispatches);
            Equal(3, keyPresses);
            Equal(3, text.Text.Length);

            // The last two key-ups can reach Windows after the shortcut was prepared
            // but before its synthetic key events are applied.
            Equal(true, ShortcutKeyboard.TryBuildSequence([new(ShortcutModifiers.None, Keys.A)], chord,
                key => key is Keys.LMenu or Keys.LWin, out var delayed, out _));
            try
            {
                SendTestKeys(sequence[..2]);
                SendTestKeys([.. sequence[4..], .. delayed]);
                await WaitFor(() => keyPresses == 4);
                Equal(false, GetAsyncKeyState((int)Keys.LWin) < 0);
                Equal(false, GetAsyncKeyState((int)Keys.LMenu) < 0);
            }
            finally { SendTestKeys(sequence[4..]); }

            for (int attempt = 1; attempt <= 3; attempt++)
            {
                Cursor.Position = origin;
                try
                {
                    SendTestKeys(sequence[..3]);
                    await WaitFor(() => Cursor.Position == wheel.Center);
                    await Task.Delay(410);
                    Equal(target.Handle, GetForegroundWindow());
                    Cursor.Position = east;
                    // Match a separate input source releasing all three keys back-to-back.
                    await Task.Run(() =>
                    {
                        foreach (var key in sequence[3..]) { SendTestKeys([key]); }
                    });
                    await WaitFor(() => dispatches == 3 + attempt && keyPresses == 4 + attempt);
                    Equal(false, GetAsyncKeyState((int)Keys.LWin) < 0);
                    Equal(false, GetAsyncKeyState((int)Keys.LMenu) < 0);
                }
                finally { SendTestKeys(sequence[3..]); }
            }
            Console.WriteLine($"  Tested {hotkeyText} on the Windows desktop.");
        }
        finally { Cursor.Position = previousPointer; }
    }

    private static async Task CheckActionConflictWithWheelHotkey()
    {
        const System.Reflection.BindingFlags privateInstance = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        using var temporary = new TempSettings();
        var command = new MouseAction("keys", "A, Ctrl+Alt+Shift+F22");
        var wheel = WheelDefinition.Empty("Conflicting wheel") with { Hotkey = "Ctrl+Alt+Shift+F22" };
        wheel.Slots[0] = command;
        var source = new WheelSettings
        {
            Wheels = [wheel], ButtonFour = new(), ButtonFive = new(MouseBindingMode.Action, Action: command),
        };
        WheelSettings.Save(temporary.Path, source);
        var dispatched = new List<MouseAction>();
        using var app = new WheelApplication(temporary.Path, (action, _) => { dispatched.Add(action); return true; });
        var settings = (SettingsWindow)typeof(WheelApplication).GetField("settingsWindow", privateInstance)!.GetValue(app)!;
        nint window = WinRT.Interop.WindowNative.GetWindowHandle(settings);
        FocusTestWindow(window);
        await WaitFor(() => GetForegroundWindow() == window);

        Point origin = Cursor.Position;
        Equal(true, app.HandleButton(5, true, origin));
        Equal(true, app.HandleButton(5, false, origin));
        await Task.Yield();
        Equal(0, dispatched.Count);

        var controls = Descendants(settings.Content).ToArray();
        var save = controls.OfType<UiControls.Button>().Single(button => Equals(button.Content, "Save changes"));
        await InvokeButton(save);
        Equal(true, controls.OfType<UiControls.TextBlock>().Any(block => block.Text.Contains("Changes saved.")
            && block.Text.Contains("Conflicting wheel") && block.Text.Contains("Ctrl+Alt+Shift+F22")));

        controls.OfType<UiControls.TextBox>().Single(box => AutomationProperties.GetName(box) == "Wheel keyboard hotkey").Text = "";
        await InvokeButton(save);
        Equal(true, app.HandleButton(5, true, origin));
        Equal(true, app.HandleButton(5, false, origin));
        await WaitFor(() => dispatched.Count == 1);
        Equal(command, dispatched.Single());
    }

    private static Shortcut FindAvailableTestHotkey()
    {
        using var probe = new WheelHotkeys((_, _) => false, _ => { });
        foreach (Keys key in new[] { Keys.Z, Keys.F8, Keys.F9 })
        {
            var chord = new Shortcut(ShortcutModifiers.Windows | ShortcutModifiers.Alt, key);
            try
            {
                probe.Apply([new WheelHotkey(Guid.NewGuid(), "Probe", chord)]);
                return chord;
            }
            catch (InvalidDataException) { }
        }
        throw new InvalidOperationException("All keyboard shortcuts for the desktop test are in use.");
    }

    private static async Task WaitFor(Func<bool> condition, Func<string>? failure = null)
    {
        var timeout = System.Diagnostics.Stopwatch.StartNew();
        while (!condition() && timeout.ElapsedMilliseconds < 1200) { await Task.Delay(16); }
        if (!condition()) { throw new InvalidOperationException(failure?.Invoke() ?? "Timed out waiting for keyboard workflow."); }
    }

    private static void SendTestKeys(ShortcutKeyboard.KeyboardInput[] input) =>
        Equal((uint)input.Length, SendInput((uint)input.Length, input, Marshal.SizeOf<ShortcutKeyboard.KeyboardInput>()));

    private static void FocusTestWindow(nint window)
    {
        uint foregroundThread = GetWindowThreadProcessId(GetForegroundWindow(), 0);
        uint thread = GetCurrentThreadId();
        bool attached = foregroundThread != 0 && foregroundThread != thread && AttachThreadInput(thread, foregroundThread, true);
        try { SetForegroundWindow(window); }
        finally { if (attached) { AttachThreadInput(thread, foregroundThread, false); } }
    }

    private static void CheckWheelCustomization()
    {
        using var temporary = new TempSettings();
        WheelSettings defaults = WheelSettings.Defaults();
        var third = WheelDefinition.Empty("Browser") with { Hotkey = "Ctrl+Shift+F11" };
        var settings = new WheelSettings
        {
            Wheels = [defaults.Wheels[0] with { Hotkey = "Win+Alt+Z" }, defaults.Wheels[1] with { Hotkey = "Ctrl+Shift+F10" }, third],
            ButtonFour = new(), ButtonFive = new(MouseBindingMode.Wheel, third.Id),
        };
        var emoji = new MouseAction("keys", "Win+.", "เปิดอีโมจิ", "👨🏽‍💻");
        settings.Wheels[0].Slots[0] = emoji;
        settings.Wheels[1].Slots[0] = new MouseAction("keys", "Ctrl+K, Ctrl+C", "Comment");
        WheelSettings.Save(temporary.Path, settings);
        WheelSettings reloaded = WheelSettings.Load(temporary.Path);
        Equal(3, reloaded.Hotkeys().Count());
        Equal(MouseBindingMode.PassThrough, reloaded.ButtonFour.Mode);
        Equal(third.Id, reloaded.ButtonFive.WheelId);
        Equal(emoji, reloaded.Wheels[0].Slots[0]);
        Equal("เปิดอีโมจิ", ActionCatalog.LabelFor(reloaded.Wheels[0].Slots[0]));
        Equal("Comment", ActionCatalog.LabelFor(reloaded.Wheels[1].Slots[0]));
        Equal<string?>(null, reloaded.Wheels[1].Slots[0].Icon);
        Equal("Ctrl+C", ActionCatalog.LabelFor(new MouseAction("keys", "Ctrl+C")));
        Equal<Shortcut?>(new Shortcut(ShortcutModifiers.Windows | ShortcutModifiers.Alt, Keys.Z), reloaded.Wheels[0].GetHotkey());
        Equal<Shortcut?>(new Shortcut(ShortcutModifiers.Control | ShortcutModifiers.Shift, Keys.F10), reloaded.Wheels[1].GetHotkey());

        var duplicate = new WheelSettings
        {
            Wheels = [settings.Wheels[0], settings.Wheels[1] with { Hotkey = "alt+windows+z" }, third],
            ButtonFour = defaults.ButtonFour, ButtonFive = defaults.ButtonFive,
        };
        Throws<InvalidDataException>(() => WheelSettings.Save(temporary.Path, duplicate));
        Equal("Ctrl+Shift+F10", WheelSettings.Load(temporary.Path).Wheels[1].Hotkey);
    }

    private static void CheckWindowsPeriod()
    {
        Shortcut shortcut = ActionCatalog.ParseKeys("Win+.").Single();
        Equal(new Shortcut(ShortcutModifiers.Windows, Keys.OemPeriod), shortcut);
        Equal(shortcut, ActionCatalog.ParseKeys("Win+Period").Single());
        ShortcutKeyboard.KeyboardInput[] input = ShortcutKeyboard.BuildInput(shortcut, ShortcutModifiers.None);
        Equal(4, input.Length);
        Equal((ushort)Keys.LWin, input[0].VirtualKey);
        Equal((ushort)Keys.OemPeriod, input[1].VirtualKey);
        Equal((ushort)Keys.OemPeriod, input[2].VirtualKey);
        Equal((ushort)Keys.LWin, input[3].VirtualKey);
        Equal(0u, input[0].Flags & 2);
        Equal(0u, input[1].Flags & 2);
        Equal(2u, input[2].Flags & 2);
        Equal(2u, input[3].Flags & 2);
    }

    private static void CheckShortcutRecording()
    {
        var recording = new ShortcutRecordingState();
        Equal(true, recording.HandleKey(Keys.RWin, true));
        Equal(true, recording.HandleKey(Keys.OemPeriod, true));
        Equal(true, recording.HandleKey(Keys.OemPeriod, true));
        Equal(true, recording.HandleKey(Keys.OemPeriod, false));
        Equal(true, recording.HandleKey(Keys.RWin, false));

        recording.HandleKey(Keys.LControlKey, true);
        recording.HandleKey(Keys.K, true);
        recording.HandleKey(Keys.K, false);
        recording.HandleKey(Keys.C, true);
        recording.Stop();
        Equal(false, recording.IsRecording);
        Equal(true, recording.HasCapturedKeysDown);
        Equal(false, recording.HandleKey(Keys.A, true));
        Equal(true, recording.HandleKey(Keys.C, false));
        Equal(true, recording.HandleKey(Keys.LControlKey, false));
        Equal(false, recording.HasCapturedKeysDown);
        Equal("Win+., Ctrl+K, Ctrl+C", ActionCatalog.FormatKeys(recording.Chords));
        Equal(true, ActionCatalog.ParseKeys(ActionCatalog.FormatKeys(recording.Chords)).SequenceEqual(recording.Chords));

        var existing = new ShortcutRecordingState([Keys.LShiftKey]);
        Equal(false, existing.HandleKey(Keys.LShiftKey, true));
        Equal(true, existing.HandleKey(Keys.Return, true));
        Equal(false, existing.HandleKey(Keys.LShiftKey, false));
        Equal(true, existing.HandleKey(Keys.Return, false));
        Equal(new Shortcut(ShortcutModifiers.Shift, Keys.Return), existing.Chords.Single());
        Equal(true, existing.HandleKey(Keys.Escape, true));
        Equal(true, existing.HandleKey(Keys.Escape, false));
        Equal(true, existing.IsCanceled);

        var limit = new ShortcutRecordingState();
        for (int index = 0; index <= ActionCatalog.MaxKeyChords; index++)
        {
            limit.HandleKey(Keys.Enter, true);
            limit.HandleKey(Keys.Enter, false);
        }
        Equal(ActionCatalog.MaxKeyChords, limit.Chords.Count);
        Equal(new Shortcut(ShortcutModifiers.None, Keys.Enter), limit.Chords[^1]);
    }

    private static void CheckNumpadEnter()
    {
        var recording = new ShortcutRecordingState();
        recording.HandleKey(Keys.Enter, true, 0x1C);
        recording.HandleKey(Keys.Enter, false, 0x1C);
        recording.HandleKey(Keys.Enter, true, 0x1C, extended: true);
        recording.HandleKey(Keys.Enter, false, 0x1C, extended: true);

        string text = ActionCatalog.FormatKeys(recording.Chords);
        Equal("Enter, Numpad Enter", text);
        var sequence = ActionCatalog.ParseKeys(text);
        Equal(true, sequence.SequenceEqual(recording.Chords));
        var regular = ShortcutKeyboard.BuildInput(sequence[0], ShortcutModifiers.None);
        var keypad = ShortcutKeyboard.BuildInput(sequence[1], ShortcutModifiers.None);
        Equal((ushort)Keys.Enter, regular[0].VirtualKey);
        Equal(0u, regular[0].Flags);
        Equal((ushort)Keys.Enter, keypad[0].VirtualKey);
        Equal((ushort)0x1C, keypad[0].ScanCode);
        Equal(9u, keypad[0].Flags);
        Equal(11u, keypad[1].Flags);
        Equal(true, ActionCatalog.TryValidate(new MouseAction("keys", "Ctrl+Numpad Enter"), out _));
        using var temporary = new TempSettings();
        var settings = WheelSettings.Defaults();
        settings.Wheels[0].Slots[0] = new MouseAction("keys", text);
        WheelSettings.Save(temporary.Path, settings);
        Equal(text, WheelSettings.Load(temporary.Path).Wheels[0].Slots[0].Argument);
        Throws<InvalidDataException>(() => (settings.Wheels[0] with { Hotkey = "Ctrl+Numpad Enter" }).GetHotkey());
    }

    private static void CheckNumpadNavigation()
    {
        var navigation = new ShortcutRecordingState();
        navigation.HandleKey(Keys.Up, true, 0x48, extended: true);
        navigation.HandleKey(Keys.Up, false, 0x48, extended: true);
        navigation.HandleKey(Keys.Up, true, 0x48);
        navigation.HandleKey(Keys.Up, false, 0x48);
        navigation.HandleKey(Keys.NumPad8, true, 0x48);
        navigation.HandleKey(Keys.NumPad8, false, 0x48);
        string text = ActionCatalog.FormatKeys(navigation.Chords);
        Equal("Up, Numpad Up, NumPad8", text);
        Shortcut[] parsed = ActionCatalog.ParseKeys(text);
        Equal(true, parsed.SequenceEqual(navigation.Chords));
        var regular = ShortcutKeyboard.BuildInput(parsed[0], ShortcutModifiers.None);
        var keypad = ShortcutKeyboard.BuildInput(parsed[1], ShortcutModifiers.None);
        Equal(1u, regular[0].Flags);
        Equal(0u, keypad[0].Flags);
        Equal(2u, keypad[1].Flags);
        Equal((ushort)0x48, keypad[0].ScanCode);
        Equal((ushort)Keys.Up, keypad[0].VirtualKey);
        Throws<FormatException>(() => ActionCatalog.ParseKeys("Numpad A"));
    }

    private static void CheckWheelMotion()
    {
        var motion = new WheelMotion(true, 0);
        var first = motion.Measure(0);
        var opening = motion.Measure(100);
        var overshoot = motion.Measure(125);
        var opened = motion.Measure(500);
        Equal(0.5f, first.Scale);
        Equal(0f, first.Opacity);
        Equal(0.875f, opening.Opacity);
        Equal(1.088388f, MathF.Round(overshoot.Scale, 6));
        Equal(1f, motion.Measure(200).Opacity);
        Equal(true, motion.Measure(499).IsAnimating);
        Equal(1f, opened.Scale);
        Equal(false, opened.IsAnimating);

        motion.Highlight(0, 520);
        motion.Measure(575);
        Equal(0.5f, motion.CenterWeights[0]);
        Equal(0.5f, motion.CenterWeights[WheelMotion.IdleLabel]);
        motion.Measure(590);
        float originalGlow = motion.Highlights[0];
        Equal(0.5f, originalGlow);
        motion.Highlight(2, 590);
        motion.Measure(590);
        Equal(originalGlow, motion.Highlights[0]);
        float fromTitle = motion.CenterWeights[0];
        motion.Measure(645);
        Equal(fromTitle * 0.5f, motion.CenterWeights[0]);
        Equal(0.5f, motion.CenterWeights[2]);
        motion.Measure(660);
        Equal(0.25f, motion.Highlights[0]);
        Equal(0.5f, motion.Highlights[2]);
        motion.Measure(730);
        Equal(0f, motion.Highlights[0]);
        Equal(1f, motion.Highlights[2]);
        Equal(1f, motion.CenterWeights[2]);

        CheckClosing(motion, 750, opened);
        Equal(0.75f, motion.Measure(830).Scale);
        Equal(0.75f, motion.Measure(830).Opacity);

        var displayedClose = motion.Measure(830);
        var reopening = new WheelMotion(true, 834, displayedClose);
        Equal(displayedClose, reopening.Measure(834));
        var displayedOpen = reopening.Measure(900);
        CheckClosing(reopening, 910, displayedOpen);

        var still = new WheelMotion(false, 0);
        Equal(new WheelFrame(0f, 1f, true), still.Measure(0));
        Equal(new WheelFrame(1f, 1f, false), still.Measure(70));
        still.Highlight(2, 70);
        still.Measure(70);
        Equal(1f, still.Highlights[2]);
        still.Close(80, 1, 1);
        Equal(true, still.Measure(149).IsAnimating);
        Equal(new WheelFrame(0f, 1f, false), still.Measure(150));

        static void CheckClosing(WheelMotion motion, int start, WheelFrame displayed)
        {
            motion.Close(start, displayed.Opacity, displayed.Scale);
            WheelFrame previous = motion.Measure(start);
            Equal(displayed with { IsAnimating = true }, previous);
            for (int elapsed = 1; elapsed < 160; elapsed++)
            {
                WheelFrame frame = motion.Measure(start + elapsed);
                if (frame.Scale <= 0.5f || frame.Scale > previous.Scale || frame.Opacity > previous.Opacity)
                {
                    throw new InvalidOperationException($"Closing rebounded at {elapsed} ms. Frame {frame}, previous {previous}.");
                }
                previous = frame;
            }
            Equal(true, previous.IsAnimating);
            Equal(new WheelFrame(0f, 0.5f, false), motion.Measure(start + 160));
        }
    }

    private static void CheckSelection()
    {
        var wheel = new WheelGeometry(new Rectangle(0, 0, 520, 520), 214);
        Point[] positions =
        [
            new(260, 80), new(380, 140), new(440, 260), new(380, 380),
            new(260, 440), new(140, 380), new(80, 260), new(140, 140),
        ];
        for (int index = 0; index < positions.Length; index++)
        {
            Equal<int?>(index, wheel.Select(positions[index]));
        }

        Equal<int?>(null, wheel.Select(new Point(260, 260)));
        Equal<int?>(null, wheel.Select(new Point(260, 184)));
        Equal<int?>(null, wheel.Select(new Point(260, 6)));
        Equal<int?>(0, wheel.Select(new Point(275, 100)));
        Equal<int?>(2, wheel.Select(new Point(350, 260), 0.5f));
        Equal<int?>(null, wheel.Select(new Point(440, 260), 0.5f));

        for (int boundary = 0; boundary < 8; boundary++)
        {
            double angle = (22.5 + 45 * boundary) * Math.PI / 180;
            foreach (double radius in new[] { 105, 150, 200 })
            {
                Point At(double offset) => new(
                    260 + (int)Math.Round(radius * Math.Sin(angle) + offset * Math.Cos(angle)),
                    260 + (int)Math.Round(-radius * Math.Cos(angle) + offset * Math.Sin(angle)));
                Equal<int?>(null, wheel.Select(At(0)));
                double edge = radius * Math.Tan(1.8 * Math.PI / 180);
                Equal<int?>(null, wheel.Select(At(edge - 1.5)));
                Equal<int?>(boundary, wheel.Select(At(-edge - 1.5)));
                Equal<int?>((boundary + 1) % 8, wheel.Select(At(edge + 1.5)));
            }
        }
    }

    private static void CheckWheelGlass()
    {
        var wheel = new WheelGeometry(new Rectangle(0, 0, 500, 500), 214);
        string[] labels = ["Copy", "Select all", "Paste", "Find", "Undo", "", "Redo", ""];
        using var backdrop = new Bitmap(500, 500);
        using (Graphics graphics = Graphics.FromImage(backdrop)) { graphics.Clear(Color.FromArgb(100, 100, 100)); }
        using Bitmap glass = WheelArtwork.Render(wheel, labels, 2, highContrast: false, backdrop);
        using Bitmap light = WheelArtwork.Render(wheel, labels, 2, highContrast: false, backdrop, light: true);
        using Bitmap darkFallback = WheelArtwork.Render(wheel, labels, null, highContrast: false);
        using Bitmap lightFallback = WheelArtwork.Render(wheel, labels, null, highContrast: false, light: true);
        using Bitmap contrast = WheelArtwork.Render(wheel, labels, 2, highContrast: true);

        static double Mix(double background, int foreground, double alpha) => background * (1 - alpha) + foreground * alpha;
        static void CheckTint(Bitmap bitmap, int x, int y, double expected)
        {
            Color pixel = bitmap.GetPixel(x, y);
            Equal<byte>(255, pixel.A);
            if (Math.Abs(pixel.R - expected) > 2)
            {
                throw new InvalidOperationException($"Expected tint {expected:F1} at ({x}, {y}), got {pixel.R}.");
            }
        }

        double darkBase = Mix(100, 0, 0.18), lightBase = Mix(100, 255, 0.16);
        CheckTint(glass, 319, 84, darkBase);
        CheckTint(light, 319, 84, lightBase);
        CheckTint(glass, 250, 75, Mix(darkBase, 247, 0.048));
        CheckTint(light, 250, 75, Mix(lightBase, 20, 0.048));
        CheckTint(glass, 126, 126, Mix(darkBase, 247, 0.018));
        CheckTint(light, 126, 126, Mix(lightBase, 20, 0.018));
        CheckTint(glass, 250, 210, Mix(darkBase, 247, 0.04));
        CheckTint(light, 250, 210, Mix(lightBase, 20, 0.04));
        CheckTint(glass, 420, 250, Mix(Mix(darkBase, 247, 0.048), 255, 0.32));
        CheckTint(light, 420, 250, Mix(Mix(lightBase, 20, 0.048), 255, 0.56));
        Equal<byte>(0, glass.GetPixel(10, 10).A);
        byte shadowTop = glass.GetPixel(250, 26).A, shadowBottom = glass.GetPixel(250, 473).A;
        Equal(true, shadowTop > 0 && shadowBottom > shadowTop && shadowBottom < 44);
        Equal<byte>(255, darkFallback.GetPixel(250, 75).A);
        Equal<byte>(255, lightFallback.GetPixel(250, 75).A);
        Equal(true, lightFallback.GetPixel(250, 75).R > darkFallback.GetPixel(250, 75).R + 100);
        Equal<byte>(255, contrast.GetPixel(250, 40).A);
        using Bitmap idle = WheelArtwork.Render(wheel, labels, null, highContrast: false, backdrop);
        Equal(true, Enumerable.Range(234, 32).Any(y => Enumerable.Range(192, 116).Any(x => idle.GetPixel(x, y).R > 180)));
        int emptyX = (int)MathF.Round(250 + wheel.OuterRadius * 0.69f * MathF.Sin(225 * MathF.PI / 180));
        int emptyY = (int)MathF.Round(250 - wheel.OuterRadius * 0.69f * MathF.Cos(225 * MathF.PI / 180));
        Equal(true, Enumerable.Range(emptyY - 2, 5).Any(y => Enumerable.Range(emptyX - 4, 9)
            .Any(x => idle.GetPixel(x, y).R > idle.GetPixel(emptyX, emptyY + 7).R + 30)));
    }

    private static void CheckBackdropBlur()
    {
        using var source = new Bitmap(520, 520);
        using (Graphics graphics = Graphics.FromImage(source))
        {
            graphics.Clear(Color.White);
            graphics.FillRectangle(Brushes.Black, 0, 0, 260, 520);
            graphics.FillRectangle(Brushes.Red, 350, 120, 130, 280);
            for (int x = 30; x < 180; x += 4) { graphics.FillRectangle(Brushes.White, x, 30, 2, 100); }
        }

        using Bitmap blur = FrostedBackdrop.Blur(source);
        Equal(source.Size, blur.Size);
        Equal(true, blur.GetPixel(100, 250).R <= 5);
        Equal(true, blur.GetPixel(310, 250).R >= 245);
        int left = blur.GetPixel(253, 250).R;
        int right = blur.GetPixel(267, 250).R;
        Equal(true, left is > 65 and < 90 && right is > 180 and < 194);
        Color redRegion = blur.GetPixel(417, 250);
        Equal(true, redRegion.R > 250 && redRegion.G < 5 && redRegion.B < 5);
        byte fineDetail = blur.GetPixel(90, 75).R;
        Equal(true, fineDetail is > 105 and < 150);
        Equal(true, Math.Abs(fineDetail - blur.GetPixel(92, 75).R) <= 3);

        var wheel = new WheelGeometry(new Rectangle(Point.Empty, source.Size), 214);
        string[] labels = ["Copy", "Select all", "Paste", "Find", "Undo", "", "Redo", ""];
        using Bitmap composite = WheelArtwork.Render(wheel, labels, null, highContrast: false, blur);
        Equal<byte>(0, composite.GetPixel(10, 10).A);
        Equal<byte>(255, composite.GetPixel(255, 74).A);
        Equal(true, Math.Abs(composite.GetPixel(310, 110).R - composite.GetPixel(210, 110).R) > 22);
    }

    private static void CheckMonitor()
    {
        Rectangle screen = new(-1920, -1080, 1920, 1080);
        WheelGeometry wheel = WheelGeometry.Fit(screen, 144);
        Equal(642f, wheel.OuterRadius * 2);
        Equal(428f, WheelGeometry.Fit(screen, 96).OuterRadius * 2);
        Equal(new Point(-960, -540), wheel.Center);
        Equal<int?>(2, wheel.Select(new Point(-708, -540)));

        Rectangle smallScreen = new(-400, 20, 401, 351);
        WheelGeometry smallWheel = WheelGeometry.Fit(smallScreen, 192);
        Equal(new Point(-200, 195), smallWheel.Center);
        Equal(true, smallScreen.Contains(smallWheel.Bounds));
        Equal(true, smallWheel.OuterRadius * 2 < smallScreen.Height);
        Equal(smallWheel.OuterRadius * 0.36f, smallWheel.InnerRadius);
    }

    private static void CheckButtons()
    {
        var press = new WheelPress();
        foreach (int button in new[] { 4, 5 })
        {
            Equal(PressResult.Open, press.Handle(button, down: true, enabled: true));
            Equal(PressResult.Close, press.Handle(button, down: false, enabled: true));
            Equal(PressResult.PassThrough, press.Handle(button, down: false, enabled: true));
        }
    }

    private static void CheckOverlap()
    {
        var press = new WheelPress();
        Equal(PressResult.Open, press.Handle(5, down: true, enabled: true));
        Equal(PressResult.Consume, press.Handle(4, down: true, enabled: true));
        Equal(PressResult.Consume, press.Handle(4, down: false, enabled: true));
        Equal(PressResult.Consume, press.Handle(4, down: true, enabled: true));
        Equal(PressResult.Close, press.Handle(5, down: false, enabled: true));
        Equal(PressResult.Consume, press.Handle(4, down: false, enabled: true));
    }

    private static void CheckPause()
    {
        var press = new WheelPress();
        Equal(PressResult.PassThrough, press.Handle(4, down: true, enabled: false));
        Equal(PressResult.PassThrough, press.Handle(4, down: false, enabled: true));
        Equal(PressResult.Open, press.Handle(5, down: true, enabled: true));
        press.Cancel();
        Equal(PressResult.Consume, press.Handle(5, down: false, enabled: false));
        Equal(PressResult.Open, press.Handle(5, down: true, enabled: true));
        press.Interrupt();
        Equal(PressResult.Consume, press.Handle(5, down: false, enabled: true));
        Equal(PressResult.Open, press.Handle(5, down: true, enabled: true));
        press.Interrupt();
        Equal(false, press.HasCaptured);
        Equal(PressResult.Open, press.Handle(5, down: true, enabled: true));
    }

    private static void CheckSettings()
    {
        using var temporary = new TempSettings();
        WheelSettings settings = WheelSettings.Load(temporary.Path);
        settings.Wheels[0].Slots[0] = new MouseAction("keys", "Ctrl+K, Ctrl+C");
        settings.Wheels[1].Slots[0] = new MouseAction("open.url", "https://example.com/");
        settings.Wheels[1].Slots[7] = new MouseAction("open.file", @"C:\Tools\some-file.txt");
        WheelSettings.Save(temporary.Path, settings);

        WheelSettings saved = WheelSettings.Load(temporary.Path);
        Equal(new MouseAction("keys", "Ctrl+K, Ctrl+C"), saved.Wheels[0].Slots[0]);
        Equal(new MouseAction("open.url", "https://example.com/"), saved.Wheels[1].Slots[0]);
        Equal(new MouseAction("open.file", @"C:\Tools\some-file.txt"), saved.Wheels[1].Slots[7]);
        Equal<MouseAction?>(null, saved.Wheels[0].ActionAt(null));
        Equal<MouseAction?>(null, saved.Wheels[0].ActionAt(7));
        Equal(new MouseAction("open.file", @"C:\Tools\some-file.txt"), saved.Wheels[1].ActionAt(7));
    }

    private static void CheckInvalidSettings()
    {
        using var temporary = new TempSettings();
        WheelSettings settings = WheelSettings.Load(temporary.Path);
        WheelSettings.Save(temporary.Path, settings);
        string original = File.ReadAllText(temporary.Path);

        foreach (var invalid in new MouseAction[]
        {
            new("keys", "Ctrl+Ctrl+A"), new("open.file", "relative.cmd"),
            new("open.url", "file:///C:/test.cmd"), new("native"), new("copy", "extra"),
        })
        {
            settings.Wheels[1].Slots[0] = invalid;
            Throws<InvalidDataException>(() => WheelSettings.Save(temporary.Path, settings));
            Equal(original, File.ReadAllText(temporary.Path));
        }

        File.WriteAllText(temporary.Path, "{}");
        Throws<JsonException>(() => WheelSettings.Load(temporary.Path));
        Equal("{}", File.ReadAllText(temporary.Path));
        File.WriteAllText(temporary.Path, "{\"Wheels\":null,\"ButtonFour\":{},\"ButtonFive\":{}}");
        Throws<InvalidDataException>(() => WheelSettings.Load(temporary.Path));
    }

    private static void CheckDesktop()
    {
        using var owner = new Form { Text = "MouseWheels overlay test", Size = new Size(300, 160) };
        owner.Show();
        owner.Activate();
        Application.DoEvents();
        nint foreground = GetForegroundWindow();
        if (foreground == 0)
        {
            throw new InvalidOperationException("No foreground window is available on this desktop.");
        }

        using var overlay = new WheelOverlay(animationsEnabled: false);
        foreach (Screen screen in Screen.AllScreens)
        {
            WheelGeometry wheel = overlay.Open(screen.Bounds, WheelSettings.Defaults().Wheels[0].Slots);
            Application.DoEvents();
            Equal(true, IsWindowVisible(overlay.Handle));
            Equal(foreground, GetForegroundWindow());
            Equal(true, GetWindowRect(overlay.Handle, out RectangleEdges actual));
            Equal(wheel.Bounds, Rectangle.FromLTRB(actual.Left, actual.Top, actual.Right, actual.Bottom));
            Equal(new Point(screen.Bounds.Left + screen.Bounds.Width / 2, screen.Bounds.Top + screen.Bounds.Height / 2), wheel.Center);
            overlay.Highlight(2);
            Equal(foreground, GetForegroundWindow());
            overlay.Hide();
            Equal(false, IsWindowVisible(overlay.Handle));
        }
        Console.WriteLine($"  Windows reported {Screen.AllScreens.Length} display(s).");
    }

    private static async Task CheckAnimatedOverlay()
    {
        using var overlay = new WheelOverlay(animationsEnabled: true);
        Rectangle screen = Screen.FromPoint(Cursor.Position).Bounds;
        var toolbar = WheelSettings.Defaults().Wheels[0].Slots;
        nint originalForeground = GetForegroundWindow();
        overlay.Open(screen, toolbar);
        Equal(true, IsWindowVisible(overlay.Handle));
        overlay.Highlight(0);
        await Task.Delay(85);
        overlay.Highlight(2);
        overlay.FadeOut(2);
        Equal(true, IsWindowVisible(overlay.Handle));

        WheelGeometry reopened = overlay.Open(screen, toolbar);
        await Task.Delay(260);
        Equal(true, IsWindowVisible(overlay.Handle));
        Equal(false, WindowFromPoint(reopened.Center) == overlay.Handle);
        Equal(originalForeground, GetForegroundWindow());
        overlay.FadeOut(null);
        var timeout = System.Diagnostics.Stopwatch.StartNew();
        while (IsWindowVisible(overlay.Handle) && timeout.ElapsedMilliseconds < 1200)
        {
            await Task.Delay(16);
        }
        Equal(false, IsWindowVisible(overlay.Handle));
    }

    private static async Task CheckWheelReopensAboveTopmostWindow()
    {
        const uint showWithoutMovingOrActivating = 0x0053;
        Rectangle screen = Screen.FromPoint(Cursor.Position).Bounds;
        using var cover = new Form
        {
            TopMost = true, StartPosition = FormStartPosition.Manual, FormBorderStyle = FormBorderStyle.None,
            ShowInTaskbar = false, Bounds = screen,
        };
        cover.Show();
        FocusTestWindow(cover.Handle);
        await WaitFor(() => GetForegroundWindow() == cover.Handle);
        var slots = WheelSettings.Defaults().Wheels[0].Slots;

        foreach (bool glass in new[] { false, true })
        {
            using var overlay = new WheelOverlay(animationsEnabled: true, transparencyEffectsEnabled: glass);
            WheelGeometry wheel = overlay.Open(screen, slots);
            Equal(true, IsAbove(overlay.Handle, cover.Handle));
            Point east = new(wheel.Center.X + (int)((wheel.InnerRadius + wheel.OuterRadius) / 2), wheel.Center.Y);
            await WaitFor(() => overlay.Select(east) == 2);
            overlay.FadeOut(null);
            Equal(true, SetWindowPos(cover.Handle, new nint(-1), 0, 0, 0, 0, showWithoutMovingOrActivating));
            Equal(true, IsAbove(cover.Handle, overlay.Handle));

            overlay.Open(screen, slots);
            if (!IsAbove(overlay.Handle, cover.Handle))
            {
                throw new InvalidOperationException($"The reopened wheel is behind the cover window (glass: {glass}).");
            }
            await WaitFor(() => overlay.Select(east) == 2);
            nint pointer = WindowFromPoint(east);
            Equal(true, IsAbove(pointer, overlay.Handle));
            Equal(cover.Handle, GetForegroundWindow());
        }
    }

    private static bool IsWheelAbove(WheelApplication app, nint lower)
    {
        const System.Reflection.BindingFlags fields = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        var overlay = (WheelOverlay)typeof(WheelApplication).GetField("overlay", fields)!.GetValue(app)!;
        return IsAbove(overlay.Handle, lower);
    }

    private static bool IsAbove(nint window, nint lower)
    {
        const uint previousWindow = 3;
        for (nint above = GetWindow(lower, previousWindow); above != 0; above = GetWindow(above, previousWindow))
        {
            if (above == window) { return true; }
        }
        return false;
    }

    private static async Task CheckWheelCursor()
    {
        Point previousPointer = Cursor.Position;
        Rectangle screen = Screen.FromPoint(previousPointer).Bounds;
        using var underlay = new Form
        {
            TopMost = true, StartPosition = FormStartPosition.Manual, FormBorderStyle = FormBorderStyle.None,
            ShowInTaskbar = false, Bounds = new Rectangle(screen.Left + screen.Width / 2 - 420, screen.Top + screen.Height / 2 - 420, 840, 840),
            Cursor = Cursors.IBeam,
        };
        underlay.Show();
        FocusTestWindow(underlay.Handle);
        await WaitFor(() => GetForegroundWindow() == underlay.Handle);

        using var overlay = new WheelOverlay(animationsEnabled: false);
        var actions = WheelSettings.Defaults().Wheels[0].Slots;
        var wheel = overlay.Open(screen, actions);
        await WaitFor(() => overlay.Select(new Point(wheel.Center.X + (int)(wheel.OuterRadius * 0.8f), wheel.Center.Y)) == 2);
        int radius = (int)((wheel.InnerRadius + wheel.OuterRadius) / 2);
        Point Offset(double direction) => new(wheel.Center.X + (int)Math.Round(radius * Math.Sin(direction * Math.PI / 180)),
            wheel.Center.Y - (int)Math.Round(radius * Math.Cos(direction * Math.PI / 180)));
        Point assigned = Offset(90), empty = Offset(315), gap = Offset(22.5);
        try
        {
            CheckSelectionMatchesCursorRegion(overlay, wheel, WindowFromPoint(assigned));
            foreach (Point point in new[] { wheel.Center, gap, empty })
            {
                Cursor.Position = point;
                Equal(underlay.Handle, WindowFromPoint(point));
                await WaitFor(() => CurrentCursor() == Cursors.IBeam.Handle);
            }

            Cursor.Position = assigned;
            Equal<int?>(2, overlay.Select(assigned));
            Equal(false, WindowFromPoint(assigned) == underlay.Handle);
            await WaitFor(() => CurrentCursor() == Cursors.Hand.Handle);
            Equal(underlay.Handle, GetForegroundWindow());

            overlay.FadeOut(2);
            Equal(underlay.Handle, WindowFromPoint(assigned));
            Equal<int?>(2, wheel.Select(Cursor.Position));
            await WaitFor(() => CurrentCursor() == Cursors.IBeam.Handle);
        }
        finally { Cursor.Position = previousPointer; }
    }

    private static void CheckSelectionMatchesCursorRegion(WheelOverlay overlay, WheelGeometry wheel, nint pointerWindow)
    {
        nint region = CreateRectRgn(0, 0, 0, 0);
        if (region == 0) { throw new InvalidOperationException("Could not allocate the test region."); }
        try
        {
            Equal(true, GetWindowRgn(pointerWindow, region) > 1);
            for (int y = 0; y < wheel.Bounds.Height; y++)
            {
                for (int x = 0; x < wheel.Bounds.Width; x++)
                {
                    Point point = new(wheel.Bounds.Left + x, wheel.Bounds.Top + y);
                    bool hasHand = PtInRegion(region, x, y);
                    int? selected = overlay.Select(point);
                    if (hasHand != selected.HasValue)
                    {
                        throw new InvalidOperationException($"Point {point}: hand={hasHand}, selection={selected?.ToString() ?? "none"}.");
                    }
                }
            }
        }
        finally { DeleteObject(region); }
    }

    private static async Task CheckReopenedBackdrop()
    {
        Rectangle screen = Screen.FromPoint(Cursor.Position).Bounds;
        Point center = new(screen.Left + screen.Width / 2, screen.Top + screen.Height / 2);
        using var underlay = new Form
        {
            TopMost = true, StartPosition = FormStartPosition.Manual, FormBorderStyle = FormBorderStyle.None,
            ShowInTaskbar = false, Bounds = new Rectangle(center.X - 440, center.Y - 440, 880, 880), BackColor = Color.Red,
        };
        underlay.Show();
        underlay.Refresh();
        await Task.Yield();
        DwmFlush();
        using var overlay = new WheelOverlay(animationsEnabled: true, transparencyEffectsEnabled: true);
        var toolbar = WheelSettings.Defaults().Wheels[0].Slots;
        const System.Reflection.BindingFlags privateInstance = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        var backdrop = typeof(WheelOverlay).GetField("backdrop", privateInstance)!;
        var frame = typeof(WheelOverlay).GetField("presentedFrame", privateInstance)!;
        WheelFrame PresentedFrame() => (WheelFrame)frame.GetValue(overlay)!;
        Color BackdropCenter()
        {
            var bitmap = (Bitmap)backdrop.GetValue(overlay)!;
            return bitmap.GetPixel(bitmap.Width / 2, bitmap.Height / 2);
        }

        overlay.Open(screen, toolbar);
        await WaitFor(() => PresentedFrame().Opacity >= 0.9f);
        Equal(Color.Red.ToArgb(), BackdropCenter().ToArgb());
        overlay.FadeOut(null);
        WheelFrame beforeReopen = PresentedFrame();
        underlay.BackColor = Color.Blue;
        underlay.Refresh();
        DwmFlush();

        overlay.Open(screen, toolbar);
        Equal(Color.Blue.ToArgb(), BackdropCenter().ToArgb());
        Equal(beforeReopen.Scale, PresentedFrame().Scale);
        Equal(beforeReopen.Opacity, PresentedFrame().Opacity);
    }

    private static async Task CheckBackdropPositionDuringZoom()
    {
        Rectangle screen = Screen.FromPoint(Cursor.Position).Bounds;
        Point center = new(screen.Left + screen.Width / 2, screen.Top + screen.Height / 2);
        const int extent = 900;
        using var underlay = new Form
        {
            TopMost = true, StartPosition = FormStartPosition.Manual, FormBorderStyle = FormBorderStyle.None,
            ShowInTaskbar = false, Bounds = new Rectangle(center.X - extent / 2, center.Y - extent / 2, extent, extent),
            BackColor = Color.Red,
        };
        underlay.Show();
        await Task.Yield();
        using var overlay = new WheelOverlay(animationsEnabled: true, transparencyEffectsEnabled: true);
        var slots = WheelDefinition.Empty("Glass test").Slots;
        WheelGeometry wheel = overlay.Open(screen, slots);
        overlay.Hide();

        int boundary = underlay.ClientSize.Width / 2 + (int)(wheel.OuterRadius * 0.45f);
        underlay.Paint += (_, e) => e.Graphics.FillRectangle(Brushes.Blue, boundary, 0,
            underlay.ClientSize.Width - boundary, underlay.ClientSize.Height);
        underlay.Refresh();
        DwmFlush();
        overlay.Open(screen, slots);

        const System.Reflection.BindingFlags privateInstance = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        var motion = (WheelMotion)typeof(WheelOverlay).GetField("motion", privateInstance)!.GetValue(overlay)!;
        var paint = typeof(WheelOverlay).GetMethod("Paint", privateInstance)!;
        int y = center.Y - (int)(wheel.OuterRadius * 0.10f);
        int redX = center.X + (int)(wheel.OuterRadius * 0.35f);
        int blueX = center.X + (int)(wheel.OuterRadius * 0.60f);
        using var row = new Bitmap(blueX - redX + 1, 1);
        foreach (float scale in new[] { 1f, 0.70f, 1.10f })
        {
            paint.Invoke(overlay, [motion, new WheelFrame(1f, scale, true)]);
            DwmFlush();
            using (Graphics graphics = Graphics.FromImage(row))
            {
                graphics.CopyFromScreen(new Point(redX, y), Point.Empty, row.Size);
            }
            Color red = row.GetPixel(0, 0), blue = row.GetPixel(row.Width - 1, 0);
            if (red.R - red.B <= 40 || blue.B - blue.R <= 40)
            {
                throw new InvalidOperationException($"Glass did not line up with the desktop at scale {scale:F2}. Red side {red}, blue side {blue}.");
            }
        }
    }

    private static nint CurrentCursor()
    {
        var info = new CursorInfo { Size = (uint)Marshal.SizeOf<CursorInfo>() };
        return GetCursorInfo(ref info) ? info.Cursor : 0;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct CursorInfo
    {
        public uint Size, Flags;
        public nint Cursor;
        public Point Position;
    }

    private static void CheckMalformedStartup()
    {
        using var temporary = new TempSettings();
        const string invalid = "{\"Wheels\":null,\"ButtonFour\":{},\"ButtonFive\":{}}";
        File.WriteAllText(temporary.Path, invalid);
        using var app = new WheelApplication(temporary.Path, (_, _) => throw new InvalidOperationException("Unexpected action."));
        Equal(false, app.HandleButton(4, down: true, Point.Empty));
        Equal(false, app.HandleButton(4, down: false, Point.Empty));
        Equal(invalid, File.ReadAllText(temporary.Path));
    }

    private static async Task CheckColdStart(bool hotkeyInput)
    {
        using var temporary = new TempSettings();
        WheelSettings defaults = WheelSettings.Defaults();
        ShortcutKeyboard.KeyboardInput[] sequence = [];
        if (hotkeyInput)
        {
            Shortcut chord = FindAvailableTestHotkey();
            defaults.Wheels[0] = defaults.Wheels[0] with { Hotkey = ActionCatalog.FormatKeys([chord]) };
            sequence = ShortcutKeyboard.BuildInput(chord, ShortcutModifiers.None);
        }
        WheelSettings.Save(temporary.Path, defaults);
        var commands = new List<MouseAction>();
        using var app = new WheelApplication(temporary.Path, (action, _) => { commands.Add(action); return true; }, startInTray: true);
        const System.Reflection.BindingFlags fields = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        var settings = (SettingsWindow)typeof(WheelApplication).GetField("settingsWindow", fields)!.GetValue(app)!;
        var overlay = (WheelOverlay)typeof(WheelApplication).GetField("overlay", fields)!.GetValue(app)!;
        var tray = (NotifyIcon)typeof(WheelApplication).GetField("tray", fields)!.GetValue(app)!;
        var frame = typeof(WheelOverlay).GetField("presentedFrame", fields)!;
        WheelFrame PresentedFrame() => (WheelFrame)frame.GetValue(overlay)!;
        Point original = Cursor.Position;
        var screen = Screen.FromPoint(original).Bounds;
        var center = new Point(screen.Left + screen.Width / 2, screen.Top + screen.Height / 2);
        try
        {
            await Task.Delay(300);
            foreach (bool afterSettings in new[] { false, true })
            {
                if (afterSettings)
                {
                    tray.ContextMenuStrip!.Items.OfType<ToolStripMenuItem>().Single(item => item.Text == "Settings").PerformClick();
                    await Task.Delay(250);
                    settings.AppWindow.Hide();
                    await Task.Delay(250);
                }
                Equal(false, settings.AppWindow.IsVisible);
                foreach (int button in hotkeyInput ? new[] { 0, 4, 5 } : new[] { 4, 5 })
                {
                    bool keyboard = button == 0;
                    nint foreground = GetForegroundWindow();
                    Cursor.Position = new Point(screen.Left + 30, screen.Top + 30);
                    string trigger = keyboard ? "Hotkey" : $"Button {button}";
                    string scenario = $"{trigger} {(afterSettings ? "after" : "before")} opening Settings";
                    try
                    {
                        if (keyboard) { SendTestKeys(sequence[..3]); }
                        else
                        {
                            Equal(true, app.HandleButton(button, true, Cursor.Position));
                            // Resume immediately after the queued open, before the animation timer ticks.
                            await Task.Yield();
                            Equal(center, Cursor.Position);
                            if (PresentedFrame().Opacity == 0)
                            {
                                throw new InvalidOperationException($"{scenario}: pointer centered on a fully transparent wheel.");
                            }
                        }
                        await WaitFor(() => IsWindowVisible(overlay.Handle), () => $"Wheel did not open: {scenario}");
                        Equal(center, Cursor.Position);
                        await WaitFor(() => PresentedFrame().Opacity == 1f && !PresentedFrame().IsAnimating,
                            () => $"{scenario}: incomplete frame {PresentedFrame()}");
                        Equal(true, IsWindowVisible(overlay.Handle));
                        Equal(foreground, GetForegroundWindow());
                        Equal(false, settings.AppWindow.IsVisible);
                        var geometry = (WheelGeometry)typeof(WheelOverlay).GetField("wheel", fields)!.GetValue(overlay)!;
                        Equal(center, geometry.Center);
                        Equal<int?>(2, overlay.Select(new Point(center.X + (int)(geometry.OuterRadius * 0.7), center.Y)));
                    }
                    finally
                    {
                        Cursor.Position = center;
                        if (keyboard) { SendTestKeys(sequence[3..]); }
                        else { app.HandleButton(button, false, center); }
                    }
                    await WaitFor(() => !IsWindowVisible(overlay.Handle), () => $"Wheel did not hide: {scenario}");
                    Equal(0, commands.Count);
                    Console.WriteLine($"PASS {scenario} shows the wheel and keeps the original focus");
                }
            }
        }
        finally { Cursor.Position = original; }
    }

    private static void CheckTrayStartup()
    {
        using var temporary = new TempSettings();
        using var app = new WheelApplication(temporary.Path, (_, _) => true, startInTray: true);
        const System.Reflection.BindingFlags fields = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        var settings = (SettingsWindow)typeof(WheelApplication).GetField("settingsWindow", fields)!.GetValue(app)!;
        var tray = (NotifyIcon)typeof(WheelApplication).GetField("tray", fields)!.GetValue(app)!;

        Equal(false, settings.AppWindow.IsVisible);
        Equal(true, tray.Visible);
        tray.ContextMenuStrip!.Items.OfType<ToolStripMenuItem>().Single(item => item.Text == "Settings").PerformClick();
        Equal(true, settings.AppWindow.IsVisible);
    }

    private static async Task CheckDesktopBackdrop()
    {
        Rectangle screen = Screen.FromPoint(Cursor.Position).Bounds;
        using var sample = new Form
        {
            Text = "MouseWheels backdrop test",
            StartPosition = FormStartPosition.Manual,
            Bounds = new Rectangle(screen.Left + (screen.Width - 400) / 2, screen.Top + (screen.Height - 260) / 2, 400, 260),
            FormBorderStyle = FormBorderStyle.None,
            ShowInTaskbar = false,
            TopMost = true,
            BackColor = Color.White,
        };
        sample.Paint += (_, e) => e.Graphics.FillRectangle(Brushes.Black, 0, 0, sample.ClientSize.Width / 2, sample.ClientSize.Height);
        sample.Show();
        sample.Refresh();
        Application.DoEvents();
        DwmFlush();

        Rectangle source = sample.RectangleToScreen(sample.ClientRectangle);
        using Bitmap blur = FrostedBackdrop.Capture(source) ?? throw new InvalidOperationException("Cannot capture the test window.");
        int center = blur.Width / 2, y = blur.Height / 2;
        Equal(true, blur.GetPixel(30, y).R <= 10);
        Equal(true, blur.GetPixel(blur.Width - 30, y).R >= 245);
        Equal(true, blur.GetPixel(center - 5, y).R is > 20 and < 128);
        Equal(true, blur.GetPixel(center + 5, y).R is > 128 and < 235);

        var empty = Enumerable.Repeat(new MouseAction("none"), WheelGeometry.SlotCount).ToArray();
        async Task<int> ContrastWith(bool transparencyEffects)
        {
            using var overlay = new WheelOverlay(animationsEnabled: false, transparencyEffectsEnabled: transparencyEffects);
            WheelGeometry geometry = overlay.Open(screen, empty);
            await Task.Delay(130);
            DwmFlush();
            using var row = new Bitmap(191, 1);
            using (Graphics graphics = Graphics.FromImage(row))
            {
                graphics.CopyFromScreen(new Point(geometry.Center.X - 95, geometry.Center.Y - 55), Point.Empty, row.Size);
            }
            return Math.Abs(row.GetPixel(0, 0).R - row.GetPixel(row.Width - 1, 0).R);
        }

        int coloredDifference = await ContrastWith(true);
        int opaqueDifference = await ContrastWith(false);
        Equal(true, coloredDifference > 180);
        Equal(true, opaqueDifference < 5);
    }

    private static async Task CheckSettingsPages(bool checkRecording)
    {
        WheelSettings source = WheelSettings.Defaults();
        source.Wheels[0].Slots[0] = new MouseAction("keys", "Ctrl+C");
        WheelSettings? saved = null;
        var settings = new SettingsWindow(source, draft => { saved = draft; return null; }, editable: true);
        try
        {
            settings.Activate();
            await Task.Yield();
            settings.Content.UpdateLayout();
            Ui.DependencyObject[] controls = Descendants(settings.Content).ToArray();
            UiControls.SelectorBar buttons = controls.OfType<UiControls.SelectorBar>().Single();
            var argument = controls.OfType<UiControls.TextBox>().Single(box => AutomationProperties.GetName(box) == "Up command details");
            var name = controls.OfType<UiControls.TextBox>().Single(box => AutomationProperties.GetName(box) == "Up name");
            var icon = controls.OfType<UiControls.TextBox>().Single(box => AutomationProperties.GetName(box) == "Up icon");
            var editingName = controls.OfType<UiControls.TextBox>().Single(box => AutomationProperties.GetName(box) == "Wheel name");
            var hotkey = controls.OfType<UiControls.TextBox>().Single(box => AutomationProperties.GetName(box) == "Wheel keyboard hotkey");
            Equal(true, IsShown(name, settings.Content));
            Equal(true, IsShown(icon, settings.Content));
            Equal(true, IsShown(hotkey, settings.Content));
            name.Text = "คลิปบอร์ด";
            icon.Text = "📋";
            hotkey.Text = "Win+Alt+Z";
            Equal(true, IsShown(argument, settings.Content));
            var record = controls.OfType<UiControls.Button>().Single(button => AutomationProperties.GetName(button) == "Record key sequence for Up");
            Equal(true, IsShown(record, settings.Content));
            if (GetForegroundWindow() == WinRT.Interop.WindowNative.GetWindowHandle(settings))
            {
                var recorder = (IInvokeProvider)new ButtonAutomationPeer(record).GetPattern(PatternInterface.Invoke);
                recorder.Invoke();
                await Task.Yield();
                Equal(true, settings.IsRecording);
                Equal("Done recording key sequence for Up", AutomationProperties.GetName(record));
                recorder.Invoke();
                await Task.Yield();
                Equal(false, settings.IsRecording);
                Equal("Ctrl+C", argument.Text);
                recorder.Invoke();
                await Task.Yield();
                Equal(true, settings.IsRecording);
                var differentCommand = controls.OfType<UiControls.ComboBox>()
                    .Single(combo => AutomationProperties.GetName(combo) == "Right command");
                Equal(true, differentCommand.Focus(Ui.FocusState.Programmatic));
                await Task.Yield();
                Equal(false, settings.IsRecording);
                Equal("Ctrl+C", argument.Text);
                Console.WriteLine("  Record/Done and switching focus ran with the settings window foreground.");
            }
            if (checkRecording)
            {
                nint settingsHandle = WinRT.Interop.WindowNative.GetWindowHandle(settings);
                FocusTestWindow(settingsHandle);
                await WaitFor(() => GetForegroundWindow() == settingsHandle);
                var recordHotkey = controls.OfType<UiControls.Button>().Single(button =>
                    AutomationProperties.GetName(button) == "Record keyboard hotkey for wheel");
                var invokeHotkeyRecord = (IInvokeProvider)new ButtonAutomationPeer(recordHotkey).GetPattern(PatternInterface.Invoke);
                invokeHotkeyRecord.Invoke();
                await WaitFor(() => settings.IsRecording);
                Equal("Done recording keyboard hotkey for wheel", AutomationProperties.GetName(recordHotkey));
                invokeHotkeyRecord.Invoke();
                await WaitFor(() => !settings.IsRecording);
                Equal("Win+Alt+Z", hotkey.Text);
            }
            editingName.Text = "Editing draft";
            argument.Text = "Ctrl+Shift+C";
            var wheelList = controls.OfType<UiControls.ComboBox>().Single(combo => AutomationProperties.GetName(combo) == "Wheel set");
            object[] wheelChoices = wheelList.Items.ToArray();
            wheelList.SelectedIndex = 1;
            await Task.Yield();
            settings.Content.UpdateLayout();
            Equal(true, ReferenceEquals(wheelChoices[0], wheelList.Items[0]));
            Equal(true, ReferenceEquals(wheelChoices[1], wheelList.SelectedItem));
            Equal("Editing draft", ((UiControls.ComboBoxItem)wheelChoices[0]).Content);
            var otherCommand = Descendants(settings.Content).OfType<UiControls.ComboBox>()
                .Single(combo => AutomationProperties.GetName(combo) == "Up command");
            var mediaName = Descendants(settings.Content).OfType<UiControls.TextBox>()
                .Single(box => AutomationProperties.GetName(box) == "Wheel name");
            mediaName.Text = "Media draft";
            Equal(false, IsShown(argument, settings.Content));
            Equal(true, IsShown(otherCommand, settings.Content));
            otherCommand.SelectedItem = otherCommand.Items.Single(option => Equals(option, "Mute / unmute"));
            wheelList.SelectedIndex = 0;
            await Task.Yield();
            settings.Content.UpdateLayout();
            var restored = Descendants(settings.Content).OfType<UiControls.TextBox>()
                .Single(box => AutomationProperties.GetName(box) == "Up command details");
            Equal("Ctrl+Shift+C", restored.Text);
            Equal(true, ReferenceEquals(wheelChoices[0], wheelList.SelectedItem));
            Equal(true, ReferenceEquals(wheelChoices[1], wheelList.Items[1]));
            Equal("Media draft", ((UiControls.ComboBoxItem)wheelChoices[1]).Content);
            var restoredFields = Descendants(settings.Content).OfType<UiControls.TextBox>().ToArray();
            Equal("Editing draft", restoredFields.Single(box => AutomationProperties.GetName(box) == "Wheel name").Text);
            Equal("Win+Alt+Z", restoredFields.Single(box => AutomationProperties.GetName(box) == "Wheel keyboard hotkey").Text);
            await InvokeButton(controls.OfType<UiControls.Button>().Single(button => Equals(button.Content, "New wheel")));
            settings.Content.UpdateLayout();
            Equal(3, wheelList.Items.Count);
            var newWheelName = Descendants(settings.Content).OfType<UiControls.TextBox>().Single(box => AutomationProperties.GetName(box) == "Wheel name");
            newWheelName.Text = "Browsing";
            var newHotkey = Descendants(settings.Content).OfType<UiControls.TextBox>().Single(box => AutomationProperties.GetName(box) == "Wheel keyboard hotkey");
            newHotkey.Text = "Ctrl+Shift+F11";

            buttons.SelectedItem = buttons.Items[1];
            await Task.Yield();
            settings.Content.UpdateLayout();
            var mouseControls = Descendants(settings.Content).OfType<UiControls.ComboBox>().ToArray();
            mouseControls.Single(box => AutomationProperties.GetName(box) == "Button 4 behavior").SelectedIndex = 0;
            mouseControls.Single(box => AutomationProperties.GetName(box) == "Button 5 behavior").SelectedIndex = 2;
            var direct = mouseControls.Single(box => AutomationProperties.GetName(box) == "Button 5 direct command");
            direct.SelectedItem = direct.Items.Single(option => Equals(option, "Copy"));

            await InvokeButton(controls.OfType<UiControls.Button>().Single(button => Equals(button.Content, "Save changes")));
            Equal(new MouseAction("keys", "Ctrl+Shift+C", "คลิปบอร์ด", "📋"), saved?.Wheels[0].Slots[0]);
            Equal("Editing draft", saved?.Wheels[0].Name);
            Equal("Win+Alt+Z", saved?.Wheels[0].Hotkey);
            Equal("Media draft", saved?.Wheels[1].Name);
            Equal(new MouseAction("volume.mute"), saved?.Wheels[1].Slots[0]);
            Equal("Browsing", saved?.Wheels[2].Name);
            Equal("Ctrl+Shift+F11", saved?.Wheels[2].Hotkey);
            Equal(new MouseBinding(), saved?.ButtonFour);
            Equal(new MouseBinding(MouseBindingMode.Action, Action: new MouseAction("copy")), saved?.ButtonFive);

            mouseControls.Single(box => AutomationProperties.GetName(box) == "Button 4 behavior").SelectedIndex = 1;
            mouseControls.Single(box => AutomationProperties.GetName(box) == "Button 4 wheel").SelectedIndex = 2;
            await InvokeButton(controls.OfType<UiControls.Button>().Single(button => Equals(button.Content, "Save changes")));
            Equal(saved?.Wheels[2].Id, saved?.ButtonFour.WheelId);
            buttons.SelectedItem = buttons.Items[0];
            await Task.Yield();
            wheelList.SelectedIndex = 2;
            await InvokeButton(controls.OfType<UiControls.Button>().Single(button => Equals(button.Content, "Remove wheel")));
            Equal(2, wheelList.Items.Count);
            await InvokeButton(controls.OfType<UiControls.Button>().Single(button => Equals(button.Content, "Save changes")));
            Equal(2, saved?.Wheels.Length);
            Equal(new MouseBinding(), saved?.ButtonFour);
            Equal(new MouseBinding(MouseBindingMode.Action, Action: new MouseAction("copy")), saved?.ButtonFive);
        }
finally { settings.Close(); }
    }

    private static IEnumerable<Ui.DependencyObject> Descendants(Ui.DependencyObject parent)
    {
        for (int index = 0; index < VisualTreeHelper.GetChildrenCount(parent); index++)
        {
            Ui.DependencyObject child = VisualTreeHelper.GetChild(parent, index);
            yield return child;
            foreach (Ui.DependencyObject nested in Descendants(child)) { yield return nested; }
        }
    }

    private static async Task InvokeButton(UiControls.Button button)
    {
        ((IInvokeProvider)new ButtonAutomationPeer(button).GetPattern(PatternInterface.Invoke)).Invoke();
        await Task.Yield();
    }

    private static async Task CheckDirectButton()
    {
        using var temp = new TempSettings();
        var command = new MouseAction("keys", "Ctrl+K, Ctrl+C");
        WheelSettings.Save(temp.Path, new WheelSettings
        {
            Wheels = [], ButtonFour = new(), ButtonFive = new(MouseBindingMode.Action, Action: command),
        });
        var dispatched = new List<MouseAction>();
        using var app = new WheelApplication(temp.Path, (action, _) => { dispatched.Add(action); return true; });
        await Task.Yield();
        Point origin = Cursor.Position;
        Equal(false, app.HandleButton(4, true, origin));
        Equal(false, app.HandleButton(4, false, origin));
        Equal(true, app.HandleButton(5, true, origin));
        await Task.Yield();
        Equal(0, dispatched.Count);
        Equal(true, app.HandleButton(5, false, origin));
        await Task.Yield();
        Equal(command, dispatched.Single());
        Equal(false, app.HandleButton(5, false, origin));
    }

    private static bool IsShown(Ui.DependencyObject item, Ui.DependencyObject root)
    {
        for (Ui.DependencyObject? current = item; current != null; current = VisualTreeHelper.GetParent(current))
        {
            if (current is Ui.UIElement { Visibility: Ui.Visibility.Collapsed }) { return false; }
            if (Equals(current, root)) { return true; }
        }
        return false;
    }

    private static async Task CheckSettingsFooter()
    {
        const string error = "Could not save settings. Access is denied by Windows. Check that the current Windows account can edit the settings file, then try saving again.";
        var settings = new SettingsWindow(WheelSettings.Defaults(), _ => null, editable: true);
        try
        {
            settings.AppWindow.Resize(new Windows.Graphics.SizeInt32(670, 490));
            settings.SetStatus(error);
            settings.Activate();
            await Task.Yield();
            var content = (Ui.FrameworkElement)settings.Content;
            content.UpdateLayout();
            Ui.DependencyObject[] controls = Descendants(content).ToArray();
            var status = controls.OfType<UiControls.TextBlock>().Single(label => label.Text == error);
            var save = controls.OfType<UiControls.Button>().Single(button => Equals(button.Content, "Save changes"));
            var saveBounds = save.TransformToVisual(content).TransformBounds(new Windows.Foundation.Rect(0, 0, save.ActualWidth, save.ActualHeight));
            Equal(true, status.ActualHeight > status.FontSize);
            Equal(true, saveBounds.Right <= content.ActualWidth && saveBounds.Bottom <= content.ActualHeight);
        }
        finally { settings.Close(); }
    }

    private static async Task CheckWheelWorkflow()
    {
        using var temporary = new TempSettings();
        WheelSettings settings = WheelSettings.Defaults();
        settings.Wheels[0].Slots[2] = new MouseAction("keys", "A");
        settings.Wheels[1].Slots[2] = new MouseAction("keys", "B");
        WheelSettings.Save(temporary.Path, settings);

        Point originalPointer = Cursor.Position;
        var actions = new List<MouseAction>();
        Rectangle screen = Screen.FromPoint(originalPointer).Bounds;
        using var app = new WheelApplication(temporary.Path, (action, _) => { actions.Add(action); return true; }, startInTray: true);
        using var target = new Form
        {
            Text = "MouseWheels side button test", TopMost = true, StartPosition = FormStartPosition.Manual,
            Bounds = new Rectangle(screen.Left + screen.Width / 2 - 400, screen.Top + screen.Height / 2 - 300, 800, 600),
        };
        target.Show();
        nint foreground = target.Handle;
        using var cover = new Form
        {
            TopMost = true, ShowInTaskbar = false, StartPosition = FormStartPosition.Manual,
            FormBorderStyle = FormBorderStyle.None, Bounds = target.Bounds,
        };
        nint coverHandle = cover.Handle;
        const uint showWithoutMovingOrActivating = 0x0053;
        using var measurement = new WheelOverlay(animationsEnabled: false);
        WheelGeometry wheel = measurement.Open(screen, settings.Wheels[0].Slots);
        measurement.Hide();
        Point origin = new(screen.Left + 30, screen.Top + 30);
        double radius = (wheel.InnerRadius + wheel.OuterRadius) / 2;
        Point At(double direction) => new(wheel.Center.X + (int)Math.Round(radius * Math.Sin(direction * Math.PI / 180)),
            wheel.Center.Y - (int)Math.Round(radius * Math.Cos(direction * Math.PI / 180)));
        Point east = At(90);
        FocusTestWindow(foreground);
        await WaitFor(() => GetForegroundWindow() == foreground);

        try
        {
            foreach (int button in new[] { 4, 5 })
            {
                Cursor.Position = origin;
                Equal(true, app.HandleButton(button, down: true, origin));
                await WaitFor(() => Cursor.Position == wheel.Center);
                Equal(true, IsWheelAbove(app, target.Handle));
                Equal(foreground, GetForegroundWindow());
                await Task.Delay(525);
                Equal(true, SetWindowPos(coverHandle, new nint(-1), 0, 0, 0, 0, showWithoutMovingOrActivating));
                Equal(false, IsWheelAbove(app, coverHandle));
                await WaitFor(() => IsWheelAbove(app, coverHandle) && IsAbove(WindowFromPoint(east), coverHandle),
                    () => "The held wheel and hand region stayed behind a window raised after the opening animation.");
                Equal(foreground, GetForegroundWindow());
                Cursor.Position = east;
                Equal(true, app.HandleButton(button, down: false, east));
                await WaitFor(() => actions.Count == button - 3);
                Equal(east, Cursor.Position);
            }
            Equal(2, actions.Count);
            Equal(new MouseAction("keys", "A"), actions[0]);
            Equal(new MouseAction("keys", "B"), actions[1]);

            // Release before the next tick, with a cover above both windows or just the artwork.
            foreach (bool belowPointer in new[] { false, true })
            {
                Cursor.Position = origin;
                Equal(true, app.HandleButton(4, true, origin));
                await WaitFor(() => Cursor.Position == wheel.Center);
                await Task.Delay(525);
                Cursor.Position = east;
                nint pointer = WindowFromPoint(east);
                Equal(true, SetWindowPos(coverHandle, belowPointer ? pointer : new nint(-1), 0, 0, 0, 0, showWithoutMovingOrActivating));
                Equal(false, IsWheelAbove(app, coverHandle));
                Equal(belowPointer ? pointer : coverHandle, WindowFromPoint(east));
                Equal(foreground, GetForegroundWindow());
                Equal(true, app.HandleButton(4, false, east));
                await Task.Yield();
                Equal(2, actions.Count);
            }

            // Covering another part of the wheel must not block an exposed command.
            Cursor.Position = origin;
            Equal(true, app.HandleButton(4, true, origin));
            await WaitFor(() => Cursor.Position == wheel.Center);
            await Task.Delay(525);
            Cursor.Position = east;
            const uint showWithoutActivating = 0x0050;
            Equal(true, SetWindowPos(coverHandle, new nint(-1), wheel.Center.X - 100, wheel.Center.Y - 50,
                100, 100, showWithoutActivating));
            Equal(coverHandle, WindowFromPoint(new Point(wheel.Center.X - 10, wheel.Center.Y)));
            Equal(true, app.HandleButton(4, false, east));
            await WaitFor(() => actions.Count == 3);
            Equal(new MouseAction("keys", "A"), actions[2]);

            foreach (Point cancel in new[] { wheel.Center, At(22.5), At(315), origin })
            {
                Cursor.Position = origin;
                Equal(true, app.HandleButton(4, down: true, origin));
                await WaitFor(() => Cursor.Position == wheel.Center);
                await Task.Delay(115);
                Cursor.Position = cancel;
                Equal(true, app.HandleButton(4, down: false, cancel));
                await Task.Yield();
                Equal(cancel, Cursor.Position);
                Equal(3, actions.Count);
            }

            Cursor.Position = origin;
            Equal(true, app.HandleButton(5, down: true, origin));
            Equal(true, app.HandleButton(5, down: false, east));
            await Task.Yield();
            Equal(origin, Cursor.Position);
            Equal(3, actions.Count);
        }
        finally { Cursor.Position = originalPointer; }
    }

    private static void Equal<T>(T expected, T actual)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
        {
            throw new InvalidOperationException($"Expected {expected}, got {actual}.");
        }
    }

    private static void Throws<T>(Action action) where T : Exception
    {
        try { action(); }
        catch (T) { return; }
        throw new InvalidOperationException($"Expected {typeof(T).Name}.");
    }

    private sealed class TempSettings : IDisposable
    {
        public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"MouseWheels-test-{Guid.NewGuid():N}.json");

        public void Dispose() => File.Delete(Path);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RectangleEdges
    {
        public int Left, Top, Right, Bottom;
    }

    [DllImport("user32.dll")]
    private static extern nint GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(nint window);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(nint window, nint processId);

    [DllImport("user32.dll")]
    private static extern bool AttachThreadInput(uint thread, uint targetThread, bool attach);

    [DllImport("kernel32.dll")]
    private static extern uint GetCurrentThreadId();

    [DllImport("user32.dll")]
    private static extern uint SendInput(uint count, [In] ShortcutKeyboard.KeyboardInput[] input, int size);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(nint window);

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int key);

    [DllImport("user32.dll")]
    private static extern nint WindowFromPoint(Point position);

    [DllImport("user32.dll")]
    private static extern nint GetWindow(nint window, uint command);

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(nint window, nint after, int x, int y, int width, int height, uint flags);

    [DllImport("user32.dll")]
    private static extern bool GetCursorInfo(ref CursorInfo info);

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(nint window, out RectangleEdges bounds);

    [DllImport("dwmapi.dll")]
    private static extern int DwmFlush();

    [DllImport("gdi32.dll")]
    private static extern nint CreateRectRgn(int left, int top, int right, int bottom);

    [DllImport("user32.dll")]
    private static extern int GetWindowRgn(nint window, nint region);

    [DllImport("gdi32.dll")]
    private static extern bool PtInRegion(nint region, int x, int y);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteObject(nint handle);
}
