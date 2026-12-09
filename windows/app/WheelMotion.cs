namespace MouseWheels;

internal readonly record struct WheelFrame(float Opacity, float Scale, bool IsAnimating);

internal sealed class WheelMotion(bool enabled, double now, WheelFrame? from = null)
{
    private const double OpenDuration = 500;
    private const double FadeInDuration = 200;
    private const double HoverDuration = 140;
    private const double CenterDuration = 110;
    private const double CloseDuration = 160;
    private const double ReducedFadeDuration = 70;
    private const float MinimumScale = 0.50f;
    internal const int IdleLabel = WheelGeometry.SlotCount;

    private readonly double openedAt = now;
    private readonly float openOpacity = from?.Opacity ?? 0f;
    private readonly float openScale = from?.Scale ?? MinimumScale;
    private readonly float[] fromHighlights = new float[WheelGeometry.SlotCount];
    private readonly float[] highlights = new float[WheelGeometry.SlotCount];
    private readonly float[] fromCenter = new float[WheelGeometry.SlotCount + 1];
    private readonly float[] center = [0, 0, 0, 0, 0, 0, 0, 0, 1];
    private double? hoverStarted, closeStarted;
    private float closeOpacity, closeScale;

    internal bool Enabled { get; } = enabled;
    internal bool IsClosing => closeStarted.HasValue;
    internal int? Selected { get; private set; }
    internal ReadOnlySpan<float> Highlights => highlights;
    internal ReadOnlySpan<float> CenterWeights => center;

    internal void Highlight(int? slot, double now)
    {
        if (slot == Selected || IsClosing) { return; }
        UpdateHighlights(now);
        highlights.CopyTo(fromHighlights, 0);
        center.CopyTo(fromCenter, 0);
        Selected = slot;
        hoverStarted = now;
    }

    internal void Close(double now, float opacity, float scale)
    {
        if (IsClosing) { return; }
        closeStarted = now;
        closeOpacity = opacity;
        closeScale = scale;
    }

    internal WheelFrame Measure(double now)
    {
        bool hoverMoving = UpdateHighlights(now);
        if (closeStarted is double closedAt)
        {
            float progress = Progress(now - closedAt, Enabled ? CloseDuration : ReducedFadeDuration);
            float opacity = closeOpacity * (1f - progress * progress);
            float scale = Enabled ? Lerp(closeScale, MinimumScale, SmoothStep(progress)) : 1f;
            return new WheelFrame(opacity, scale, progress < 1f);
        }

        float fade = Progress(now - openedAt, Enabled ? FadeInDuration : ReducedFadeDuration);
        float opening = Enabled ? Progress(now - openedAt, OpenDuration) : fade;
        return new WheelFrame(Lerp(openOpacity, 1f, CubicOut(fade)),
            Enabled ? Lerp(openScale, 1f, ElasticOut(opening)) : 1f, opening < 1f || hoverMoving);
    }

    private bool UpdateHighlights(double now)
    {
        if (hoverStarted is not double start) { return false; }
        float progress = Enabled ? Progress(now - start, HoverDuration) : 1f;
        float eased = SmoothStep(progress);
        for (int index = 0; index < highlights.Length; index++)
        {
            highlights[index] = Lerp(fromHighlights[index], index == Selected ? 1f : 0f, eased);
        }

        float crossfade = Enabled ? Progress(now - start, CenterDuration) : 1f;
        int centerLabel = Selected ?? IdleLabel;
        for (int index = 0; index < center.Length; index++)
        {
            center[index] = Lerp(fromCenter[index], index == centerLabel ? 1f : 0f, crossfade);
        }

        if (progress >= 1f && crossfade >= 1f) { hoverStarted = null; }
        return hoverStarted.HasValue;
    }

    private static float Progress(double elapsed, double duration) => (float)Math.Clamp(elapsed / duration, 0, 1);

    private static float Lerp(float from, float to, float progress) => progress == 1f ? to : from + (to - from) * progress;

    private static float SmoothStep(float progress) => progress * progress * (3f - 2f * progress);

    private static float ElasticOut(float progress)
    {
        if (progress <= 0f || progress >= 1f) { return progress; }
        // Elastic Out with amplitude 1 and a period of half the duration.
        return 1f - MathF.Pow(2f, -10f * progress) * MathF.Cos(4f * MathF.PI * progress);
    }

    private static float CubicOut(float progress)
    {
        float remaining = 1f - progress;
        return 1f - remaining * remaining * remaining;
    }
}
