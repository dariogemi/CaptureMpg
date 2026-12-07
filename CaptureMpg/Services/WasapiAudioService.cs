using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;

namespace CaptureMpg.Services;

public sealed record AudioDeviceInfo(
    string Id,
    string FriendlyName,
    bool IsInput,
    bool IsDefault);

public static class WasapiAudioService
{
    private static readonly Guid ClsidMmDeviceEnumerator = new("BCDE0395-E52F-467C-8E3D-C4579291692E");
    private static readonly Guid IidIAudioClient = new("1CB9AD4C-DBFA-4C32-B178-C2F568A703B2");
    private static readonly Guid IidIAudioCaptureClient = new("C8ADBD64-E71E-48A0-A4DE-185C395CD317");

    private static readonly PropertyKey PkeyDeviceFriendlyName = new(
        new Guid("A45C254E-DF1C-4EFD-8020-67D146A850E0"), 14);

    private const uint DeviceStateActive = 0x00000001;
    private const uint StgmRead = 0x00000000;
    private const uint ClsctxAll = 23;
    private const uint AudclntStreamFlagsLoopback = 0x00020000;
    private const uint AudclntBufferFlagsSilent = 0x00000002;

    public static List<AudioDeviceInfo> ListInputDevices() => EnumerateDevices(EDataFlow.Capture);

    public static List<AudioDeviceInfo> ListOutputDevices() => EnumerateDevices(EDataFlow.Render);

