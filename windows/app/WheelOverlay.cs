using System.ComponentModel;
using System.Diagnostics;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using Windows.UI.ViewManagement;

namespace MouseWheels;

internal sealed class WheelOverlay : NativeWindow, IDisposable
{
    private static readonly nint Topmost = new(-1);
    private const uint NoSize = 0x0001, NoMove = 0x0002, NoActivate = 0x0010, Show = 0x0040;
    private const uint PreviousWindow = 3, WindowCloaked = 14;
    private const int FrameInterval = 16;
    private const uint GetClientAreaAnimation = 0x1042;

    private readonly bool? animationsEnabled;
    private readonly bool? transparencyEffectsEnabled;
    private readonly float[] paintedHighlights = new float[WheelGeometry.SlotCount];
    private readonly float[] paintedCenter = new float[WheelGeometry.SlotCount + 1];
    private Rectangle hostScreen;
    private WheelGeometry wheel;
    private float dpiScale;
    private WheelMotion? motion;
    private WheelCursorWindow? cursorWindow;
    private WheelFrame presentedFrame;
    // Drive the layered window from Win32 messages even before Settings is activated.
    private readonly System.Windows.Forms.Timer timer = new() { Interval = FrameInterval };
    private Bitmap? backdrop, shadow, artwork, composite;
    private string[]? labels;
    private WheelIcon?[]? icons;
    private int? paintedSelection;
    private bool highContrast, light;

    internal event Action<Exception>? AnimationFailed;

    internal WheelOverlay(bool? animationsEnabled = null, bool? transparencyEffectsEnabled = null)
    {
        this.animationsEnabled = animationsEnabled;
        this.transparencyEffectsEnabled = transparencyEffectsEnabled;
        timer.Tick += AnimationTick;
    }

    private void CreateOverlayWindow()
    {
        const int popup = unchecked((int)0x80000000);
        const int layered = 0x80000, transparent = 0x20, noActivate = 0x08000000, toolWindow = 0x80;
        CreateHandle(new CreateParams
        {
            Caption = "MouseWheels wheel",
            Style = popup,
            ExStyle = layered | transparent | noActivate | toolWindow,
            Width = 1,
            Height = 1,
        });
    }

    internal WheelGeometry Open(Rectangle screen, IReadOnlyList<MouseAction> actions)
    {
        double requestedAt = Now();
        WheelFrame? previous = motion is { IsClosing: true } ? presentedFrame : null;
        bool reuseGeometry = previous.HasValue && hostScreen == screen;
        try
        {
            // At sign-in the desktop may still be initializing when the tray app starts.
            if (Handle == 0) { CreateOverlayWindow(); }
            if (reuseGeometry)
            {
                artwork?.Dispose();
                artwork = null;
            }
            else
            {
                Hide();
                int centerX = screen.Left + screen.Width / 2;
                int centerY = screen.Top + screen.Height / 2;
                if (!SetWindowPos(Handle, Topmost, centerX, centerY, 1, 1, NoActivate))
                {
                    throw new Win32Exception(Marshal.GetLastWin32Error(), "Could not position the wheel.");
                }

                int dpi = (int)GetDpiForWindow(Handle);
                if (dpi <= 0) { dpi = 96; }
                WheelGeometry fitted = WheelGeometry.Fit(screen, dpi);
                float scale = dpi / 96f;
                if (shadow != null && (fitted.Bounds.Size != wheel.Bounds.Size || fitted.OuterRadius != wheel.OuterRadius || scale != dpiScale))
                {
                    shadow.Dispose();
                    shadow = null;
                }
                wheel = fitted;
                dpiScale = scale;
                hostScreen = screen;
            }

            labels = actions.Select(action => action.Id == "none" ? "" : ActionCatalog.LabelFor(action)).ToArray();
            icons = actions.Select(WheelIcons.For).ToArray();
            highContrast = SystemInformation.HighContrast;
            var uiSettings = new UISettings();
            light = !highContrast && uiSettings.GetColorValue(UIColorType.Background).G >= 128;
            bool useGlass = !highContrast && (transparencyEffectsEnabled ?? uiSettings.AdvancedEffectsEnabled);
            backdrop?.Dispose();
            backdrop = null;
            if (useGlass)
            {
                if (reuseGeometry)
                {
                    // Keep the presented frame for reopening while taking the old wheel out of the capture.
                    ShowWindow(Handle, 0);
                    DwmFlush();
                }
                backdrop = FrostedBackdrop.Capture(wheel.Bounds, dpiScale);
            }
            if (!highContrast) { shadow ??= WheelArtwork.CreateShadow(wheel, dpiScale); }
            cursorWindow ??= new WheelCursorWindow();
            cursorWindow.Prepare(wheel, actions);
            bool animate = animationsEnabled ?? (SystemParametersInfoW(GetClientAreaAnimation, 0, out bool enabled, 0) && enabled);
            double now = Now();
            // Present visible pixels before centering the pointer, even if the first timer tick is delayed.
            // Limit the initial advance to one frame and preserve the exact frame on an interrupted close.
            double start = previous.HasValue ? now : now - Math.Clamp(now - requestedAt, 1d, FrameInterval);
            motion = new WheelMotion(animate, start, previous);
            WheelFrame frame = motion.Measure(now);
            Paint(motion, frame);
            ShowOnTop();
            if (frame.Opacity > 0f) { cursorWindow.ShowAt(frame.Scale); }
            timer.Start();
            return wheel;
        }
        catch
        {
            Hide();
            throw;
        }
    }

