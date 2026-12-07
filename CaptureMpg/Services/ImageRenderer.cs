using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Media.Imaging;
using CaptureMpg.Models;

namespace CaptureMpg.Services;

public static class ImageRenderer
{
    /// <summary>
    /// Renders the base screenshot with all blur/pixelate regions and vector annotations baked into a 32bpp ARGB Bitmap.
    /// Used identically for editor preview and final PNG export/clipboard copy.
    /// </summary>
    public static Bitmap RenderCompositeBitmap(
        Bitmap source,
        IEnumerable<AnnotationItem> annotations,
        Guid? selectedAnnotationId = null,
        bool showEditorSelectionGuides = false)
    {
        var itemList = annotations as IList<AnnotationItem> ?? annotations.ToList();
        var canvas = CloneAs32bppArgb(source);

        // 1. Apply privacy redactions (Blur / Pixelate) directly into the bitmap pixels
        foreach (var item in itemList)
        {
            if (item is BlurAnnotation blur)
            {
                var rect = ClampRectangle(Rectangle.Round(blur.Region), canvas.Width, canvas.Height);
                if (rect.Width < 2 || rect.Height < 2) continue;

                if (blur.IsPixelated)
                {
                    ApplyPixelate(canvas, rect, Math.Max(4, blur.Intensity));
                }
                else
                {
                    ApplyGaussianBlur(canvas, rect, Math.Max(4, blur.Intensity));
                }
            }
        }

        // 2. Draw vector annotations on top
        using (var g = Graphics.FromImage(canvas))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.CompositingQuality = CompositingQuality.HighQuality;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;

            foreach (var item in itemList)
            {
                switch (item)
                {
                    case ArrowAnnotation arrow:
                        DrawArrow(g, arrow);
                        break;

                    case RectangleAnnotation rectAnn:
                        DrawRectangle(g, rectAnn);
                        break;

                    case PenAnnotation penAnn:
                        DrawPen(g, penAnn);
                        break;

                    case TextAnnotation textAnn:
                        DrawText(g, textAnn);
                        break;
                }

                if (showEditorSelectionGuides && selectedAnnotationId == item.Id)
                {
                    DrawSelectionGuide(g, item.GetBounds());
                }
            }
        }

