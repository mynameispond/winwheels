using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;

namespace MouseWheels;

internal static class WheelArtwork
{
    internal static Bitmap Render(WheelGeometry wheel, string[] options, int? selected, bool highContrast,
        Bitmap? backdrop = null, WheelIcon?[]? icons = null, bool light = false)
    {
        var bitmap = new Bitmap(wheel.Bounds.Width, wheel.Bounds.Height, PixelFormat.Format32bppPArgb);
        try
        {
            var highlights = new float[WheelGeometry.SlotCount];
            var centerWeights = new float[WheelGeometry.SlotCount + 1];
            if (selected is int slot) { highlights[slot] = 1f; }
            centerWeights[selected ?? WheelMotion.IdleLabel] = 1f;
            using var foreground = new Bitmap(bitmap.Width, bitmap.Height, PixelFormat.Format32bppPArgb);
            using Bitmap? shadow = highContrast ? null : CreateShadow(wheel, 1f);
            if (highContrast) { backdrop = null; }
            Draw(foreground, wheel, options, selected, highlights, centerWeights, highContrast, light, true, backdrop != null, icons);
            Composite(bitmap, wheel, foreground, backdrop, shadow, 1f);
            return bitmap;
        }
        catch
        {
            bitmap.Dispose();
            throw;
        }
    }

    private static Color WithOpacity(Color color, float opacity) => Color.FromArgb((int)MathF.Round(255 * opacity), color);

    internal static Bitmap CreateShadow(WheelGeometry wheel, float dpiScale)
    {
        using var silhouette = new Bitmap(wheel.Bounds.Width, wheel.Bounds.Height, PixelFormat.Format32bppPArgb);
        using (Graphics graphics = Graphics.FromImage(silhouette))
        using (var ink = new SolidBrush(WithOpacity(Color.Black, 0.17f)))
        {
            graphics.SmoothingMode = SmoothingMode.AntiAlias;
            float diameter = wheel.OuterRadius * 2;
            float inset = wheel.Bounds.Width / 2 - wheel.OuterRadius;
            graphics.FillEllipse(ink, inset, inset + 4 * dpiScale, diameter, diameter);
        }
        return FrostedBackdrop.Blur(silhouette, FrostedBackdrop.SigmaDip * dpiScale);
    }

