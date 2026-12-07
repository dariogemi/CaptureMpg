using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Windows.Forms;

namespace CaptureMpg.Services;

public sealed record MonitorInfo(
    int Index,
    string DeviceName,
    bool IsPrimary,
    Rectangle Bounds)
{
    public string DisplayName => IsPrimary
        ? $"Pantalla {Index + 1} (Principal) — {Bounds.Width}×{Bounds.Height}"
        : $"Pantalla {Index + 1} — {Bounds.Width}×{Bounds.Height}";
}

public static class ScreenCaptureService
{
    public static List<MonitorInfo> GetMonitors()
    {
        return Screen.AllScreens
            .Select((s, idx) => new MonitorInfo(idx, s.DeviceName, s.Primary, s.Bounds))
            .ToList();
    }

    public static Rectangle GetVirtualScreenBounds() => SystemInformation.VirtualScreen;

    public static Bitmap CaptureVirtualScreen()
    {
        var bounds = SystemInformation.VirtualScreen;
        return CaptureRegion(bounds);
    }

    public static Bitmap CaptureMonitor(MonitorInfo monitor)
    {
        return CaptureRegion(monitor.Bounds);
    }

    public static Bitmap CaptureRegion(Rectangle physicalBounds)
    {
        var bmp = new Bitmap(physicalBounds.Width, physicalBounds.Height, PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(bmp);
        g.CopyFromScreen(physicalBounds.Location, Point.Empty, physicalBounds.Size, CopyPixelOperation.SourceCopy);
        return bmp;
    }

    public static Bitmap CropBitmap(Bitmap source, Rectangle cropRect)
    {
        int x = Math.Clamp(cropRect.X, 0, source.Width - 1);
        int y = Math.Clamp(cropRect.Y, 0, source.Height - 1);
        int w = Math.Clamp(cropRect.Width, 1, source.Width - x);
        int h = Math.Clamp(cropRect.Height, 1, source.Height - y);

        var target = new Bitmap(w, h, PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(target);
        g.DrawImage(source, new Rectangle(0, 0, w, h), new Rectangle(x, y, w, h), GraphicsUnit.Pixel);
        return target;
    }

    public static string GetDefaultScreenshotsFolder()
    {
        var folder = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.MyPictures),
            "CaptureMpg");
        Directory.CreateDirectory(folder);
        return folder;
    }

    public static string GetDefaultRecordingsFolder()
    {
        var folder = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.MyVideos),
            "CaptureMpg");
        Directory.CreateDirectory(folder);
        return folder;
    }
}
