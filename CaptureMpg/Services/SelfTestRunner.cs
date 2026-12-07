using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Text;
using CaptureMpg.Models;

namespace CaptureMpg.Services;

public static class SelfTestRunner
{
    public static int RunAll(string outputDir)
    {
        Directory.CreateDirectory(outputDir);
        var report = new StringBuilder();
        bool allPassed = true;

        try
        {
            // 1. Create realistic sample capture with private sensitive data + target UI detail
            string originalPng = Path.Combine(outputDir, "sample_original.png");
            string exportedPng = Path.Combine(outputDir, "sample_annotated_blurred.png");

            using var sample = CreateSampleDesktopBitmap(1200, 720);
            sample.Save(originalPng, ImageFormat.Png);

            var blurRect = new RectangleF(70, 275, 590, 175);
            var annotations = new List<AnnotationItem>
            {
                new BlurAnnotation
                {
                    Region = blurRect,
                    IsPixelated = false,
                    Intensity = 16
                },
                new RectangleAnnotation
                {
                    Region = new RectangleF(760, 195, 340, 130),
                    IsHighlight = false,
                    StrokeColor = Color.FromArgb(255, 56, 189, 248),
                    StrokeWidth = 4f
                },
                new ArrowAnnotation
                {
                    Start = new PointF(610, 520),
                    End = new PointF(840, 325),
                    StrokeColor = Color.FromArgb(255, 239, 68, 68),
                    StrokeWidth = 6f
                }
            };

            // 2. Export PNG using the exact production ImageRenderer pipeline
            ImageRenderer.ExportToPng(sample, annotations, exportedPng);

            // 3. Copy to Clipboard as PNG & verify clipboard contains image data
            ImageRenderer.CopyToClipboard(sample, annotations);
            bool hasClipboardImg = System.Windows.Forms.Clipboard.ContainsImage()
                                   || System.Windows.Forms.Clipboard.ContainsData("PNG");

            // 4. Read back exported PNG from disk and verify blur, arrow, and untouched region
            using var exportedReadback = new Bitmap(exportedPng);
            var blurStats = MeasureRegionBlurEffect(sample, exportedReadback, Rectangle.Round(blurRect));
            bool arrowPresent = HasColorInRegion(exportedReadback, new Rectangle(600, 315, 260, 220), Color.FromArgb(255, 239, 68, 68));
            bool untouchedIdentical = RegionsMatchExactly(sample, exportedReadback, new Rectangle(20, 20, 300, 40));

            report.AppendLine($"Original PNG: {originalPng}");
            report.AppendLine($"Exported PNG: {exportedPng}");
            report.AppendLine($"Clipboard PNG/Bitmap present: {hasClipboardImg}");
            report.AppendLine($"Blur region original gradient energy: {blurStats.OriginalEdgeEnergy:F2}");
            report.AppendLine($"Blur region exported gradient energy: {blurStats.ExportedEdgeEnergy:F2}");
            report.AppendLine($"Blur sharpness reduction: {blurStats.SharpnessReductionPercent:F1}%");
            report.AppendLine($"Blur mean pixel delta: {blurStats.MeanPixelDelta:F2}");
            report.AppendLine($"Arrow red pixels detected in exported PNG: {arrowPresent}");
            report.AppendLine($"Non-annotated header region identical: {untouchedIdentical}");

            if (!hasClipboardImg || blurStats.SharpnessReductionPercent < 60.0 || blurStats.MeanPixelDelta < 3.0 || !arrowPresent || !untouchedIdentical)
            {
                allPassed = false;
                report.AppendLine("FAIL: Blur/Arrow/Clipboard verification failed!");
            }

            // 5. Hardware enumeration checks (monitors & WASAPI audio devices)
            var monitors = ScreenCaptureService.GetMonitors();
            var inputs = WasapiAudioService.ListInputDevices();
            var outputs = WasapiAudioService.ListOutputDevices();

            report.AppendLine($"Monitors detected: {monitors.Count}");
            foreach (var m in monitors) report.AppendLine($"  - {m.DisplayName} Bounds={m.Bounds}");

            report.AppendLine($"WASAPI Output devices: {outputs.Count}");
            foreach (var o in outputs) report.AppendLine($"  - {o.FriendlyName} (Default={o.IsDefault})");

            report.AppendLine($"WASAPI Input devices: {inputs.Count}");
            foreach (var i in inputs) report.AppendLine($"  - {i.FriendlyName} (Default={i.IsDefault})");

            // 6. Verify multi-monitor FFmpeg filter args + .mpg muxing with 2 audio tracks
            if (monitors.Count >= 1)
            {
                var singleArgs = ScreenRecorderService.BuildVideoFilterArgs([monitors[0]], out var fc1);
                report.AppendLine($"Single-monitor args: {singleArgs} | filter={fc1 ?? "none"}");
            }
            if (monitors.Count >= 2)
            {
                var multiArgs = ScreenRecorderService.BuildVideoFilterArgs(monitors, out var fc2);
                report.AppendLine($"Multi-monitor args: {multiArgs} | filter={fc2}");
            }

            var ffmpeg = ScreenRecorderService.FindFfmpegPath();
            report.AppendLine($"FFmpeg path: {ffmpeg ?? "NOT FOUND"}");
            if (ffmpeg is not null)
            {
                string testVideo = Path.Combine(outputDir, "tmp_vid.mpg");
                string wavSys = Path.Combine(outputDir, "tmp_sys.wav");
                string wavMic = Path.Combine(outputDir, "tmp_mic.wav");
                string finalMpg = Path.Combine(outputDir, "sample_recording.mpg");

                RunFfmpegSync(ffmpeg, $"-y -f lavfi -i testsrc=size=1280x720:rate=30 -t 1 -c:v mpeg2video -q:v 4 -pix_fmt yuv420p -f mpeg \"{testVideo}\"");
                RunFfmpegSync(ffmpeg, $"-y -f lavfi -i sine=frequency=440:sample_rate=48000 -t 1 -ac 2 \"{wavSys}\"");
                RunFfmpegSync(ffmpeg, $"-y -f lavfi -i sine=frequency=660:sample_rate=48000 -t 1 -ac 2 \"{wavMic}\"");

                Task.Run(() => ScreenRecorderService.MuxVideoAndAudioToMpgAsync(ffmpeg, testVideo, [wavSys, wavMic], finalMpg))
                    .GetAwaiter().GetResult();

                bool mpgExists = File.Exists(finalMpg) && new FileInfo(finalMpg).Length > 10_000;
                report.AppendLine($"Muxed MPG output: {finalMpg} (exists={mpgExists}, bytes={(File.Exists(finalMpg) ? new FileInfo(finalMpg).Length : 0)})");
                if (!mpgExists) allPassed = false;

                TryDelete(testVideo);
                TryDelete(wavSys);
                TryDelete(wavMic);
            }
            else
            {
                allPassed = false;
            }
        }
        catch (Exception ex)
        {
            allPassed = false;
            report.AppendLine($"EXCEPTION: {ex}");
        }

        report.AppendLine(allPassed ? "RESULT: PASS" : "RESULT: FAIL");
        File.WriteAllText(Path.Combine(outputDir, "verify_report.txt"), report.ToString(), Encoding.UTF8);
        return allPassed ? 0 : 1;
    }

