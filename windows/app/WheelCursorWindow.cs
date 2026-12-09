using System.ComponentModel;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;

namespace MouseWheels;

internal sealed class WheelCursorWindow : NativeWindow, IDisposable
{
    private Region? sectors;
    private int centerX, centerY;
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
        centerX = wheel.Bounds.Width / 2;
        centerY = wheel.Bounds.Height / 2;
        Rectangle size = wheel.Bounds;
        if (!SetWindowPos(Handle, new nint(-1), size.Left, size.Top, size.Width, size.Height, 0x0010))
        {
            throw new Win32Exception(Marshal.GetLastWin32Error(), "Could not position the wheel pointer.");
        }
    }

    internal void ShowAt(float scale)
    {
        if (sectors == null || scale == shownScale) { return; }
        using Region transformed = sectors.Clone();
        using var transform = new Matrix(scale, 0, 0, scale, centerX * (1f - scale), centerY * (1f - scale));
        transformed.Transform(transform);
        using Graphics graphics = Graphics.FromHwnd(Handle);
        graphics.PageUnit = GraphicsUnit.Pixel;
        nint region = transformed.GetHrgn(graphics);
        if (SetWindowRgn(Handle, region, true) == 0)
        {
            DeleteObject(region);
            throw new Win32Exception("Could not set the wheel pointer area.");
        }
        if (shownScale == 0) { ShowWindow(Handle, 4); }
        shownScale = scale;
    }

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
        Hide();
        DestroyHandle();
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetLayeredWindowAttributes(nint window, uint colorKey, byte alpha, uint flags);
    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetWindowPos(nint window, nint after, int x, int y, int width, int height, uint flags);
    [DllImport("user32.dll")]
    private static extern int SetWindowRgn(nint window, nint region, [MarshalAs(UnmanagedType.Bool)] bool redraw);
    [DllImport("user32.dll")]
    private static extern bool ShowWindow(nint window, int command);
    [DllImport("user32.dll")]
    private static extern nint SetCursor(nint cursor);
    [DllImport("gdi32.dll")]
    private static extern bool DeleteObject(nint objectHandle);
}
