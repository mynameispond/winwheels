using System.ComponentModel;
using System.Runtime.InteropServices;

namespace MouseWheels;

internal sealed class MouseHook : IDisposable
{
    private const int LowLevelMouse = 14;
    private const int XButtonDown = 0x020B, XButtonUp = 0x020C;
    private const uint Injected = 1;

    private readonly HookProcedure callback;
    private readonly Func<int, bool, Point, bool> handleButton;
    private readonly Action<Exception> report;
    private readonly nint hook;

    internal MouseHook(Func<int, bool, Point, bool> handleButton, Action<Exception> report)
    {
        this.handleButton = handleButton;
        this.report = report;
        callback = HandleMouse;
        hook = SetWindowsHookEx(LowLevelMouse, callback, GetModuleHandle(null), 0);
        if (hook == 0)
        {
            throw new Win32Exception(Marshal.GetLastWin32Error(), "Could not monitor the mouse side buttons.");
        }
    }

    private nint HandleMouse(int code, nint message, nint data)
    {
        if (code >= 0 && ((int)message is XButtonDown or XButtonUp))
        {
            try
            {
                var input = Marshal.PtrToStructure<MouseEvent>(data);
                int button = (int)(input.Data >> 16);
                if ((input.Flags & Injected) == 0 && (button is 1 or 2)
                    && handleButton(button + 3, (int)message == XButtonDown, input.Position))
                {
                    return 1;
                }
            }
            catch (Exception error) { report(error); }
        }
        return CallNextHookEx(hook, code, message, data);
    }

    public void Dispose() => UnhookWindowsHookEx(hook);

    [StructLayout(LayoutKind.Sequential)]
    private struct MouseEvent
    {
        public Point Position;
        public uint Data, Flags, Time;
        public nuint ExtraInfo;
    }

    private delegate nint HookProcedure(int code, nint message, nint data);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern nint SetWindowsHookEx(int type, HookProcedure callback, nint module, uint thread);

    [DllImport("user32.dll")]
    private static extern nint CallNextHookEx(nint hook, int code, nint message, nint data);

    [DllImport("user32.dll")]
    private static extern bool UnhookWindowsHookEx(nint hook);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern nint GetModuleHandle(string? name);
}

internal sealed class MouseDeviceNotifications : NativeWindow, IDisposable
{
    private const int InputDeviceChange = 0x00FE;
    private const int DeviceRemoved = 2;
    private const uint Notify = 0x2000, Remove = 0x0001;
    private static readonly uint DeviceSize = (uint)Marshal.SizeOf<RawInputDevice>();
    private readonly Action onRemoved;

    internal MouseDeviceNotifications(Action onRemoved)
    {
        this.onRemoved = onRemoved;
        CreateHandle(new CreateParams { Parent = new nint(-3) });
        var mouse = new RawInputDevice { UsagePage = 1, Usage = 2, Flags = Notify, Target = Handle };
        if (!RegisterRawInputDevices(ref mouse, 1, DeviceSize))
        {
            int error = Marshal.GetLastWin32Error();
            DestroyHandle();
            throw new Win32Exception(error, "Could not monitor mouse disconnection.");
        }
    }

    protected override void WndProc(ref Message message)
    {
        if (message.Msg == InputDeviceChange && message.WParam == DeviceRemoved)
        {
            onRemoved();
        }
        base.WndProc(ref message);
    }

    public void Dispose()
    {
        var mouse = new RawInputDevice { UsagePage = 1, Usage = 2, Flags = Remove };
        RegisterRawInputDevices(ref mouse, 1, DeviceSize);
        DestroyHandle();
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RawInputDevice
    {
        public ushort UsagePage, Usage;
        public uint Flags;
        public nint Target;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RegisterRawInputDevices(ref RawInputDevice devices, uint count, uint size);
}
