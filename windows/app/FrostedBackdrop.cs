using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace MouseWheels;

internal static class FrostedBackdrop
{
    internal const float SigmaDip = 12f;

    internal static Bitmap? Capture(Rectangle bounds, float dpiScale = 1f)
    {
        try
        {
            using var snapshot = new Bitmap(bounds.Width, bounds.Height, PixelFormat.Format32bppRgb);
            using (Graphics graphics = Graphics.FromImage(snapshot))
            {
                graphics.CopyFromScreen(bounds.Location, Point.Empty, bounds.Size);
            }
            return Blur(snapshot, SigmaDip * dpiScale);
        }
        catch (ExternalException)
        {
            return null;
        }
    }

    internal static Bitmap Blur(Bitmap source, float sigmaPixels = SigmaDip)
    {
        // Sample at roughly three pixels per standard deviation to keep opening latency low across DPIs.
        float scale = Math.Min(1f, 3f / sigmaPixels);
        int width = Math.Max(1, (int)Math.Round(source.Width * scale));
        int height = Math.Max(1, (int)Math.Round(source.Height * scale));
        using var small = new Bitmap(width, height, PixelFormat.Format32bppPArgb);
        Resize(source, small);
        BlurPixels(small, sigmaPixels * scale);

        var backdrop = new Bitmap(source.Width, source.Height, PixelFormat.Format32bppPArgb);
        try
        {
            Resize(small, backdrop);
            return backdrop;
        }
        catch
        {
            backdrop.Dispose();
            throw;
        }
    }

    private static void Resize(Bitmap source, Bitmap destination)
    {
        using Graphics graphics = Graphics.FromImage(destination);
        using var edges = new ImageAttributes();
        edges.SetWrapMode(WrapMode.TileFlipXY);
        graphics.CompositingMode = CompositingMode.SourceCopy;
        graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
        graphics.PixelOffsetMode = PixelOffsetMode.Half;
        graphics.DrawImage(source, new Rectangle(Point.Empty, destination.Size), 0, 0, source.Width, source.Height,
            GraphicsUnit.Pixel, edges);
    }

    private static void BlurPixels(Bitmap bitmap, float sigma)
    {
        int radius = (int)MathF.Ceiling(3 * sigma);
        var kernel = new float[radius * 2 + 1];
        float total = 0;
        for (int offset = -radius; offset <= radius; offset++)
        {
            float distance = offset / sigma;
            float weight = MathF.Exp(-0.5f * distance * distance);
            kernel[radius + offset] = weight;
            total += weight;
        }
        for (int index = 0; index < kernel.Length; index++) { kernel[index] /= total; }

        BitmapData data = bitmap.LockBits(new Rectangle(Point.Empty, bitmap.Size), ImageLockMode.ReadWrite,
            PixelFormat.Format32bppPArgb);
        try
        {
            var pixels = new byte[data.Stride * bitmap.Height];
            var horizontal = new byte[pixels.Length];
            Marshal.Copy(data.Scan0, pixels, 0, pixels.Length);
            Convolve(pixels, horizontal, bitmap.Width, bitmap.Height, data.Stride, kernel, horizontal: true);
            Convolve(horizontal, pixels, bitmap.Width, bitmap.Height, data.Stride, kernel, horizontal: false);
            Marshal.Copy(pixels, 0, data.Scan0, pixels.Length);
        }
        finally
        {
            bitmap.UnlockBits(data);
        }
    }

    private static void Convolve(byte[] source, byte[] destination, int width, int height, int stride,
        float[] kernel, bool horizontal)
    {
        int radius = kernel.Length / 2;
        int step = horizontal ? 4 : stride;
        int last = (horizontal ? width : height) - 1;
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                int axis = horizontal ? x : y;
                int start = horizontal ? y * stride : x * 4;
                float blue = 0, green = 0, red = 0, alpha = 0;
                for (int index = 0; index < kernel.Length; index++)
                {
                    int sample = start + Math.Clamp(axis + index - radius, 0, last) * step;
                    float weight = kernel[index];
                    blue += source[sample] * weight;
                    green += source[sample + 1] * weight;
                    red += source[sample + 2] * weight;
                    alpha += source[sample + 3] * weight;
                }
                int output = y * stride + x * 4;
                destination[output] = (byte)(blue + 0.5f);
                destination[output + 1] = (byte)(green + 0.5f);
                destination[output + 2] = (byte)(red + 0.5f);
                destination[output + 3] = (byte)(alpha + 0.5f);
            }
        }
    }
}
