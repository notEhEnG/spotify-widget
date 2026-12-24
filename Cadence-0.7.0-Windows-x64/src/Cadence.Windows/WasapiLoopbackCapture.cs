using System;
using System.Runtime.InteropServices;
using System.Threading;
using Cadence.Core;

namespace Cadence.Windows;

/// <summary>Zero-dependency WASAPI shared-mode loopback sampler feeding <see cref="AudioSpectrumAnalyzer"/>.</summary>
internal sealed class WasapiLoopbackCapture : IDisposable
{
    private const uint ClsctxAll = 23;
    private const uint AudclntStreamflagsLoopback = 0x00020000;
    private const uint AudclntBufferflagsSilent = 0x00000002;
    private const ushort WaveFormatIeeeFloat = 3;
    private const ushort WaveFormatExtensible = 0xFFFE;

    private static readonly Guid ClsidMmDeviceEnumerator = new("BCDE0395-E52F-467C-8E3D-C4579291692E");
    private static readonly Guid IidAudioClient = new("1CB9AD4C-DBFA-4C32-B178-C2F568A703B2");
    private static readonly Guid IidAudioCaptureClient = new("C8ADBD64-E71E-48A0-A4DE-185C395CD317");
    private static readonly Guid SubtypeIeeeFloat = new("00000003-0000-0010-8000-00AA00389B71");

    private readonly AudioSpectrumAnalyzer _analyzer;
    private readonly object _gate = new();
    private CancellationTokenSource? _cts;
    private Thread? _thread;
    private bool _disposed;

    public WasapiLoopbackCapture(AudioSpectrumAnalyzer analyzer) => _analyzer = analyzer;

    public bool IsRunning
    {
        get { lock (_gate) return _thread is { IsAlive: true }; }
    }

    public void Start()
    {
        lock (_gate)
        {
            if (_disposed || _thread is { IsAlive: true }) return;
            _cts = new CancellationTokenSource();
            var token = _cts.Token;
            _thread = new Thread(() => CaptureLoop(token))
            {
                IsBackground = true,
                Priority = ThreadPriority.BelowNormal,
                Name = "Cadence.WasapiLoopback"
            };
            _thread.SetApartmentState(ApartmentState.MTA);
            _thread.Start();
        }
    }

    public void Stop()
    {
        Thread? thread;
        CancellationTokenSource? cts;
        lock (_gate)
        {
            thread = _thread;
            cts = _cts;
            _thread = null;
            _cts = null;
        }
        try { cts?.Cancel(); } catch { }
        try { thread?.Join(250); } catch { }
        cts?.Dispose();
        _analyzer.Reset();
    }

    public void Dispose()
    {
        lock (_gate) _disposed = true;
        Stop();
    }

