using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;

namespace CaptureMpg.Services;

public sealed record RecordingOptions(
    IReadOnlyList<MonitorInfo> Monitors,
    bool CaptureSystemAudio,
    string? SystemOutputDeviceId,
    IReadOnlyList<AudioDeviceInfo> InputDevices,
    string OutputMpgPath,
    int FrameRate = 30);

public sealed class ScreenRecorderService : IDisposable
{
    private Process? _ffmpegProcess;
    private readonly List<WasapiAudioService.WasapiWavRecorder> _audioRecorders = [];
    private readonly List<string> _wavFiles = [];
    private string? _tempDir;
    private string? _tempVideoPath;
    private string? _finalOutputPath;
    private readonly StringBuilder _ffmpegLog = new();
    private bool _isRecording;

    public bool IsRecording => _isRecording;

    public static string? FindFfmpegPath()
    {
        var baseDir = AppContext.BaseDirectory;
        var localFfmpeg = Path.Combine(baseDir, "ffmpeg.exe");
        if (File.Exists(localFfmpeg)) return localFfmpeg;

        var pathEnv = Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
        foreach (var dir in pathEnv.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            try
            {
                var candidate = Path.Combine(dir.Trim(), "ffmpeg.exe");
                if (File.Exists(candidate)) return candidate;
            }
            catch
            {
                // Ignore invalid PATH entries
            }
        }

        var scoopPath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            "scoop", "shims", "ffmpeg.exe");
        return File.Exists(scoopPath) ? scoopPath : null;
    }

    public static string BuildVideoFilterArgs(IReadOnlyList<MonitorInfo> monitors, out string? filterComplex)
    {
        if (monitors.Count == 0)
            throw new ArgumentException("Debe seleccionar al menos un monitor para grabar.", nameof(monitors));

        var sb = new StringBuilder();
        if (monitors.Count == 1)
        {
            var m = monitors[0];
            sb.Append($"-f gdigrab -framerate 30 -draw_mouse 1 ");
            sb.Append($"-offset_x {m.Bounds.X} -offset_y {m.Bounds.Y} ");
            sb.Append($"-video_size {m.Bounds.Width}x{m.Bounds.Height} -i desktop ");
            filterComplex = null;
            return sb.ToString();
        }

        // Multi-monitor: capture each selected monitor independently and compose side-by-side (hstack)
        int maxH = monitors.Max(m => m.Bounds.Height);
        maxH = maxH % 2 == 0 ? maxH : maxH + 1;

        for (int i = 0; i < monitors.Count; i++)
        {
            var m = monitors[i];
            sb.Append($"-f gdigrab -framerate 30 -draw_mouse 1 ");
            sb.Append($"-offset_x {m.Bounds.X} -offset_y {m.Bounds.Y} ");
            sb.Append($"-video_size {m.Bounds.Width}x{m.Bounds.Height} -i desktop ");
        }

        var filterSb = new StringBuilder();
        for (int i = 0; i < monitors.Count; i++)
        {
            var m = monitors[i];
            int w = m.Bounds.Width % 2 == 0 ? m.Bounds.Width : m.Bounds.Width + 1;
            int offsetY = Math.Max(0, (maxH - m.Bounds.Height) / 2);
            filterSb.Append($"[{i}:v]pad={w}:{maxH}:0:{offsetY}:black[v{i}];");
        }

        for (int i = 0; i < monitors.Count; i++)
        {
            filterSb.Append($"[v{i}]");
        }
        filterSb.Append($"hstack=inputs={monitors.Count},pad=ceil(iw/2)*2:ceil(ih/2)*2[vout]");
        filterComplex = filterSb.ToString();
        return sb.ToString();
    }

    public void Start(RecordingOptions options)
    {
        if (_isRecording) throw new InvalidOperationException("Ya hay una grabación en curso.");
        if (options.Monitors.Count == 0) throw new InvalidOperationException("Seleccione al menos un monitor.");

        var ffmpegPath = FindFfmpegPath()
            ?? throw new FileNotFoundException("No se encontró ffmpeg.exe en el sistema ni en PATH.");

        _finalOutputPath = options.OutputMpgPath;
        var outDir = Path.GetDirectoryName(_finalOutputPath);
        if (!string.IsNullOrWhiteSpace(outDir)) Directory.CreateDirectory(outDir);

        _tempDir = Path.Combine(Path.GetTempPath(), $"CaptureMpg_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
        _tempVideoPath = Path.Combine(_tempDir, "video.mpg");
        _wavFiles.Clear();
        _audioRecorders.Clear();
        _ffmpegLog.Clear();

        var inputArgs = BuildVideoFilterArgs(options.Monitors, out var filterComplex);
        var args = new StringBuilder();
        args.Append("-y ");
        args.Append(inputArgs);

        if (filterComplex is not null)
        {
            args.Append($"-filter_complex \"{filterComplex}\" -map \"[vout]\" ");
        }
        else
        {
            args.Append("-vf \"pad=ceil(iw/2)*2:ceil(ih/2)*2\" ");
        }

        args.Append("-c:v mpeg2video -q:v 3 -pix_fmt yuv420p -r 30 -f mpeg ");
        args.Append($"\"{_tempVideoPath}\"");

        var psi = new ProcessStartInfo
        {
            FileName = ffmpegPath,
            Arguments = args.ToString(),
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardError = true,
            RedirectStandardOutput = true
        };

        _ffmpegProcess = new Process { StartInfo = psi, EnableRaisingEvents = true };
        _ffmpegProcess.ErrorDataReceived += (_, e) =>
        {
            if (e.Data is not null) _ffmpegLog.AppendLine(e.Data);
        };

        if (!_ffmpegProcess.Start())
        {
            throw new InvalidOperationException("No se pudo iniciar FFmpeg.");
        }
        _ffmpegProcess.BeginErrorReadLine();

        // Give gdigrab a brief moment to initialize, then start all selected WASAPI audio recorders simultaneously
        Thread.Sleep(150);
        if (_ffmpegProcess.HasExited)
        {
            throw new InvalidOperationException($"FFmpeg finalizó prematuramente:\n{_ffmpegLog}");
        }

        try
        {
            if (options.CaptureSystemAudio)
            {
                var sysWav = Path.Combine(_tempDir, "system_loopback.wav");
                var sysRec = new WasapiAudioService.WasapiWavRecorder(options.SystemOutputDeviceId, isLoopback: true, sysWav);
                sysRec.Start();
                _audioRecorders.Add(sysRec);
                _wavFiles.Add(sysWav);
            }

            for (int i = 0; i < options.InputDevices.Count; i++)
            {
                var dev = options.InputDevices[i];
                var inWav = Path.Combine(_tempDir, $"input_{i}.wav");
                var inRec = new WasapiAudioService.WasapiWavRecorder(dev.Id, isLoopback: false, inWav);
                inRec.Start();
                _audioRecorders.Add(inRec);
                _wavFiles.Add(inWav);
            }
        }
        catch
        {
            CleanupOnError();
            throw;
        }

        _isRecording = true;
    }

    public async Task<string> StopAsync()
    {
        if (!_isRecording || _ffmpegProcess is null || _tempVideoPath is null || _finalOutputPath is null)
        {
            throw new InvalidOperationException("No hay ninguna grabación activa.");
        }

        _isRecording = false;

        try
        {
            // Stop audio recorders first so their trailing timestamps align closely
            foreach (var rec in _audioRecorders)
            {
                rec.Stop();
                rec.Dispose();
            }
            _audioRecorders.Clear();

            // Gracefully tell FFmpeg to finish writing and close MPEG stream
            if (!_ffmpegProcess.HasExited)
            {
                try
                {
                    await _ffmpegProcess.StandardInput.WriteLineAsync("q").ConfigureAwait(false);
                    await _ffmpegProcess.StandardInput.FlushAsync().ConfigureAwait(false);
                }
                catch
                {
                    // Ignore stdin closed
                }

                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
                try
                {
                    await _ffmpegProcess.WaitForExitAsync(cts.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    _ffmpegProcess.Kill(entireProcessTree: true);
                }
            }

            if (!File.Exists(_tempVideoPath) || new FileInfo(_tempVideoPath).Length == 0)
            {
                throw new InvalidOperationException($"No se generó el archivo de video.\n{_ffmpegLog}");
            }

            var validWavs = _wavFiles.Where(f => File.Exists(f) && new FileInfo(f).Length > 44).ToList();
            if (validWavs.Count == 0)
            {
                File.Copy(_tempVideoPath, _finalOutputPath, overwrite: true);
            }
            else
            {
                var ffmpegPath = FindFfmpegPath()!;
                await MuxVideoAndAudioToMpgAsync(ffmpegPath, _tempVideoPath, validWavs, _finalOutputPath).ConfigureAwait(false);
            }

            return _finalOutputPath;
        }
        finally
        {
            _ffmpegProcess?.Dispose();
            _ffmpegProcess = null;
            TryDeleteTempDir();
        }
    }

    public static async Task MuxVideoAndAudioToMpgAsync(
        string ffmpegPath,
        string videoPath,
        IReadOnlyList<string> wavPaths,
        string finalOutputPath)
    {
        var args = new StringBuilder();
        args.Append($"-y -i \"{videoPath}\" ");
        foreach (var wav in wavPaths)
        {
            args.Append($"-i \"{wav}\" ");
        }

        if (wavPaths.Count == 1)
        {
            args.Append("-map 0:v -map 1:a ");
        }
        else
        {
            var mixInputs = string.Concat(Enumerable.Range(1, wavPaths.Count).Select(i => $"[{i}:a]"));
            args.Append($"-filter_complex \"{mixInputs}amix=inputs={wavPaths.Count}:duration=longest:dropout_transition=0:normalize=0[aout]\" ");
            args.Append("-map 0:v -map \"[aout]\" ");
        }

        args.Append("-c:v copy -c:a mp2 -b:a 192k -ar 48000 -ac 2 -shortest -f mpeg ");
        args.Append($"\"{finalOutputPath}\"");

        var psi = new ProcessStartInfo
        {
            FileName = ffmpegPath,
            Arguments = args.ToString(),
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardError = true
        };

        using var proc = Process.Start(psi)
            ?? throw new InvalidOperationException("No se pudo iniciar FFmpeg para mezclar audio y video.");

        string stderr = await proc.StandardError.ReadToEndAsync().ConfigureAwait(false);
        await proc.WaitForExitAsync().ConfigureAwait(false);

        if (proc.ExitCode != 0 || !File.Exists(finalOutputPath))
        {
            throw new InvalidOperationException($"Error al generar el archivo MPG final (código {proc.ExitCode}):\n{stderr}");
        }
    }

    private void CleanupOnError()
    {
        foreach (var rec in _audioRecorders)
        {
            try { rec.Dispose(); } catch { }
        }
        _audioRecorders.Clear();

        if (_ffmpegProcess is not null)
        {
            try
            {
                if (!_ffmpegProcess.HasExited) _ffmpegProcess.Kill(entireProcessTree: true);
            }
            catch { }
            _ffmpegProcess.Dispose();
            _ffmpegProcess = null;
        }
        TryDeleteTempDir();
    }

    private void TryDeleteTempDir()
    {
        if (_tempDir is not null && Directory.Exists(_tempDir))
        {
            try { Directory.Delete(_tempDir, recursive: true); } catch { }
        }
        _tempDir = null;
    }

    public void Dispose()
    {
        if (_isRecording)
        {
            try { StopAsync().GetAwaiter().GetResult(); } catch { }
        }
        CleanupOnError();
    }
}
