using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

namespace GogiScreenshot;

internal static class DesktopComposite
{
    internal const int MaxSide = 32767;
    internal const long MaxPixels = 64_000_000;

    public static async Task<byte[]> StitchPngAsync(IReadOnlyList<Rectangle> areas, Func<int, Task<byte[]>> readMonitor)
    {
        if (areas.Count == 0 || areas.Any(area => area.Width <= 0 || area.Height <= 0))
            throw new CaptureException("windows_capture_all_failed");

        var desktop = areas.Aggregate(Rectangle.Union);
        var scale = Math.Min(1, Math.Min((double)MaxSide / Math.Max(desktop.Width, desktop.Height),
            Math.Sqrt(MaxPixels / ((double)desktop.Width * desktop.Height))));
        int Scale(int edge) => (int)Math.Floor(edge * scale);

        using var result = new Bitmap(Math.Max(Scale(desktop.Width), 1), Math.Max(Scale(desktop.Height), 1),
            PixelFormat.Format32bppRgb);
        using (var graphics = Graphics.FromImage(result))
        using (var sourceEdges = new ImageAttributes())
        {
            graphics.Clear(Color.Black);
            graphics.CompositingMode = CompositingMode.SourceCopy;
            graphics.InterpolationMode = InterpolationMode.HighQualityBilinear;
            graphics.PixelOffsetMode = PixelOffsetMode.Half;
            sourceEdges.SetWrapMode(WrapMode.TileFlipXY);
            for (int i = 0; i < areas.Count; i++)
            {
                var area = areas[i];
                var target = Rectangle.FromLTRB(Scale(area.Left - desktop.Left), Scale(area.Top - desktop.Top),
                    Scale(area.Right - desktop.Left), Scale(area.Bottom - desktop.Top));
                if (target.Width == 0 || target.Height == 0)
                    throw new CaptureException("windows_capture_all_failed");

                using var bytes = new MemoryStream(await readMonitor(i), writable: false);
                using var picture = Image.FromStream(bytes);
                if (picture.Size != area.Size)
                    throw new CaptureException("windows_capture_layout_changed");
                if (scale == 1)
                    graphics.DrawImageUnscaled(picture, target.Location);
                else
                    graphics.DrawImage(picture, target, 0, 0, picture.Width, picture.Height, GraphicsUnit.Pixel, sourceEdges);
            }
        }

        using var output = new MemoryStream();
        result.Save(output, ImageFormat.Png);
        return output.ToArray();
    }
}