    private void CaptureLoop(CancellationToken token)
    {
        var ring = new float[AudioSpectrumAnalyzer.FftSize];
        int ringPos = 0;

        while (!token.IsCancellationRequested)
        {
            IMMDeviceEnumerator? enumerator = null;
            IMMDevice? device = null;
            object? clientObj = null;
            object? captureObj = null;
            IntPtr formatPtr = IntPtr.Zero;

            try
            {
                var enumType = Type.GetTypeFromCLSID(ClsidMmDeviceEnumerator);
                if (enumType is null) return;
                enumerator = (IMMDeviceEnumerator)Activator.CreateInstance(enumType)!;
                if (enumerator.GetDefaultAudioEndpoint(0, 1, out device) != 0 || device is null)
                {
                    token.WaitHandle.WaitOne(800);
                    continue;
                }

                var iidClient = IidAudioClient;
                if (device.Activate(ref iidClient, ClsctxAll, IntPtr.Zero, out clientObj) != 0 || clientObj is not IAudioClient audioClient)
                {
                    token.WaitHandle.WaitOne(800);
                    continue;
                }

                if (audioClient.GetMixFormat(out formatPtr) != 0 || formatPtr == IntPtr.Zero)
                {
                    token.WaitHandle.WaitOne(800);
                    continue;
                }

                var fmt = Marshal.PtrToStructure<WaveFormatEx>(formatPtr);
                bool isFloat = fmt.FormatTag == WaveFormatIeeeFloat ||
                    (fmt.FormatTag == WaveFormatExtensible && ReadSubFormat(formatPtr) == SubtypeIeeeFloat);
                int channels = Math.Max(1, (int)fmt.Channels);
                int blockAlign = Math.Max(1, (int)fmt.BlockAlign);
                int bitsPerSample = fmt.BitsPerSample;

                long bufferDuration = 1_000_000; // 100 ms in 100ns units
                if (audioClient.Initialize(0, AudclntStreamflagsLoopback, bufferDuration, 0, formatPtr, IntPtr.Zero) != 0)
                {
                    token.WaitHandle.WaitOne(800);
                    continue;
                }

                var iidCap = IidAudioCaptureClient;
                if (audioClient.GetService(ref iidCap, out captureObj) != 0 || captureObj is not IAudioCaptureClient capture)
                {
                    token.WaitHandle.WaitOne(800);
                    continue;
                }

                if (audioClient.Start() != 0)
                {
                    token.WaitHandle.WaitOne(800);
                    continue;
                }

                try
                {
                    byte[]? scratch = null;
                    while (!token.IsCancellationRequested)
                    {
                        if (capture.GetNextPacketSize(out var packetFrames) != 0) break;
                        if (packetFrames == 0)
                        {
                            token.WaitHandle.WaitOne(18);
                            continue;
                        }

                        while (packetFrames > 0 && !token.IsCancellationRequested)
                        {
                            int hr = capture.GetBuffer(out var dataPtr, out var numFrames, out var flags, out _, out _);
                            if (hr != 0) break;
                            try
                            {
                                int byteCount = (int)numFrames * blockAlign;
                                if ((flags & AudclntBufferflagsSilent) != 0 || dataPtr == IntPtr.Zero || byteCount <= 0)
                                {
                                    Array.Clear(ring);
                                    ringPos = 0;
                                }
                                else
                                {
                                    if (scratch is null || scratch.Length < byteCount) scratch = new byte[byteCount];
                                    Marshal.Copy(dataPtr, scratch, 0, byteCount);
                                    int frames = (int)numFrames;
                                    for (int f = 0; f < frames; f++)
                                    {
                                        float mono = ReadMonoSample(scratch, f * blockAlign, channels, isFloat, bitsPerSample);
                                        ring[ringPos++] = mono;
                                        if (ringPos == ring.Length)
                                        {
                                            _analyzer.PushMonoSamples(ring);
                                            // 50% overlap keeps FFT updates smooth (~180 Hz effective frame feed at 48 kHz)
                                            Array.Copy(ring, ring.Length / 2, ring, 0, ring.Length / 2);
                                            ringPos = ring.Length / 2;
                                        }
                                    }
                                }
                            }
                            finally { capture.ReleaseBuffer(numFrames); }

                            if (capture.GetNextPacketSize(out packetFrames) != 0) break;
                        }
                    }
                }
                finally { audioClient.Stop(); }
            }
            catch
            {
                token.WaitHandle.WaitOne(800);
            }
            finally
            {
                if (formatPtr != IntPtr.Zero) Marshal.FreeCoTaskMem(formatPtr);
                if (captureObj is not null) Marshal.ReleaseComObject(captureObj);
                if (clientObj is not null) Marshal.ReleaseComObject(clientObj);
                if (device is not null) Marshal.ReleaseComObject(device);
                if (enumerator is not null) Marshal.ReleaseComObject(enumerator);
            }
        }
    }