    internal static void Draw(Bitmap bitmap, WheelGeometry wheel, string[] options, int? selected,
        ReadOnlySpan<float> highlights, ReadOnlySpan<float> centerWeights, bool highContrast, bool light,
        bool scaleHighlights, bool translucent, WheelIcon?[]? icons)
    {
        using Graphics graphics = Graphics.FromImage(bitmap);
        graphics.Clear(Color.Transparent);
        graphics.SmoothingMode = SmoothingMode.AntiAlias;
        graphics.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        float size = wheel.OuterRadius * 2;
        float unit = size / WheelGeometry.DiameterAt96Dpi;
        float center = wheel.Bounds.Width / 2;
        float outer = wheel.OuterRadius, inner = wheel.InnerRadius;
        RectangleF Circle(float radius) => new(center - radius, center - radius, radius * 2, radius * 2);

        Color labelColor = light ? Color.FromArgb(20, 23, 28) : Color.FromArgb(247, 248, 250);
        Color hintColor = light ? Color.FromArgb(55, 61, 70) : Color.FromArgb(213, 217, 223);
        using var systemBackground = new SolidBrush(SystemColors.Window);
        using var systemAccent = new SolidBrush(SystemColors.Highlight);
        Color material = translucent
            ? light ? WithOpacity(Color.White, 0.16f) : WithOpacity(Color.Black, 0.18f)
            : light ? Color.FromArgb(244, 245, 247) : Color.FromArgb(30, 32, 36);
        using var glass = new SolidBrush(material);
        using var normal = new SolidBrush(WithOpacity(labelColor, 0.048f));
        using var empty = new SolidBrush(WithOpacity(labelColor, 0.018f));
        using var hub = new SolidBrush(WithOpacity(labelColor, 0.04f));
        float edgeWidth = Math.Max(0.5f, unit);
        using var systemEdge = new Pen(SystemColors.WindowText, edgeWidth);
        using var normalEdge = new Pen(WithOpacity(labelColor, 0.12f), edgeWidth);
        using var emptyEdge = new Pen(WithOpacity(labelColor, 0.07f), edgeWidth);
        using var labelFont = new Font(SystemFonts.MessageBoxFont!.FontFamily, 11 * unit, FontStyle.Bold, GraphicsUnit.Pixel);
        using var hintFont = new Font(labelFont.FontFamily, 11 * unit, FontStyle.Regular, GraphicsUnit.Pixel);
        using var titleFont = new Font(labelFont.FontFamily, 16 * unit, FontStyle.Bold, GraphicsUnit.Pixel);
        using var align = new StringFormat
        {
            Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center,
            Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.LineLimit,
        };
        using FontFamily? presetIconFont = icons == null ? null : new("Segoe Fluent Icons");
        using FontFamily? customIconFont = icons == null ? null : new("Segoe UI Emoji");

        void DrawGlyphs(GraphicsPath glyphs, Color color, float opacity)
        {
            if (!highContrast)
            {
                using var halo = new Pen(WithOpacity(light ? Color.White : Color.Black, 0.49f * opacity), 1.25f * unit)
                { LineJoin = LineJoin.Round };
                graphics.DrawPath(halo, glyphs);
            }
            using var brush = new SolidBrush(WithOpacity(color, opacity));
            graphics.FillPath(brush, glyphs);
        }

        void DrawLabel(string value, Font font, RectangleF area, Color color, float opacity = 1f)
        {
            using var glyphs = new GraphicsPath();
            glyphs.AddString(value, font.FontFamily, (int)font.Style, font.Size, area, align);
            if (glyphs.PointCount > 0) { DrawGlyphs(glyphs, color, opacity); }
        }

        void DrawIcon(WheelIcon icon, float x, float y, Color color)
        {
            using var glyphs = new GraphicsPath();
            glyphs.AddString(icon.Text, icon.IsPreset ? presetIconFont! : customIconFont!, (int)FontStyle.Regular,
                18 * unit, PointF.Empty, StringFormat.GenericTypographic);
            RectangleF bounds = glyphs.GetBounds();
            if (bounds.Width == 0 || bounds.Height == 0) { return; }

            float scale = 18 * unit / Math.Max(bounds.Width, bounds.Height);
            using var position = new Matrix(scale, 0, 0, scale,
                x - (bounds.Left + bounds.Width / 2) * scale, y - (bounds.Top + bounds.Height / 2) * scale);
            glyphs.Transform(position);
            DrawGlyphs(glyphs, color, 1f);
        }

        graphics.FillEllipse(highContrast ? systemBackground : glass, Circle(outer));
        if (highContrast) { graphics.DrawEllipse(systemEdge, Circle(outer)); }
        float labelRadius = outer * 0.69f;
        float lineHeight = labelFont.GetHeight(graphics);
        for (int index = 0; index < options.Length; index++)
        {
            float mid = -90 + index * 45;
            using GraphicsPath sector = wheel.CreateSectorPath(index);
            bool active = index == selected;
            string label = options[index];
            bool isEmpty = label.Length == 0;
            double angle = mid * Math.PI / 180;
            float x = center + (float)Math.Cos(angle) * labelRadius;
            float y = center + (float)Math.Sin(angle) * labelRadius;
            float focus = highlights[index];
            if (highContrast)
            {
                graphics.FillPath(active ? systemAccent : systemBackground, sector);
                graphics.DrawPath(systemEdge, sector);
            }
            else
            {
                graphics.FillPath(isEmpty ? empty : normal, sector);
                graphics.DrawPath(isEmpty ? emptyEdge : normalEdge, sector);
                if (focus > 0f)
                {
                    using var fill = new SolidBrush(WithOpacity(Color.White, (light ? 0.56f : 0.32f) * focus));
                    using var edge = new Pen(WithOpacity(Color.White, 0.94f * focus), 1.5f * unit);
                    graphics.FillPath(fill, sector);
                    graphics.DrawPath(edge, sector);
                }
            }
            GraphicsState clip = graphics.Save();
            graphics.SetClip(sector, CombineMode.Intersect);
            if (scaleHighlights && focus > 0f)
            {
                float scale = 1f + focus * 0.045f;
                graphics.TranslateTransform(x, y);
                graphics.ScaleTransform(scale, scale);
                graphics.TranslateTransform(-x, -y);
            }

            Color text = highContrast ? (active ? SystemColors.HighlightText : SystemColors.WindowText) : labelColor;
            var area = new RectangleF(x - size * 0.112f, y - lineHeight, size * 0.224f, 2 * lineHeight + 0.25f);
            if (icons?[index] is WheelIcon icon)
            {
                DrawIcon(icon, x, y - 10 * unit, text);
                area.Y = y + unit;
            }
            if (isEmpty) { DrawLabel("−", labelFont, area, text, highContrast ? 1f : 0.48f); }
            else { DrawLabel(label, labelFont, area, text); }
            graphics.Restore(clip);
        }

        RectangleF hubBounds = Circle(inner);
        if (!highContrast) { graphics.FillEllipse(hub, hubBounds); }
        graphics.DrawEllipse(highContrast ? systemEdge : normalEdge, hubBounds);
        float titleLineHeight = titleFont.GetHeight(graphics);
        var titleBounds = new RectangleF(center - inner * 0.87f, center - titleLineHeight * 1.35f,
            inner * 1.74f, titleLineHeight * 2 + 0.25f);
        var hintBounds = new RectangleF(center - inner * 0.88f, center + titleLineHeight * 0.65f,
            inner * 1.76f, hintFont.GetHeight(graphics) + 0.25f);
        var idleBounds = new RectangleF(titleBounds.X, center - titleLineHeight, titleBounds.Width, titleBounds.Height);
        Color titleText = highContrast ? SystemColors.WindowText : labelColor;
        float hintOpacity = 1f - centerWeights[WheelMotion.IdleLabel];
        for (int slot = 0; slot < options.Length; slot++)
        {
            if (centerWeights[slot] > 0f && options[slot].Length > 0)
            {
                DrawLabel(options[slot], titleFont, titleBounds, titleText, centerWeights[slot]);
            }
        }
        if (hintOpacity > 0f) { DrawLabel("Release to run", hintFont, hintBounds, highContrast ? SystemColors.WindowText : hintColor, hintOpacity); }
        if (centerWeights[WheelMotion.IdleLabel] > 0f)
        {
            DrawLabel("Move to an action", titleFont, idleBounds, titleText, centerWeights[WheelMotion.IdleLabel]);
        }
    }