        return canvas;
    }

    public static void ExportToPng(Bitmap source, IEnumerable<AnnotationItem> annotations, string outputPath)
    {
        var dir = Path.GetDirectoryName(outputPath);
        if (!string.IsNullOrWhiteSpace(dir))
        {
            Directory.CreateDirectory(dir);
        }

        using var rendered = RenderCompositeBitmap(source, annotations, showEditorSelectionGuides: false);
        rendered.Save(outputPath, ImageFormat.Png);
    }

    public static void CopyToClipboard(Bitmap source, IEnumerable<AnnotationItem> annotations)
    {
        using var rendered = RenderCompositeBitmap(source, annotations, showEditorSelectionGuides: false);
        using var pngStream = new MemoryStream();
        rendered.Save(pngStream, ImageFormat.Png);
        pngStream.Position = 0;

        var dataObject = new System.Windows.Forms.DataObject();
        dataObject.SetData(System.Windows.Forms.DataFormats.Bitmap, true, (Bitmap)rendered.Clone());
        dataObject.SetData("PNG", false, new MemoryStream(pngStream.ToArray()));
        System.Windows.Forms.Clipboard.SetDataObject(dataObject, true);
    }

    public static BitmapSource ToBitmapSource(Bitmap bitmap)
    {
        using var ms = new MemoryStream();
        bitmap.Save(ms, ImageFormat.Png);
        ms.Position = 0;

        var bi = new BitmapImage();
        bi.BeginInit();
        bi.CacheOption = BitmapCacheOption.OnLoad;
        bi.StreamSource = ms;
        bi.EndInit();
        bi.Freeze();
        return bi;
    }

    public static Bitmap CloneAs32bppArgb(Bitmap source)
    {
        var clone = new Bitmap(source.Width, source.Height, PixelFormat.Format32bppArgb);
        clone.SetResolution(source.HorizontalResolution, source.VerticalResolution);
        using var g = Graphics.FromImage(clone);
        g.DrawImageUnscaled(source, 0, 0);
        return clone;
    }

    /// <summary>
    /// Applies a 3-pass separable box blur (Gaussian approximation) inside the given region.
    /// </summary>
    public static unsafe void ApplyGaussianBlur(Bitmap bitmap, Rectangle region, int radius)
    {
        region = ClampRectangle(region, bitmap.Width, bitmap.Height);
        if (region.Width <= 1 || region.Height <= 1 || radius <= 0) return;

        int w = region.Width;
        int h = region.Height;
        int pixelCount = w * h;

        var rectFull = new Rectangle(region.X, region.Y, w, h);
        var data = bitmap.LockBits(rectFull, ImageLockMode.ReadWrite, PixelFormat.Format32bppArgb);
        try
        {
            int stride = data.Stride;
            byte* basePtr = (byte*)data.Scan0;

            var src = new byte[pixelCount * 4];
            var tmp = new byte[pixelCount * 4];

            for (int y = 0; y < h; y++)
            {
                byte* row = basePtr + y * stride;
                Marshal.Copy((IntPtr)row, src, y * w * 4, w * 4);
            }

            // 3 passes of separable box blur accurately approximate a Gaussian blur
            int passRadius = Math.Clamp(radius, 2, 48);
            for (int pass = 0; pass < 3; pass++)
            {
                BoxBlurHorizontal(src, tmp, w, h, passRadius);
                BoxBlurVertical(tmp, src, w, h, passRadius);
            }

            for (int y = 0; y < h; y++)
            {
                byte* row = basePtr + y * stride;
                Marshal.Copy(src, y * w * 4, (IntPtr)row, w * 4);
            }
        }
        finally
        {
            bitmap.UnlockBits(data);
        }
    }

    public static unsafe void ApplyPixelate(Bitmap bitmap, Rectangle region, int blockSize)
    {
        region = ClampRectangle(region, bitmap.Width, bitmap.Height);
        if (region.Width <= 1 || region.Height <= 1) return;

        int step = Math.Clamp(blockSize, 4, 48);
        var data = bitmap.LockBits(region, ImageLockMode.ReadWrite, PixelFormat.Format32bppArgb);
        try
        {
            int w = region.Width;
            int h = region.Height;
            int stride = data.Stride;
            byte* basePtr = (byte*)data.Scan0;

            for (int by = 0; by < h; by += step)
            {
                int bh = Math.Min(step, h - by);
                for (int bx = 0; bx < w; bx += step)
                {
                    int bw = Math.Min(step, w - bx);
                    long sumB = 0, sumG = 0, sumR = 0, sumA = 0;
                    int count = bw * bh;

                    for (int y = by; y < by + bh; y++)
                    {
                        byte* row = basePtr + y * stride;
                        for (int x = bx; x < bx + bw; x++)
                        {
                            int idx = x * 4;
                            sumB += row[idx];
                            sumG += row[idx + 1];
                            sumR += row[idx + 2];
                            sumA += row[idx + 3];
                        }
                    }

                    byte avgB = (byte)(sumB / count);
                    byte avgG = (byte)(sumG / count);
                    byte avgR = (byte)(sumR / count);
                    byte avgA = (byte)(sumA / count);

                    for (int y = by; y < by + bh; y++)
                    {
                        byte* row = basePtr + y * stride;
                        for (int x = bx; x < bx + bw; x++)
                        {
                            int idx = x * 4;
                            row[idx] = avgB;
                            row[idx + 1] = avgG;
                            row[idx + 2] = avgR;
                            row[idx + 3] = avgA;
                        }
                    }
                }
            }
        }
        finally
        {
            bitmap.UnlockBits(data);
        }
    }

    private static void BoxBlurHorizontal(byte[] src, byte[] dst, int w, int h, int r)
    {
        int window = r * 2 + 1;
        for (int y = 0; y < h; y++)
        {
            int rowOffset = y * w * 4;
            int sumB = 0, sumG = 0, sumR = 0, sumA = 0;

            for (int k = -r; k <= r; k++)
            {
                int sx = Math.Clamp(k, 0, w - 1);
                int idx = rowOffset + sx * 4;
                sumB += src[idx];
                sumG += src[idx + 1];
                sumR += src[idx + 2];
                sumA += src[idx + 3];
            }

            for (int x = 0; x < w; x++)
            {
                int dstIdx = rowOffset + x * 4;
                dst[dstIdx] = (byte)(sumB / window);
                dst[dstIdx + 1] = (byte)(sumG / window);
                dst[dstIdx + 2] = (byte)(sumR / window);
                dst[dstIdx + 3] = (byte)(sumA / window);

                int removeX = Math.Clamp(x - r, 0, w - 1);
                int addX = Math.Clamp(x + r + 1, 0, w - 1);
                int removeIdx = rowOffset + removeX * 4;
                int addIdx = rowOffset + addX * 4;

                sumB += src[addIdx] - src[removeIdx];
                sumG += src[addIdx + 1] - src[removeIdx + 1];
                sumR += src[addIdx + 2] - src[removeIdx + 2];
                sumA += src[addIdx + 3] - src[removeIdx + 3];
            }
        }
    }

    private static void BoxBlurVertical(byte[] src, byte[] dst, int w, int h, int r)
    {
        int window = r * 2 + 1;
        int rowStride = w * 4;

        for (int x = 0; x < w; x++)
        {
            int colOffset = x * 4;
            int sumB = 0, sumG = 0, sumR = 0, sumA = 0;

            for (int k = -r; k <= r; k++)
            {
                int sy = Math.Clamp(k, 0, h - 1);
                int idx = sy * rowStride + colOffset;
                sumB += src[idx];
                sumG += src[idx + 1];
                sumR += src[idx + 2];
                sumA += src[idx + 3];
            }

            for (int y = 0; y < h; y++)
            {
                int dstIdx = y * rowStride + colOffset;
                dst[dstIdx] = (byte)(sumB / window);
                dst[dstIdx + 1] = (byte)(sumG / window);
                dst[dstIdx + 2] = (byte)(sumR / window);
                dst[dstIdx + 3] = (byte)(sumA / window);

                int removeY = Math.Clamp(y - r, 0, h - 1);
                int addY = Math.Clamp(y + r + 1, 0, h - 1);
                int removeIdx = removeY * rowStride + colOffset;
                int addIdx = addY * rowStride + colOffset;

                sumB += src[addIdx] - src[removeIdx];
                sumG += src[addIdx + 1] - src[removeIdx + 1];
                sumR += src[addIdx + 2] - src[removeIdx + 2];
                sumA += src[addIdx + 3] - src[removeIdx + 3];
            }
        }
    }

    private static void DrawArrow(Graphics g, ArrowAnnotation arrow)
    {
        float dx = arrow.End.X - arrow.Start.X;
        float dy = arrow.End.Y - arrow.Start.Y;
        float length = MathF.Sqrt(dx * dx + dy * dy);
        if (length < 2f) return;

        float headLength = Math.Clamp(arrow.StrokeWidth * 3.6f + 8f, 14f, Math.Max(14f, length * 0.45f));
        float headWidth = headLength * 0.85f;

        float ux = dx / length;
        float uy = dy / length;
        float px = -uy;
        float py = ux;

        // Shorten shaft slightly so it stops cleanly inside the arrowhead base
        var shaftEnd = new PointF(
            arrow.End.X - ux * (headLength * 0.7f),
            arrow.End.Y - uy * (headLength * 0.7f));

        using var shadowPen = new Pen(Color.FromArgb(90, 0, 0, 0), arrow.StrokeWidth + 2f)
        {
            StartCap = LineCap.Round,
            EndCap = LineCap.Round
        };
        g.DrawLine(shadowPen, arrow.Start.X + 1.5f, arrow.Start.Y + 1.5f, shaftEnd.X + 1.5f, shaftEnd.Y + 1.5f);

        using var shaftPen = new Pen(arrow.StrokeColor, arrow.StrokeWidth)
        {
            StartCap = LineCap.Round,
            EndCap = LineCap.Round
        };
        g.DrawLine(shaftPen, arrow.Start, shaftEnd);

        var tip = arrow.End;
        var baseCenter = new PointF(arrow.End.X - ux * headLength, arrow.End.Y - uy * headLength);
        var leftWing = new PointF(baseCenter.X + px * (headWidth * 0.5f), baseCenter.Y + py * (headWidth * 0.5f));
        var rightWing = new PointF(baseCenter.X - px * (headWidth * 0.5f), baseCenter.Y - py * (headWidth * 0.5f));
        var notch = new PointF(arrow.End.X - ux * (headLength * 0.78f), arrow.End.Y - uy * (headLength * 0.78f));

        var headPoints = new[] { tip, leftWing, notch, rightWing };
        var shadowHead = headPoints.Select(pt => new PointF(pt.X + 1.5f, pt.Y + 1.5f)).ToArray();

        using var shadowBrush = new SolidBrush(Color.FromArgb(90, 0, 0, 0));
        g.FillPolygon(shadowBrush, shadowHead);

        using var headBrush = new SolidBrush(arrow.StrokeColor);
        g.FillPolygon(headBrush, headPoints);
    }

    private static void DrawRectangle(Graphics g, RectangleAnnotation rectAnn)
    {
        var r = rectAnn.Region;
        if (r.Width < 1 || r.Height < 1) return;

        if (rectAnn.IsHighlight)
        {
            var fill = Color.FromArgb(95, rectAnn.StrokeColor.R, rectAnn.StrokeColor.G, rectAnn.StrokeColor.B);
            using var brush = new SolidBrush(fill);
            g.FillRectangle(brush, r);
        }
        else
        {
            using var shadowPen = new Pen(Color.FromArgb(80, 0, 0, 0), rectAnn.StrokeWidth + 2f);
            g.DrawRectangle(shadowPen, r.X + 1.5f, r.Y + 1.5f, r.Width, r.Height);

            using var pen = new Pen(rectAnn.StrokeColor, rectAnn.StrokeWidth)
            {
                LineJoin = LineJoin.Round
            };
            g.DrawRectangle(pen, r.X, r.Y, r.Width, r.Height);
        }
    }

    private static void DrawPen(Graphics g, PenAnnotation penAnn)
    {
        if (penAnn.Points.Count < 2) return;
        using var pen = new Pen(penAnn.StrokeColor, penAnn.StrokeWidth)
        {
            StartCap = LineCap.Round,
            EndCap = LineCap.Round,
            LineJoin = LineJoin.Round
        };
        g.DrawLines(pen, penAnn.Points.ToArray());
    }

    private static void DrawText(Graphics g, TextAnnotation textAnn)
    {
        if (string.IsNullOrWhiteSpace(textAnn.Text)) return;
        using var font = new Font("Segoe UI", textAnn.FontSize, FontStyle.Bold, GraphicsUnit.Pixel);
        using var shadowBrush = new SolidBrush(Color.FromArgb(140, 0, 0, 0));
        using var textBrush = new SolidBrush(textAnn.StrokeColor);
        g.DrawString(textAnn.Text, font, shadowBrush, textAnn.Position.X + 1.5f, textAnn.Position.Y + 1.5f);
        g.DrawString(textAnn.Text, font, textBrush, textAnn.Position.X, textAnn.Position.Y);
    }

    private static void DrawSelectionGuide(Graphics g, RectangleF bounds)
    {
        var b = RectangleF.Inflate(bounds, 4f, 4f);
        using var whitePen = new Pen(Color.White, 1.5f) { DashStyle = DashStyle.Dash };
        using var bluePen = new Pen(Color.FromArgb(220, 56, 189, 248), 1.5f) { DashStyle = DashStyle.Dot };
        g.DrawRectangle(whitePen, b.X, b.Y, b.Width, b.Height);
        g.DrawRectangle(bluePen, b.X, b.Y, b.Width, b.Height);
    }

    private static Rectangle ClampRectangle(Rectangle rect, int maxWidth, int maxHeight)
    {
        int x1 = Math.Clamp(rect.Left, 0, maxWidth);
        int y1 = Math.Clamp(rect.Top, 0, maxHeight);
        int x2 = Math.Clamp(rect.Right, 0, maxWidth);
        int y2 = Math.Clamp(rect.Bottom, 0, maxHeight);
        return new Rectangle(x1, y1, Math.Max(0, x2 - x1), Math.Max(0, y2 - y1));
    }
}
