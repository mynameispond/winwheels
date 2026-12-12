using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text.Json;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Markup;
using Microsoft.UI.Xaml.XamlTypeInfo;
using Microsoft.Win32;
using WinUiApplication = Microsoft.UI.Xaml.Application;

namespace MouseWheels;

internal static class Program
{
    private static readonly string SettingsDirectory = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MouseWheels");

    [STAThread]
    private static void Main(string[] args)
    {
        bool startInTray = args.Contains("--startup", StringComparer.OrdinalIgnoreCase);
        Application.EnableVisualStyles();
        using var instance = new Mutex(true, @"Local\MouseWheels", out bool firstInstance);
        if (!firstInstance)
        {
            if (!startInTray)
            {
                MessageBox.Show("MouseWheels is already running. Use its icon in the notification area to open settings.",
                    "MouseWheels", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            return;
        }

        WheelApplication? app = null;
        try { WinUiHost.Run(() => app = new WheelApplication(Path.Combine(SettingsDirectory, "settings-v2.json"),
            ActionCatalog.Run, Path.Combine(SettingsDirectory, "settings-v1.json"), startInTray)); }
        finally { app?.Dispose(); }
    }
}

public sealed class WinUiHost : WinUiApplication, IXamlMetadataProvider
{
    private readonly XamlControlsXamlMetaDataProvider metadata = new();
    private readonly Action onLaunch;

    private WinUiHost(Action onLaunch) => this.onLaunch = onLaunch;

    internal static void Run(Action onLaunch)
    {
        WinRT.ComWrappersSupport.InitializeComWrappers();
        Start(_ =>
        {
            var dispatcher = DispatcherQueue.GetForCurrentThread();
            SynchronizationContext.SetSynchronizationContext(new DispatcherQueueSynchronizationContext(dispatcher));
            new WinUiHost(onLaunch);
        });
    }

    public IXamlType GetXamlType(Type type) => metadata.GetXamlType(type);
    public IXamlType GetXamlType(string fullName) => metadata.GetXamlType(fullName);
    public XmlnsDefinition[] GetXmlnsDefinitions() => metadata.GetXmlnsDefinitions();

    protected override void OnLaunched(Microsoft.UI.Xaml.LaunchActivatedEventArgs args)
    {
        XamlControlsXamlMetaDataProvider.Initialize();
        Resources.MergedDictionaries.Add(new XamlControlsResources());
        onLaunch();
    }
}

internal sealed class WheelApplication : IDisposable
{
    private readonly string settingsPath;
    private readonly Func<MouseAction, Shortcut?, bool> runAction;
    private readonly DispatcherQueue dispatcher = DispatcherQueue.GetForCurrentThread();
    private readonly WheelPress presses = new();
    private readonly DispatcherQueueTimer tracking;
    private readonly WheelOverlay overlay = new();
    private readonly ContextMenuStrip menu = new();
    private readonly ToolStripMenuItem pauseMenu = new("Pause");
    private readonly NotifyIcon tray;
    private readonly Icon? appIcon;
    private readonly SettingsWindow settingsWindow;
    private readonly MouseHook? hook;
    private readonly MouseDeviceNotifications? devices;
    private readonly WheelHotkeys? hotkeys;

    private WheelSettings settings;
    private WheelSession? pending, visible;
    private (MouseAction Action, nint Foreground)? direct;
    private int inputRevision;
    private bool paused, exiting, disposed;

    internal WheelApplication(string settingsPath, Func<MouseAction, Shortcut?, bool> runAction,
        string? legacyPath = null, bool startInTray = false)
    {
        this.settingsPath = settingsPath;
        this.runAction = runAction;
        tracking = dispatcher.CreateTimer();
        tracking.Interval = TimeSpan.FromMilliseconds(16);
        tracking.IsRepeating = true;
        overlay.AnimationFailed += HandleOverlayError;
        string? loadError = null;
        string? hookError = null;
        try { settings = WheelSettings.Load(settingsPath, legacyPath); }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException or JsonException)
        {
            settings = WheelSettings.Defaults();
            loadError = $"Mouse buttons are passing through. Back up the unreadable settings file and restart MouseWheels.\n{error.Message}";
        }

        try
        {
            if (loadError == null)
            {
                devices = new MouseDeviceNotifications(InterruptWheel);
                hook = new MouseHook(HandleButton, error => dispatcher.TryEnqueue(() => HandleOverlayError(error)));
            }
        }
        catch (Win32Exception error) { hookError = error.Message; }

        if (loadError == null)
        {
            hotkeys = new WheelHotkeys(OpenFromHotkey, ReleaseHotkey);
            hookError = RegisterSavedHotkeys() ?? hookError;
        }

        settingsWindow = new SettingsWindow(settings, SaveSettings, loadError == null);
        settingsWindow.AppWindow.Closing += (_, e) =>
        {
            if (!exiting)
            {
                e.Cancel = true;
                settingsWindow.StopRecording();
                settingsWindow.AppWindow.Hide();
            }
        };
        CenterSettings();
        menu.Items.Add("Settings", null, (_, _) => OpenSettings());
        menu.Items.Add(pauseMenu);
        menu.Items.Add("Exit", null, (_, _) => dispatcher.TryEnqueue(RequestExit));
        pauseMenu.Click += (_, _) => TogglePause();
        pauseMenu.Enabled = hook != null || hotkeys != null;
        appIcon = LoadIcon();
        tray = new NotifyIcon { Text = "MouseWheels", Icon = appIcon ?? SystemIcons.Application, ContextMenuStrip = menu, Visible = true };
        tray.MouseClick += (_, e) => { if (e.Button == MouseButtons.Left) { OpenSettings(); } };
        tracking.Tick += (_, _) => TrackPointer();
        SystemEvents.SessionSwitch += OnSessionSwitch;
        settingsWindow.SetStatus(loadError ?? hookError ?? "Ready.");
        if (!startInTray) { OpenSettings(); }
    }

    internal bool HandleButton(int button, bool down, Point position)
    {
        MouseBinding binding = settings.BindingFor(button);
        PressResult result = presses.Handle(button, down, binding.Mode != MouseBindingMode.PassThrough
            && hook != null && !paused && !exiting && settingsWindow?.IsRecording != true);
        if (result == PressResult.Open)
        {
            if (pending?.Activation != null) { presses.Cancel(); }
            else if (binding.Mode == MouseBindingMode.Action && binding.Action is MouseAction action)
            {
                direct = (action, GetForegroundWindow());
            }
            else if (binding.WheelId is Guid wheelId) { QueueOpen(wheelId, position, null); }
        }
        else if (result == PressResult.Close)
        {
            if (direct is { } command)
            {
                direct = null;
                int revision = inputRevision;
                nint foreground = GetForegroundWindow();
                dispatcher.TryEnqueue(() =>
                {
                    if (revision == inputRevision && CanRun(command.Foreground, foreground)) { RunCommand(command.Action, null); }
                });
            }
            else if (pending is { Activation: null }) { QueueRelease(position); }
        }

        if (exiting && !presses.HasCaptured) { dispatcher.TryEnqueue(Quit); }
        return result != PressResult.PassThrough;
    }

    private bool OpenFromHotkey(Guid wheelId, Shortcut activation)
    {
        if (paused || exiting || settingsWindow.IsRecording || pending != null || presses.HasCaptured) { return false; }
        return QueueOpen(wheelId, Cursor.Position, activation);
    }

    private bool QueueOpen(Guid wheelId, Point position, Shortcut? activation)
    {
        WheelDefinition? wheel = settings.Wheels.FirstOrDefault(wheel => wheel.Id == wheelId);
        if (wheel == null) { return false; }
        var session = new WheelSession(wheel, position, GetForegroundWindow(), activation);
        pending = session;
        return dispatcher.TryEnqueue(() => ShowWheel(session));
    }

    private void ReleaseHotkey(Shortcut activation)
    {
        if (pending?.Activation == activation) { QueueRelease(Cursor.Position); }
    }

    private void QueueRelease(Point position)
    {
        if (pending is not { } session) { return; }
        pending = null;
        int? slot = session == visible ? overlay.SelectForRelease(position) : null;
        nint foreground = GetForegroundWindow();
        dispatcher.TryEnqueue(() => FinishWheel(session, slot, foreground));
    }

    private void ShowWheel(WheelSession session)
    {
        if (session != pending) { return; }
        if (settingsWindow.IsRecording || GetForegroundWindow() != session.Foreground)
        {
            CancelWheel();
            return;
        }

        try
        {
            Rectangle screen = Screen.FromPoint(session.Origin).Bounds;
            WheelGeometry geometry = overlay.Open(screen, session.Wheel.Slots);
            visible = session;
            Point center = geometry.Center;
            if (!Cursor.Clip.Contains(center))
            {
                throw new InvalidOperationException("The current app restricts the mouse pointer.");
            }
            if (!SetCursorPos(center.X, center.Y))
            {
                throw new Win32Exception(Marshal.GetLastWin32Error(), "Could not center the mouse pointer.");
            }
            tracking.Start();
        }
        catch (Exception error) when (error is Win32Exception or ExternalException or InvalidOperationException)
        {
            HandleOverlayError(error);
        }
    }

    private void TrackPointer()
    {
        if (visible is not { } session || session != pending) { return; }
        if (settingsWindow.IsRecording || GetForegroundWindow() != session.Foreground)
        {
            CancelWheel();
            return;
        }

        try
        {
            overlay.RestoreIfCovered();
            int? slot = overlay.Select(Cursor.Position);
            overlay.Highlight(session.Wheel.ActionAt(slot) == null ? null : slot);
        }
        catch (ExternalException error) { HandleOverlayError(error); }
    }

    private void FinishWheel(WheelSession session, int? slot, nint foregroundOnRelease)
    {
        if (session != visible) { return; }
        MouseAction? action = session.Wheel.ActionAt(slot);
        bool canRun = CanRun(session.Foreground, foregroundOnRelease);
        tracking.Stop();
        visible = null;
        if (canRun && action != null) { RunCommand(action, session.Activation); }
        try { overlay.FadeOut(canRun && action != null ? slot : null); }
        catch (ExternalException error) { HandleOverlayError(error); }
    }

    private bool CanRun(nint original, nint release) => !paused && !exiting && !settingsWindow.IsRecording
        && original != 0 && original == release && original == GetForegroundWindow();

    private async void RunCommand(MouseAction action, Shortcut? activation)
    {
        if (hotkeys?.FindCommandConflict(action) is string conflict)
        {
            Report(conflict);
            return;
        }
        bool succeeded = action.LaunchesShell
            ? await Task.Run(() => runAction(action, activation))
            : runAction(action, activation);
        if (!succeeded && !exiting) { Report("Could not run the command. Check the target, app permissions, or held modifier keys."); }
    }

    private void HideWheel()
    {
        tracking.Stop();
        overlay.Hide();
        visible = null;
    }

    private void CancelWheel()
    {
        presses.Cancel();
        inputRevision++;
        direct = null;
        hotkeys?.Cancel();
        pending = null;
        HideWheel();
    }

    private void InterruptWheel()
    {
        presses.Interrupt();
        CancelWheel();
        if (exiting) { Quit(); }
    }

    private void OnSessionSwitch(object sender, SessionSwitchEventArgs e)
    {
        if (e.Reason is SessionSwitchReason.SessionLock or SessionSwitchReason.ConsoleDisconnect or SessionSwitchReason.RemoteDisconnect)
        {
            dispatcher.TryEnqueue(() =>
            {
                settingsWindow.InterruptRecording();
                InterruptWheel();
            });
        }
    }

    private void RequestExit()
    {
        exiting = true;
        settingsWindow.StopRecording();
        CancelWheel();
        if (presses.HasCaptured)
        {
            Report("Release the side buttons to exit MouseWheels.");
            return;
        }
        Quit();
    }

    private void TogglePause()
    {
        paused = !paused;
        string? warning = null;
        if (paused)
        {
            CancelWheel();
            hotkeys?.Apply([]);
        }
        else
        {
            warning = RegisterSavedHotkeys();
        }
        pauseMenu.Text = paused ? "Resume" : "Pause";
        tray.Text = paused ? "MouseWheels (paused)" : "MouseWheels";
        settingsWindow.SetStatus(paused ? "Paused. Mouse buttons and keyboard hotkeys pass through." : warning ?? "Ready.");
    }

    private string? RegisterSavedHotkeys()
    {
        if (hotkeys == null) { return null; }
        try { return hotkeys.Apply(settings.Hotkeys(), allowConflict: _ => true); }
        catch (InvalidDataException error) { return error.Message; }
    }

    private string? SaveSettings(WheelSettings draft)
    {
        draft.Validate();
        string? warning = null;
        if (hotkeys == null) { WheelSettings.Save(settingsPath, draft); }
        else
        {
            var savedHotkeys = settings.Hotkeys().Select(binding => (binding.WheelId, binding.Chord)).ToHashSet();
            warning = hotkeys.Apply(draft.Hotkeys(), () => WheelSettings.Save(settingsPath, draft),
                allowConflict: binding => savedHotkeys.Contains((binding.WheelId, binding.Chord)));
            string? conflict = draft.Wheels.SelectMany(wheel => wheel.Slots)
                .Concat(new[] { draft.ButtonFour.Action, draft.ButtonFive.Action }.OfType<MouseAction>())
                .Select(hotkeys.FindCommandConflict).FirstOrDefault(message => message != null);
            if (conflict != null) { warning = warning == null ? conflict : $"{warning} {conflict}"; }
            if (paused) { hotkeys.Apply([]); }
        }
        CancelWheel();
        settings = draft;
        return warning;
    }

    private void OpenSettings()
    {
        if (exiting) { return; }
        if (settingsWindow.AppWindow.Presenter is OverlappedPresenter { State: OverlappedPresenterState.Minimized } presenter)
        {
            presenter.Restore();
        }
        settingsWindow.AppWindow.Show();
        settingsWindow.Activate();
    }

    private void CenterSettings()
    {
        nint window = WinRT.Interop.WindowNative.GetWindowHandle(settingsWindow);
        double scale = Math.Max(96, GetDpiForWindow(window)) / 96.0;
        var area = DisplayArea.GetFromWindowId(settingsWindow.AppWindow.Id, DisplayAreaFallback.Nearest).WorkArea;
        int width = Math.Min((int)(850 * scale), area.Width - 16);
        int height = Math.Min((int)(690 * scale), area.Height - 16);
        if (settingsWindow.AppWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.PreferredMinimumWidth = Math.Min((int)(670 * scale), width);
            presenter.PreferredMinimumHeight = Math.Min((int)(490 * scale), height);
        }
        settingsWindow.AppWindow.MoveAndResize(new Windows.Graphics.RectInt32(
            area.X + (area.Width - width) / 2, area.Y + (area.Height - height) / 2, width, height));
    }

    private Icon? LoadIcon()
    {
        string path = Path.Combine(AppContext.BaseDirectory, "MouseWheels.ico");
        Icon? icon = null;
        try
        {
            icon = new Icon(path, SystemInformation.SmallIconSize);
            settingsWindow.AppWindow.SetIcon(path);
            return icon;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or ExternalException)
        {
            icon?.Dispose();
            return null;
        }
    }

    private void HandleOverlayError(Exception error)
    {
        if (disposed) { return; }
        CancelWheel();
        Report(error.Message);
    }

    private void Report(string message) => tray.ShowBalloonTip(3500, "MouseWheels", message, ToolTipIcon.Info);

    private void Quit()
    {
        if (disposed) { return; }
        Dispose();
        WinUiApplication.Current.Exit();
    }

    public void Dispose()
    {
        if (disposed) { return; }
        disposed = exiting = true;
        SystemEvents.SessionSwitch -= OnSessionSwitch;
        settingsWindow.InterruptRecording();
        hook?.Dispose();
        hotkeys?.Dispose();
        devices?.Dispose();
        HideWheel();
        overlay.Dispose();
        tray.Dispose();
        menu.Dispose();
        settingsWindow.Close();
        appIcon?.Dispose();
    }

    private sealed class WheelSession(WheelDefinition wheel, Point origin, nint foreground, Shortcut? activation)
    {
        internal WheelDefinition Wheel { get; } = wheel;
        internal Point Origin { get; } = origin;
        internal nint Foreground { get; } = foreground;
        internal Shortcut? Activation { get; } = activation;
    }

    [DllImport("user32.dll")]
    private static extern nint GetForegroundWindow();

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetCursorPos(int x, int y);

    [DllImport("user32.dll")]
    private static extern int GetDpiForWindow(nint window);
}