    internal static void Composite(Bitmap bitmap, WheelGeometry wheel, Bitmap foreground, Bitmap? backdrop, Bitmap? shadow, float scale)
    {
        using Graphics graphics = Graphics.FromImage(bitmap);
        graphics.Clear(Color.Transparent);
        graphics.SmoothingMode = SmoothingMode.AntiAlias;
        graphics.InterpolationMode = InterpolationMode.HighQualityBilinear;
        float center = wheel.Bounds.Width / 2;
        float inset = center * (1f - scale);
        var destination = new RectangleF(inset, inset, bitmap.Width * scale, bitmap.Height * scale);
        var source = new RectangleF(0, 0, bitmap.Width, bitmap.Height);

        if (shadow != null) { DrawScaled(shadow); }
        if (backdrop != null)
        {
            using var frost = new TextureBrush(backdrop, WrapMode.Clamp);
            // The ellipse scales with the wheel while the texture stays in desktop coordinates.
            float radius = wheel.OuterRadius * scale;
            graphics.FillEllipse(frost, center - radius, center - radius, 2 * radius, 2 * radius);
        }
        DrawScaled(foreground);

        void DrawScaled(Bitmap layer)
        {
            if (scale == 1f) { graphics.DrawImageUnscaled(layer, Point.Empty); }
            else { graphics.DrawImage(layer, destination, source, GraphicsUnit.Pixel); }
        }
    }
}