    private static List<AudioDeviceInfo> EnumerateDevices(EDataFlow flow)
    {
        var result = new List<AudioDeviceInfo>();
        var type = Type.GetTypeFromCLSID(ClsidMmDeviceEnumerator);
        if (type is null) return result;

        var enumerator = (IMMDeviceEnumerator)Activator.CreateInstance(type)!;
        string? defaultId = null;

        try
        {
            if (enumerator.GetDefaultAudioEndpoint(flow, ERole.Multimedia, out var defDev) == 0 && defDev is not null)
            {
                defDev.GetId(out defaultId);
                Marshal.ReleaseComObject(defDev);
            }
        }
        catch
        {
            // No default device present for this flow
        }

        try
        {
            int hr = enumerator.EnumAudioEndpoints(flow, DeviceStateActive, out var collection);
            if (hr != 0 || collection is null) return result;

            try
            {
                collection.GetCount(out uint count);
                for (uint i = 0; i < count; i++)
                {
                    if (collection.Item(i, out var dev) != 0 || dev is null) continue;
                    try
                    {
                        dev.GetId(out string id);
                        string name = GetDeviceFriendlyName(dev) ?? id;
                        bool isDefault = string.Equals(id, defaultId, StringComparison.OrdinalIgnoreCase);
                        result.Add(new AudioDeviceInfo(id, name, flow == EDataFlow.Capture, isDefault));
                    }
                    finally
                    {
                        Marshal.ReleaseComObject(dev);
                    }
                }
            }
            finally
            {
                Marshal.ReleaseComObject(collection);
            }
        }
        finally
        {
            Marshal.ReleaseComObject(enumerator);
        }

        return result
            .OrderByDescending(d => d.IsDefault)
            .ThenBy(d => d.FriendlyName, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }

    private static string? GetDeviceFriendlyName(IMMDevice device)
    {
        try
        {
            if (device.OpenPropertyStore(StgmRead, out var props) != 0 || props is null)
                return null;

            try
            {
                var key = PkeyDeviceFriendlyName;
                if (props.GetValue(ref key, out var pv) == 0)
                {
                    try
                    {
                        return pv.GetStringValue();
                    }
                    finally
                    {
                        PropVariantClear(ref pv);
                    }
                }
            }
            finally
            {
                Marshal.ReleaseComObject(props);
            }
        }
        catch
        {
            // Ignore property read errors
        }

        return null;
    }

    public sealed class WasapiWavRecorder : IDisposable
    {
        private readonly string? _deviceId;
        private readonly bool _isLoopback;
        private readonly string _outputWavPath;
        private readonly ManualResetEventSlim _startedEvent = new(false);
        private readonly ManualResetEventSlim _stopSignal = new(false);
        private Thread? _thread;
        private Exception? _startupError;
        private bool _disposed;

        public WasapiWavRecorder(string? deviceId, bool isLoopback, string outputWavPath)
        {
            _deviceId = deviceId;
            _isLoopback = isLoopback;
            _outputWavPath = outputWavPath;
        }

        public void Start()
        {
            _thread = new Thread(CaptureThreadProc)
            {
                IsBackground = true,
                Name = _isLoopback ? "WASAPI-Loopback" : "WASAPI-Input"
            };
            _thread.SetApartmentState(ApartmentState.MTA);
            _thread.Start();
            _startedEvent.Wait(TimeSpan.FromSeconds(5));
            if (_startupError is not null)
            {
                throw new InvalidOperationException(
                    $"No se pudo iniciar la captura de audio ({(_isLoopback ? "sistema" : "entrada")}): {_startupError.Message}",
                    _startupError);
            }
        }

        public void Stop()
        {
            _stopSignal.Set();
            _thread?.Join(TimeSpan.FromSeconds(5));
        }

        private void CaptureThreadProc()
        {
            IMMDeviceEnumerator? enumerator = null;
            IMMDevice? device = null;
            IAudioClient? audioClient = null;
            IAudioCaptureClient? captureClient = null;
            IntPtr formatPtr = IntPtr.Zero;

            try
            {
                var enumType = Type.GetTypeFromCLSID(ClsidMmDeviceEnumerator)!;
                enumerator = (IMMDeviceEnumerator)Activator.CreateInstance(enumType)!;

                EDataFlow flow = _isLoopback ? EDataFlow.Render : EDataFlow.Capture;
                int hr = string.IsNullOrWhiteSpace(_deviceId)
                    ? enumerator.GetDefaultAudioEndpoint(flow, ERole.Multimedia, out device)
                    : enumerator.GetDevice(_deviceId, out device);

                Marshal.ThrowExceptionForHR(hr);

                var iidClient = IidIAudioClient;
                Marshal.ThrowExceptionForHR(device.Activate(ref iidClient, ClsctxAll, IntPtr.Zero, out object clientObj));
                audioClient = (IAudioClient)clientObj;

                Marshal.ThrowExceptionForHR(audioClient.GetMixFormat(out formatPtr));
                var wf = Marshal.PtrToStructure<WaveFormatEx>(formatPtr);
                int fmtChunkSize = wf.wFormatTag == 0xFFFE || wf.cbSize > 0
                    ? 18 + wf.cbSize
                    : 16;
                var fmtBytes = new byte[fmtChunkSize];
                Marshal.Copy(formatPtr, fmtBytes, 0, fmtChunkSize);

                uint flags = _isLoopback ? AudclntStreamFlagsLoopback : 0;
                long bufferDuration = 10_000_000; // 1 second in 100-ns units
                Marshal.ThrowExceptionForHR(audioClient.Initialize(
                    AudioClientShareMode.Shared,
                    flags,
                    bufferDuration,
                    0,
                    formatPtr,
                    IntPtr.Zero));

                var iidCapture = IidIAudioCaptureClient;
                Marshal.ThrowExceptionForHR(audioClient.GetService(ref iidCapture, out object captureObj));
                captureClient = (IAudioCaptureClient)captureObj;

                var dir = Path.GetDirectoryName(_outputWavPath);
                if (!string.IsNullOrWhiteSpace(dir)) Directory.CreateDirectory(dir);

                using var fs = new FileStream(_outputWavPath, FileMode.Create, FileAccess.Write, FileShare.Read);
                using var bw = new BinaryWriter(fs);

                // Write placeholder RIFF/WAV header
                WriteWavHeader(bw, fmtBytes, 0);
                long dataBytesWritten = 0;
                long framesWritten = 0;

                int blockAlign = wf.nBlockAlign;
                int sampleRate = wf.nSamplesPerSec;
                var zeroChunk = new byte[Math.Max(4096, blockAlign * sampleRate / 10)];

                Marshal.ThrowExceptionForHR(audioClient.Start());
                var sw = Stopwatch.StartNew();
                _startedEvent.Set();

                while (!_stopSignal.IsSet)
                {
                    Thread.Sleep(10);
                    DrainPackets(captureClient, bw, blockAlign, sampleRate, sw, zeroChunk, ref framesWritten, ref dataBytesWritten);
                }

                // Drain remaining packets and pad trailing silence to match exact wall-clock duration
                DrainPackets(captureClient, bw, blockAlign, sampleRate, sw, zeroChunk, ref framesWritten, ref dataBytesWritten);
                long targetTotalFrames = (long)(sw.Elapsed.TotalSeconds * sampleRate);
                if (targetTotalFrames > framesWritten)
                {
                    WriteSilenceFrames(bw, targetTotalFrames - framesWritten, blockAlign, zeroChunk, ref framesWritten, ref dataBytesWritten);
                }

                audioClient.Stop();

                // Patch RIFF sizes
                bw.Flush();
                fs.Position = 0;
                WriteWavHeader(bw, fmtBytes, (uint)Math.Min(uint.MaxValue, dataBytesWritten));
                bw.Flush();
            }
            catch (Exception ex)
            {
                _startupError = ex;
                _startedEvent.Set();
            }
            finally
            {
                if (formatPtr != IntPtr.Zero) Marshal.FreeCoTaskMem(formatPtr);
                if (captureClient is not null) Marshal.ReleaseComObject(captureClient);
                if (audioClient is not null) Marshal.ReleaseComObject(audioClient);
                if (device is not null) Marshal.ReleaseComObject(device);
                if (enumerator is not null) Marshal.ReleaseComObject(enumerator);
            }
        }

        private static void DrainPackets(
            IAudioCaptureClient captureClient,
            BinaryWriter bw,
            int blockAlign,
            int sampleRate,
            Stopwatch sw,
            byte[] zeroChunk,
            ref long framesWritten,
            ref long dataBytesWritten)
        {
            while (captureClient.GetNextPacketSize(out uint packetFrames) == 0 && packetFrames > 0)
            {
                if (captureClient.GetBuffer(
                        out IntPtr dataPtr,
                        out uint numFrames,
                        out uint flags,
                        out _,
                        out _) != 0)
                {
                    break;
                }

                try
                {
                    // Keep WASAPI loopback aligned with wall-clock time across silent desktop intervals
                    long expectedFrames = (long)(sw.Elapsed.TotalSeconds * sampleRate);
                    long gap = expectedFrames - framesWritten - numFrames;
                    if (gap > sampleRate / 25) // >40ms drift/silence gap
                    {
                        WriteSilenceFrames(bw, gap, blockAlign, zeroChunk, ref framesWritten, ref dataBytesWritten);
                    }

                    int byteCount = checked((int)numFrames * blockAlign);
                    if ((flags & AudclntBufferFlagsSilent) != 0 || dataPtr == IntPtr.Zero)
                    {
                        WriteSilenceFrames(bw, numFrames, blockAlign, zeroChunk, ref framesWritten, ref dataBytesWritten);
                    }
                    else
                    {
                        var buffer = new byte[byteCount];
                        Marshal.Copy(dataPtr, buffer, 0, byteCount);
                        bw.Write(buffer, 0, byteCount);
                        framesWritten += numFrames;
                        dataBytesWritten += byteCount;
                    }
                }
                finally
                {
                    captureClient.ReleaseBuffer(numFrames);
                }
            }
        }

        private static void WriteSilenceFrames(
            BinaryWriter bw,
            long frameCount,
            int blockAlign,
            byte[] zeroChunk,
            ref long framesWritten,
            ref long dataBytesWritten)
        {
            long bytesRemaining = frameCount * blockAlign;
            while (bytesRemaining > 0)
            {
                int toWrite = (int)Math.Min(bytesRemaining, zeroChunk.Length);
                bw.Write(zeroChunk, 0, toWrite);
                bytesRemaining -= toWrite;
                dataBytesWritten += toWrite;
            }
            framesWritten += frameCount;
        }

        private static void WriteWavHeader(BinaryWriter bw, byte[] fmtBytes, uint dataSize)
        {
            uint riffSize = 4 + (8 + (uint)fmtBytes.Length) + (8 + dataSize);
            bw.Write("RIFF"u8);
            bw.Write(riffSize);
            bw.Write("WAVE"u8);
            bw.Write("fmt "u8);
            bw.Write((uint)fmtBytes.Length);
            bw.Write(fmtBytes);
            bw.Write("data"u8);
            bw.Write(dataSize);
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            Stop();
            _startedEvent.Dispose();
            _stopSignal.Dispose();
        }
    }

    #region Core Audio COM Interop

    private enum EDataFlow
    {
        Render = 0,
        Capture = 1,
        All = 2
    }

    private enum ERole
    {
        Console = 0,
        Multimedia = 1,
        Communications = 2
    }

    private enum AudioClientShareMode
    {
        Shared = 0,
        Exclusive = 1
    }

    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    private struct WaveFormatEx
    {
        public ushort wFormatTag;
        public ushort nChannels;
        public int nSamplesPerSec;
        public int nAvgBytesPerSec;
        public ushort nBlockAlign;
        public ushort wBitsPerSample;
        public ushort cbSize;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PropertyKey
    {
        public Guid fmtid;
        public uint pid;

        public PropertyKey(Guid fmtid, uint pid)
        {
            this.fmtid = fmtid;
            this.pid = pid;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PropVariant
    {
        public ushort vt;
        public ushort wReserved1;
        public ushort wReserved2;
        public ushort wReserved3;
        public IntPtr p;
        public IntPtr p2;

        public string? GetStringValue()
        {
            // VT_LPWSTR = 31
            return vt == 31 && p != IntPtr.Zero ? Marshal.PtrToStringUni(p) : null;
        }
    }

    [DllImport("ole32.dll")]
    private static extern int PropVariantClear(ref PropVariant pvar);

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDeviceEnumerator
    {
        [PreserveSig]
        int EnumAudioEndpoints(EDataFlow dataFlow, uint dwStateMask, out IMMDeviceCollection ppDevices);

        [PreserveSig]
        int GetDefaultAudioEndpoint(EDataFlow dataFlow, ERole role, out IMMDevice ppEndpoint);

        [PreserveSig]
        int GetDevice([MarshalAs(UnmanagedType.LPWStr)] string pwstrId, out IMMDevice ppDevice);

        [PreserveSig]
        int RegisterEndpointNotificationCallback(IntPtr pClient);

        [PreserveSig]
        int UnregisterEndpointNotificationCallback(IntPtr pClient);
    }

    [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDeviceCollection
    {
        [PreserveSig]
        int GetCount(out uint pcDevices);

        [PreserveSig]
        int Item(uint nDevice, out IMMDevice ppDevice);
    }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDevice
    {
        [PreserveSig]
        int Activate(ref Guid iid, uint dwClsCtx, IntPtr pActivationParams, [MarshalAs(UnmanagedType.IUnknown)] out object ppInterface);

        [PreserveSig]
        int OpenPropertyStore(uint stgmAccess, out IPropertyStore ppProperties);

        [PreserveSig]
        int GetId([MarshalAs(UnmanagedType.LPWStr)] out string ppstrId);

        [PreserveSig]
        int GetState(out uint pdwState);
    }

    [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPropertyStore
    {
        [PreserveSig]
        int GetCount(out uint cProps);

        [PreserveSig]
        int GetAt(uint iProp, out PropertyKey pkey);

        [PreserveSig]
        int GetValue(ref PropertyKey key, out PropVariant pv);

        [PreserveSig]
        int SetValue(ref PropertyKey key, ref PropVariant propvar);

        [PreserveSig]
        int Commit();
    }

    [ComImport, Guid("1CB9AD4C-DBFA-4C32-B178-C2F568A703B2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioClient
    {
        [PreserveSig]
        int Initialize(AudioClientShareMode shareMode, uint streamFlags, long hnsBufferDuration, long hnsPeriodicity, IntPtr pFormat, IntPtr audioSessionGuid);

        [PreserveSig]
        int GetBufferSize(out uint pNumBufferFrames);

        [PreserveSig]
        int GetStreamLatency(out long phnsLatency);

        [PreserveSig]
        int GetCurrentPadding(out uint pNumPaddingFrames);

        [PreserveSig]
        int IsFormatSupported(AudioClientShareMode shareMode, IntPtr pFormat, out IntPtr ppClosestMatch);

        [PreserveSig]
        int GetMixFormat(out IntPtr ppDeviceFormat);

        [PreserveSig]
        int GetDevicePeriod(out long phnsDefaultDevicePeriod, out long phnsMinimumDevicePeriod);

        [PreserveSig]
        int Start();

        [PreserveSig]
        int Stop();

        [PreserveSig]
        int Reset();

        [PreserveSig]
        int SetEventHandle(IntPtr eventHandle);

        [PreserveSig]
        int GetService(ref Guid riid, [MarshalAs(UnmanagedType.IUnknown)] out object ppv);
    }

    [ComImport, Guid("C8ADBD64-E71E-48A0-A4DE-185C395CD317"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioCaptureClient
    {
        [PreserveSig]
        int GetBuffer(out IntPtr ppData, out uint pNumFramesToRead, out uint pdwFlags, out ulong pu64DevicePosition, out ulong pu64QPCPosition);

        [PreserveSig]
        int ReleaseBuffer(uint numFramesRead);

        [PreserveSig]
        int GetNextPacketSize(out uint pNumFramesInNextPacket);
    }

    #endregion
}