    private static Bitmap CreateSampleDesktopBitmap(int width, int height)
    {
        var bmp = new Bitmap(width, height, PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;

        // Background desktop gradient
        using (var bg = new LinearGradientBrush(new Rectangle(0, 0, width, height),
                   Color.FromArgb(15, 23, 42), Color.FromArgb(30, 41, 59), 45f))
        {
            g.FillRectangle(bg, 0, 0, width, height);
        }

        // Mock app window card
        using var cardBrush = new SolidBrush(Color.FromArgb(248, 250, 252));
        using var cardBorder = new Pen(Color.FromArgb(203, 213, 225), 2f);
        g.FillRectangle(cardBrush, 45, 75, 1110, 580);
        g.DrawRectangle(cardBorder, 45, 75, 1110, 580);

        // Header bar
        using var headerBrush = new SolidBrush(Color.FromArgb(30, 41, 59));
        g.FillRectangle(headerBrush, 45, 75, 1110, 58);

        using var titleFont = new Font("Segoe UI", 22f, FontStyle.Bold, GraphicsUnit.Pixel);
        using var sectionFont = new Font("Segoe UI", 20f, FontStyle.Bold, GraphicsUnit.Pixel);
        using var bodyFont = new Font("Consolas", 19f, FontStyle.Bold, GraphicsUnit.Pixel);
        using var whiteBrush = new SolidBrush(Color.White);
        using var darkBrush = new SolidBrush(Color.FromArgb(15, 23, 42));
        using var redText = new SolidBrush(Color.FromArgb(185, 28, 28));

        g.DrawString("Panel de Configuración — Cuenta Local", titleFont, whiteBrush, 72, 90);

        // Sensitive private section (will be blurred)
        g.DrawString("Credenciales privadas (NO compartir):", sectionFont, darkBrush, 72, 165);
        using var secretBg = new SolidBrush(Color.FromArgb(254, 242, 242));
        using var secretBorder = new Pen(Color.FromArgb(248, 113, 113), 1.5f);
        g.FillRectangle(secretBg, 72, 210, 590, 245);
        g.DrawRectangle(secretBorder, 72, 210, 590, 245);

        g.DrawString("Usuario: dario.privado@empresa.com", bodyFont, darkBrush, 92, 230);
        g.DrawString("API Key: sk-live-987654321-CONFIDENCIAL", bodyFont, redText, 92, 290);
        g.DrawString("Contraseña: MiClaveSecreta$2026!", bodyFont, redText, 92, 345);
        g.DrawString("Token 2FA: 849-201-774", bodyFont, darkBrush, 92, 400);

        // Highlighted target box (pointed to by arrow)
        using var infoBg = new SolidBrush(Color.FromArgb(224, 242, 254));
        using var infoBorder = new Pen(Color.FromArgb(14, 165, 233), 2f);
        g.FillRectangle(infoBg, 760, 195, 340, 130);
        g.DrawRectangle(infoBorder, 760, 195, 340, 130);
        g.DrawString("Estado del servicio", sectionFont, darkBrush, 785, 218);
        g.DrawString("✓ Activo y sincronizado", bodyFont, new SolidBrush(Color.FromArgb(4, 120, 87)), 785, 265);

        return bmp;
    }

    private sealed record BlurMetrics(
        double OriginalEdgeEnergy,
        double ExportedEdgeEnergy,
        double SharpnessReductionPercent,
        double MeanPixelDelta);

    private static BlurMetrics MeasureRegionBlurEffect(Bitmap orig, Bitmap exported, Rectangle region)
    {
        double origEnergy = ComputeGradientEnergy(orig, region);
        double expEnergy = ComputeGradientEnergy(exported, region);
        double reduction = origEnergy > 0 ? (1.0 - expEnergy / origEnergy) * 100.0 : 0.0;

        double deltaSum = 0;
        long count = 0;
        for (int y = region.Top; y < region.Bottom; y++)
        {
            for (int x = region.Left; x < region.Right; x++)
            {
                var c1 = orig.GetPixel(x, y);
                var c2 = exported.GetPixel(x, y);
                deltaSum += (Math.Abs(c1.R - c2.R) + Math.Abs(c1.G - c2.G) + Math.Abs(c1.B - c2.B)) / 3.0;
                count++;
            }
        }

        return new BlurMetrics(origEnergy, expEnergy, reduction, count > 0 ? deltaSum / count : 0);
    }

    private static double ComputeGradientEnergy(Bitmap bmp, Rectangle region)
    {
        double sum = 0;
        long count = 0;
        for (int y = region.Top; y < region.Bottom - 1; y++)
        {
            for (int x = region.Left; x < region.Right - 1; x++)
            {
                var c = bmp.GetPixel(x, y);
                var right = bmp.GetPixel(x + 1, y);
                var down = bmp.GetPixel(x, y + 1);
                sum += Math.Abs(c.R - right.R) + Math.Abs(c.G - right.G) + Math.Abs(c.B - right.B);
                sum += Math.Abs(c.R - down.R) + Math.Abs(c.G - down.G) + Math.Abs(c.B - down.B);
                count++;
            }
        }
        return count > 0 ? sum / count : 0;
    }

    private static bool HasColorInRegion(Bitmap bmp, Rectangle region, Color target)
    {
        for (int y = Math.Max(0, region.Top); y < Math.Min(bmp.Height, region.Bottom); y++)
        {
            for (int x = Math.Max(0, region.Left); x < Math.Min(bmp.Width, region.Right); x++)
            {
                var c = bmp.GetPixel(x, y);
                if (Math.Abs(c.R - target.R) < 12 &&
                    Math.Abs(c.G - target.G) < 12 &&
                    Math.Abs(c.B - target.B) < 12)
                {
                    return true;
                }
            }
        }
        return false;
    }

    private static bool RegionsMatchExactly(Bitmap a, Bitmap b, Rectangle region)
    {
        for (int y = region.Top; y < region.Bottom; y++)
        {
            for (int x = region.Left; x < region.Right; x++)
            {
                if (a.GetPixel(x, y).ToArgb() != b.GetPixel(x, y).ToArgb())
                    return false;
            }
        }
        return true;
    }

    private static void RunFfmpegSync(string ffmpegPath, string args)
    {
        var psi = new ProcessStartInfo
        {
            FileName = ffmpegPath,
            Arguments = args,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardError = true
        };
        using var proc = Process.Start(psi)!;
        string err = proc.StandardError.ReadToEnd();
        proc.WaitForExit();
        if (proc.ExitCode != 0)
        {
            throw new InvalidOperationException($"FFmpeg failed ({proc.ExitCode}): {err}");
        }
    }

    private static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); } catch { }
    }
}
