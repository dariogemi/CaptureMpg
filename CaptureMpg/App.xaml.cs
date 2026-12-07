using System.Drawing;
using System.IO;
using System.Windows;
using CaptureMpg.Services;
using CaptureMpg.Views;

namespace CaptureMpg;

public partial class App : System.Windows.Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        if (e.Args.Length >= 1 && e.Args[0].Equals("--verify", StringComparison.OrdinalIgnoreCase))
        {
            string outDir = e.Args.Length >= 2
                ? e.Args[1]
                : Path.Combine(AppContext.BaseDirectory, "verify_output");

            int code = SelfTestRunner.RunAll(outDir);
            Shutdown(code);
            return;
        }

        if (e.Args.Length >= 2 && e.Args[0].Equals("--editor", StringComparison.OrdinalIgnoreCase) && File.Exists(e.Args[1]))
        {
            using var bmp = new Bitmap(e.Args[1]);
            var editor = new AnnotationEditorWindow(bmp);
            editor.Closed += (_, _) => Shutdown(0);
            editor.Show();
            return;
        }

        var bar = new FloatingBarWindow();
        MainWindow = bar;
        bar.Show();
    }
}