    private static float ReadMonoSample(byte[] buf, int offset, int channels, bool isFloat, int bitsPerSample)
    {
        float sum = 0;
        if (isFloat && bitsPerSample == 32)
        {
            for (int c = 0; c < channels; c++)
                sum += BitConverter.ToSingle(buf, offset + c * 4);
        }
        else if (bitsPerSample == 16)
        {
            for (int c = 0; c < channels; c++)
                sum += BitConverter.ToInt16(buf, offset + c * 2) / 32768f;
        }
        return sum / channels;
    }

    private static Guid ReadSubFormat(IntPtr waveFormatExtensiblePtr)
    {
        // WAVEFORMATEXTENSIBLE: 18-byte WAVEFORMATEX + 2-byte Samples + 4-byte ChannelMask = offset 24
        byte[] bytes = new byte[16];
        Marshal.Copy(IntPtr.Add(waveFormatExtensiblePtr, 24), bytes, 0, 16);
        return new Guid(bytes);
    }

    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    private struct WaveFormatEx
    {
        public ushort FormatTag;
        public ushort Channels;
        public uint SamplesPerSec;
        public uint AvgBytesPerSec;
        public ushort BlockAlign;
        public ushort BitsPerSample;
        public ushort CbSize;
    }

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDeviceEnumerator
    {
        [PreserveSig] int EnumAudioEndpoints(int dataFlow, uint dwStateMask, out IntPtr ppDevices);
        [PreserveSig] int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice ppEndpoint);
        [PreserveSig] int GetDevice([MarshalAs(UnmanagedType.LPWStr)] string pwstrId, out IMMDevice ppDevice);
        [PreserveSig] int RegisterEndpointNotificationCallback(IntPtr pClient);
        [PreserveSig] int UnregisterEndpointNotificationCallback(IntPtr pClient);
    }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDevice
    {
        [PreserveSig] int Activate(ref Guid iid, uint dwClsCtx, IntPtr pActivationParams, [MarshalAs(UnmanagedType.IUnknown)] out object ppInterface);
        [PreserveSig] int OpenPropertyStore(uint stgmAccess, out IntPtr ppProperties);
        [PreserveSig] int GetId([MarshalAs(UnmanagedType.LPWStr)] out string ppstrId);
        [PreserveSig] int GetState(out uint pdwState);
    }

    [ComImport, Guid("1CB9AD4C-DBFA-4C32-B178-C2F568A703B2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioClient
    {
        [PreserveSig] int Initialize(int shareMode, uint streamFlags, long hnsBufferDuration, long hnsPeriodicity, IntPtr pFormat, IntPtr audioSessionGuid);
        [PreserveSig] int GetBufferSize(out uint pNumBufferFrames);
        [PreserveSig] int GetStreamLatency(out long phnsLatency);
        [PreserveSig] int GetCurrentPadding(out uint pNumPaddingFrames);
        [PreserveSig] int IsFormatSupported(int shareMode, IntPtr pFormat, out IntPtr ppClosestMatch);
        [PreserveSig] int GetMixFormat(out IntPtr ppDeviceFormat);
        [PreserveSig] int GetDevicePeriod(out long phnsDefaultDevicePeriod, out long phnsMinimumDevicePeriod);
        [PreserveSig] int Start();
        [PreserveSig] int Stop();
        [PreserveSig] int Reset();
        [PreserveSig] int SetEventHandle(IntPtr eventHandle);
        [PreserveSig] int GetService(ref Guid riid, [MarshalAs(UnmanagedType.IUnknown)] out object ppv);
    }

    [ComImport, Guid("C8ADBD64-E71E-48A0-A4DE-185C395CD317"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioCaptureClient
    {
        [PreserveSig] int GetBuffer(out IntPtr ppData, out uint pNumFramesToRead, out uint pdwFlags, out ulong pu64DevicePosition, out ulong pu64QpcPosition);
        [PreserveSig] int ReleaseBuffer(uint numFramesRead);
        [PreserveSig] int GetNextPacketSize(out uint pNumFramesInNextPacket);
    }
}
