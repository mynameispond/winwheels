using System.ComponentModel;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;

namespace MouseWheels;

internal sealed class WheelCursorWindow : NativeWindow, IDisposable
{
    private static readonly nint Topmost = new(-1);
    private const uint NoSize = 0x0001, NoMove = 0x0002, NoActivate = 0x0010, Show = 0x0040;

    private readonly nint hitRegion;
    private Region? sectors;
    private Rectangle bounds;
    private float shownScale;

    internal WheelCursorWindow()
    {
        const int popup = unchecked((int)0x80000000);
        const int layered = 0x80000, noActivate = 0x08000000, toolWindow = 0x80;
        CreateHandle(new CreateParams { Caption = "MouseWheels pointer", Style = popup, ExStyle = layered | noActivate | toolWindow });
        // A zero-alpha layered window would also be transparent to hit testing.
        if (!SetLayeredWindowAttributes(Handle, 0, 1, 2))
        {
            int error = Marshal.GetLastWin32Error();
            DestroyHandle();
            throw new Win32Exception(error, "Could not configure the wheel pointer.");
        }
        hitRegion = CreateRectRgn(0, 0, 0, 0);
        if (hitRegion == 0)
        {
            DestroyHandle();
            throw new Win32Exception("Could not allocate the wheel pointer area.");
        }
    }

    internal void Prepare(WheelGeometry wheel, IReadOnlyList<MouseAction> commands)
    {
        Hide();
        if (!commands.Any(command => command.Id != "none")) { return; }
        sectors = new Region();
        sectors.MakeEmpty();
        for (int slot = 0; slot < commands.Count; slot++)
        {
            if (commands[slot].Id == "none") { continue; }
            using GraphicsPath sector = wheel.CreateSectorPath(slot);
            sectors.Union(sector);
        }
        bounds = wheel.Bounds;
        if (!SetWindowPos(Handle, Topmost, bounds.Left, bounds.Top, bounds.Width, bounds.Height, NoActivate))
        {
            throw new Win32Exception(Marshal.GetLastWin32Error(), "Could not position the wheel pointer.");
        }
    }

    internal void ShowAt(float scale)
    {
        if (sectors == null || scale == shownScale) { return; }
        using Region transformed = sectors.Clone();
        using var transform = new Matrix(scale, 0, 0, scale, (bounds.Width / 2) * (1f - scale), (bounds.Height / 2) * (1f - scale));
        transformed.Transform(transform);
        using Graphics graphics = Graphics.FromHwnd(Handle);
        graphics.PageUnit = GraphicsUnit.Pixel;
        nint region = transformed.GetHrgn(graphics);
        if (SetWindowRgn(Handle, region, true) == 0)
        {
            DeleteObject(region);
            throw new Win32Exception("Could not set the wheel pointer area.");
        }
        if (GetWindowRgn(Handle, hitRegion) == 0)
        {
            throw new Win32Exception("Could not read the wheel pointer area.");
        }
        if (shownScale == 0) { ShowOnTop(); }
        shownScale = scale;
    }

    internal void RestoreZOrder()
    {
        if (shownScale != 0) { ShowOnTop(); }
    }

    private void ShowOnTop()
    {
        if (!SetWindowPos(Handle, Topmost, 0, 0, 0, 0, NoSize | NoMove | NoActivate | Show))
        {
            throw new Win32Exception(Marshal.GetLastWin32Error(), "Could not show the wheel pointer.");
        }
    }

    internal bool Contains(Point position) => shownScale != 0
        && PtInRegion(hitRegion, position.X - bounds.Left, position.Y - bounds.Top);

    internal void Hide()
    {
        if (shownScale != 0) { ShowWindow(Handle, 0); }
        shownScale = 0;
        sectors?.Dispose();
        sectors = null;
    }

    protected override void WndProc(ref Message message)
    {
        if (message.Msg == 0x0020) // WM_SETCURSOR
        {
            SetCursor(Cursors.Hand.Handle);
            message.Result = 1;
            return;
        }
        if (message.Msg == 0x0021) // WM_MOUSEACTIVATE
        {
            message.Result = 4; // MA_NOACTIVATEANDEAT
            return;
        }
        base.WndProc(ref message);
    }

    public void Dispose()
    {
        if (Handle == 0) { return; }
        Hide();
        DeleteObject(hitRegion);
        DestroyHandle();
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetLayeredWindowAttributes(nint window, uint colorKey, byte alpha, uint flags);
    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetWindowPos(nint window, nint after, int x, int y, int width, int height, uint flags);
    [DllImport("user32.dll")]
    private static extern int SetWindowRgn(nint window, nint region, [MarshalAs(UnmanagedType.Bool)] bool redraw);
    [DllImport("user32.dll")]
    private static extern int GetWindowRgn(nint window, nint region);
    [DllImport("user32.dll")]
    private static extern bool ShowWindow(nint window, int command);
    [DllImport("user32.dll")]
    private static extern nint SetCursor(nint cursor);
    [DllImport("gdi32.dll")]
    private static extern nint CreateRectRgn(int left, int top, int right, int bottom);
    [DllImport("gdi32.dll")]
    private static extern bool PtInRegion(nint region, int x, int y);
    [DllImport("gdi32.dll")]
    private static extern bool DeleteObject(nint objectHandle);
}