    internal int? Select(Point position) => motion is { IsClosing: false } && cursorWindow?.Contains(position) == true
        ? wheel.SectorAt(position) : null;

    internal int? SelectForRelease(Point position)
    {
        // Check before queuing the command. Raising the wheel here would hide a covered release.
        int? slot = Select(position);
        if (slot == null || !IsWindowVisible(Handle) || WindowFromPoint(position) != cursorWindow?.Handle)
        {
            return null;
        }
        // The pointer can still receive input when another window covers just the artwork.
        return IsCovered(new Rectangle(position, new Size(1, 1))) ? null : slot;
    }

    internal void RestoreIfCovered()
    {
        // TrackPointer already runs once per frame while a trigger is held.
        if (IsCovered(wheel.Bounds))
        {
            ShowOnTop();
            cursorWindow?.RestoreZOrder();
        }
    }

    private bool IsCovered(Rectangle area)
    {
        nint pointer = cursorWindow?.Handle ?? 0;
        nint above = GetWindow(Handle, PreviousWindow);
        bool pointerAbove = pointer == 0 || !IsWindowVisible(pointer);

        // The desktop order can change during the scan, so stop if it visits a window twice.
        var visited = new HashSet<nint> { Handle };
        for (; above != 0 && visited.Add(above); above = GetWindow(above, PreviousWindow))
        {
            if (above == pointer)
            {
                pointerAbove = true;
                continue;
            }
            if (!IsWindowVisible(above) || IsIconic(above)
                || !GetWindowRect(above, out WindowRect rect)
                || !area.IntersectsWith(Rectangle.FromLTRB(rect.Left, rect.Top, rect.Right, rect.Bottom))
                || (DwmGetWindowAttribute(above, WindowCloaked, out int cloaked, sizeof(int)) == 0 && cloaked != 0))
            {
                continue;
            }

            return true;
        }
        return !pointerAbove;
    }

    internal void Highlight(int? slot)
    {
        if (motion is not { IsClosing: false } current || slot == current.Selected) { return; }
        double now = Now();
        current.Highlight(slot, now);
        try
        {
            if (current.Enabled) { timer.Start(); }
            else { Paint(current, current.Measure(now)); }
        }
        catch
        {
            Hide();
            throw;
        }
    }

    internal void FadeOut(int? slot)
    {
        if (motion is not { IsClosing: false } current) { return; }
        cursorWindow?.Hide();

        double now = Now();
        current.Highlight(slot, now);
        current.Close(now, presentedFrame.Opacity, presentedFrame.Scale);
        try { timer.Start(); }
        catch
        {
            Hide();
            throw;
        }
    }

    internal void Hide()
    {
        timer.Stop();
        cursorWindow?.Hide();
        if (Handle != 0) { ShowWindow(Handle, 0); }
        motion = null;
        labels = null;
        icons = null;
        backdrop?.Dispose();
        backdrop = null;
        artwork?.Dispose();
        artwork = null;
        composite?.Dispose();
        composite = null;
    }

    private static double Now() => Stopwatch.GetTimestamp() * (1000d / Stopwatch.Frequency);

    private void ShowOnTop()
    {
        if (!SetWindowPos(Handle, Topmost, 0, 0, 0, 0, NoSize | NoMove | NoActivate | Show))
        {
            throw new Win32Exception(Marshal.GetLastWin32Error(), "Could not show the wheel.");
        }
    }

    private void AnimationTick(object? sender, EventArgs args)
    {
        if (motion is not { } current) { return; }
        try
        {
            WheelFrame frame = current.Measure(Now());
            if (current.IsClosing && !frame.IsAnimating)
            {
                Hide();
                return;
            }
            Paint(current, frame);
            if (!current.IsClosing && frame.Opacity > 0) { cursorWindow?.ShowAt(frame.Scale); }
            if (!frame.IsAnimating) { timer.Stop(); }
        }
        catch (Exception error)
        {
            Hide();
            if (error is not (ExternalException or InvalidOperationException)) { throw; }
            AnimationFailed?.Invoke(error);
        }
    }

