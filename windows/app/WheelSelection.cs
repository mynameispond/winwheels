using System.Drawing.Drawing2D;

namespace MouseWheels;

internal readonly record struct WheelGeometry(Rectangle Bounds, float OuterRadius)
{
    internal const int SlotCount = 8;
    internal const int DiameterAt96Dpi = 428;
    private const float AnimationPadding = 1.28f;
    private const double SectorAngle = 2 * Math.PI / SlotCount;
    private const double GapAngle = 3.6 * Math.PI / 180;
    private const double WedgeHalfAngle = (SectorAngle - GapAngle) / 2;

    internal Point Center => new(Bounds.Left + Bounds.Width / 2, Bounds.Top + Bounds.Height / 2);
    internal float InnerRadius => OuterRadius * 0.36f;

    internal static WheelGeometry Fit(Rectangle screen, int dpi)
    {
        int available = Math.Min(screen.Width, screen.Height);
        int maxEvenSize = Math.Max(1, available - available % 2);
        float diameter = Math.Min(maxEvenSize / AnimationPadding, DiameterAt96Dpi * dpi / 96f);
        int size = Math.Min(maxEvenSize, (int)Math.Ceiling(diameter * AnimationPadding / 2) * 2);
        var center = new Point(screen.Left + screen.Width / 2, screen.Top + screen.Height / 2);
        return new WheelGeometry(new Rectangle(center.X - size / 2, center.Y - size / 2, size, size), diameter / 2);
    }

    internal int? Select(Point position, float scale = 1f)
    {
        Point center = Center;
        double x = ((double)position.X - center.X) / scale;
        double y = ((double)position.Y - center.Y) / scale;
        double distanceSquared = x * x + y * y;
        if (distanceSquared < (double)InnerRadius * InnerRadius || distanceSquared > (double)OuterRadius * OuterRadius)
        {
            return null;
        }

        double angleFromNorth = Math.Atan2(x, -y);
        int sector = SectorNearAngle(angleFromNorth);
        if (Math.Abs(angleFromNorth - sector * SectorAngle) > WedgeHalfAngle) { return null; }
        return (sector + SlotCount) % SlotCount;
    }

    internal int SectorAt(Point position)
    {
        Point center = Center;
        double angle = Math.Atan2((double)position.X - center.X, (double)center.Y - position.Y);
        return (SectorNearAngle(angle) + SlotCount) % SlotCount;
    }

    private static int SectorNearAngle(double angle) => (int)Math.Floor(angle / SectorAngle + 0.5);

    internal GraphicsPath CreateSectorPath(int slot)
    {
        float mid = (float)(slot * SectorAngle * 180 / Math.PI) - 90;
        float halfAngle = (float)(WedgeHalfAngle * 180 / Math.PI);
        var path = new GraphicsPath();
        path.AddArc(Circle(OuterRadius), mid - halfAngle, 2 * halfAngle);
        path.AddArc(Circle(InnerRadius), mid + halfAngle, -2 * halfAngle);
        path.CloseFigure();
        return path;
    }

    private RectangleF Circle(float radius) => new(Bounds.Width / 2 - radius, Bounds.Height / 2 - radius, radius * 2, radius * 2);
}

internal enum PressResult { PassThrough, Consume, Open, Close }

internal sealed class WheelPress
{
    private int captured;
    private int interrupted;
    private int owner;

    internal bool HasCaptured => captured != 0;

    internal PressResult Handle(int button, bool down, bool enabled)
    {
        int mask = 1 << button;
        if (down)
        {
            if ((captured & mask) != 0) { return PressResult.Consume; }
            interrupted &= ~mask;
            if (!enabled) { return PressResult.PassThrough; }

            captured |= mask;
            if (owner != 0) { return PressResult.Consume; }
            owner = button;
            return PressResult.Open;
        }

        if ((interrupted & mask) != 0)
        {
            interrupted &= ~mask;
            return PressResult.Consume;
        }
        if ((captured & mask) == 0) { return PressResult.PassThrough; }
        captured &= ~mask;
        if (owner != button) { return PressResult.Consume; }
        owner = 0;
        return PressResult.Close;
    }

    internal void Cancel() => owner = 0;

    internal void Interrupt()
    {
        interrupted |= captured;
        owner = 0;
        captured = 0;
    }
}