    private void Paint(WheelMotion current, WheelFrame frame)
    {
        Size size = wheel.Bounds.Size;
        bool artworkChanged = artwork == null || paintedSelection != current.Selected
            || !current.Highlights.SequenceEqual(paintedHighlights) || !current.CenterWeights.SequenceEqual(paintedCenter);
        if (artworkChanged)
        {
            artwork ??= new Bitmap(size.Width, size.Height, PixelFormat.Format32bppPArgb);
            WheelArtwork.Draw(artwork, wheel, labels!, current.Selected, current.Highlights, current.CenterWeights,
                highContrast, light, current.Enabled, backdrop != null, icons);
            paintedSelection = current.Selected;
            current.Highlights.CopyTo(paintedHighlights);
            current.CenterWeights.CopyTo(paintedCenter);
        }

        if (composite == null || artworkChanged || presentedFrame.Scale != frame.Scale)
        {
            composite ??= new Bitmap(size.Width, size.Height, PixelFormat.Format32bppPArgb);
            WheelArtwork.Composite(composite, wheel, artwork!, backdrop, highContrast ? null : shadow, frame.Scale);
        }

        Present(composite, (byte)Math.Round(255 * frame.Opacity));
        presentedFrame = frame;
    }

    private void Present(Bitmap bitmap, byte opacity)
    {
        nint display = GetDC(0);
        if (display == 0) { throw new Win32Exception(Marshal.GetLastWin32Error()); }
        nint memory = CreateCompatibleDC(display);
        nint dib = 0, previous = 0;
        try
        {
            if (memory == 0) { throw new Win32Exception(Marshal.GetLastWin32Error()); }
            dib = bitmap.GetHbitmap(Color.FromArgb(0));
            previous = SelectObject(memory, dib);
            if (previous == 0 || previous == -1) { throw new Win32Exception(Marshal.GetLastWin32Error()); }

            Point destination = wheel.Bounds.Location, source = Point.Empty;
            Size size = wheel.Bounds.Size;
            var blend = new Blend { GlobalAlpha = opacity, AlphaFormat = 1 };
            const uint useAlpha = 2;
            if (!UpdateLayeredWindow(Handle, display, ref destination, ref size, memory, ref source, 0, ref blend, useAlpha))
            {
                throw new Win32Exception(Marshal.GetLastWin32Error(), "Could not draw the wheel.");
            }
        }
        finally
        {
            if (previous != 0 && previous != -1) { SelectObject(memory, previous); }
            if (dib != 0) { DeleteObject(dib); }
            if (memory != 0) { DeleteDC(memory); }
            ReleaseDC(0, display);
        }
    }

    public void Dispose()
    {
        Hide();
        shadow?.Dispose();
        shadow = null;
        cursorWindow?.Dispose();
        timer.Dispose();
        if (Handle != 0) { DestroyHandle(); }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WindowRect
    {
        public int Left, Top, Right, Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Blend
    {
        public byte Operation, Flags, GlobalAlpha, AlphaFormat;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetWindowPos(nint window, nint after, int x, int y, int width, int height, uint flags);

    [DllImport("user32.dll")]
    private static extern nint WindowFromPoint(Point position);

    [DllImport("user32.dll")]
    private static extern nint GetWindow(nint window, uint command);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(nint window);

    [DllImport("user32.dll")]
    private static extern bool IsIconic(nint window);

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(nint window, out WindowRect bounds);

    [DllImport("dwmapi.dll")]
    private static extern int DwmGetWindowAttribute(nint window, uint attribute, out int value, int size);

    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(nint window);

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(nint window, int command);

    [DllImport("dwmapi.dll")]
    private static extern int DwmFlush();

    [DllImport("user32.dll")]
    private static extern bool SystemParametersInfoW(uint action, uint parameter, [MarshalAs(UnmanagedType.Bool)] out bool value, uint flags);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UpdateLayeredWindow(nint window, nint destinationDc, ref Point destination, ref Size size,
        nint sourceDc, ref Point source, uint colorKey, ref Blend blend, uint flags);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern nint GetDC(nint window);

    [DllImport("user32.dll")]
    private static extern int ReleaseDC(nint window, nint dc);

    [DllImport("gdi32.dll", SetLastError = true)]
    private static extern nint CreateCompatibleDC(nint dc);

    [DllImport("gdi32.dll", SetLastError = true)]
    private static extern nint SelectObject(nint dc, nint item);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteObject(nint item);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteDC(nint dc);
}
