using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;

namespace Cadence.Windows;

internal sealed record PlaybackOutputDevice(string Id, string Name, bool IsDefault, int VolumePercent, bool IsMuted);

internal sealed record AppAudioVolumeState(bool HasAppSession, string Label, int VolumePercent, bool IsMuted);

internal sealed class AudioBridge
{
    private const uint DeviceStateActive = 0x00000001;
    private const uint StgmRead = 0x00000000;
    private const uint ClsctxAll = 23;

    private static readonly Guid ClsidMmDeviceEnumerator = new("BCDE0395-E52F-467C-8E3D-C4579291692E");
    private static readonly Guid ClsidPolicyConfig = new("870AF99C-171D-4F9E-AF0D-E63DF40C2BC9");
    private static readonly Guid IidAudioEndpointVolume = new("5CDF2C82-841E-4546-9722-0CF74078229A");
    private static readonly Guid IidAudioSessionManager2 = new("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F");
    private static readonly PropertyKey PkeyFriendlyName = new(new Guid("A45C254E-DF1C-4EFD-8020-67D146A850E0"), 14);

    private readonly bool _demo;
    private int _demoSpotifyVolume = 76;
    private bool _demoSpotifyMuted;
    private int _demoMasterVolume = 48;
    private bool _demoMasterMuted;
    private string _demoDefaultDeviceId = "demo-headphones";

    public AudioBridge(bool demo) => _demo = demo;

    public IReadOnlyList<PlaybackOutputDevice> GetPlaybackDevices()
    {
        if (_demo)
        {
            return
            [
                new("demo-headphones", "Studio Headphones (Demo)", _demoDefaultDeviceId == "demo-headphones", _demoMasterVolume, _demoMasterMuted),
                new("demo-speakers", "Desktop Speakers (Demo)", _demoDefaultDeviceId == "demo-speakers", _demoMasterVolume, _demoMasterMuted)
            ];
        }

        var devices = new List<PlaybackOutputDevice>();
        IMMDeviceEnumerator? enumerator = null;
        try
        {
            enumerator = CreateEnumerator();
            string? defaultId = GetDefaultId(enumerator);
            if (enumerator.EnumAudioEndpoints(0, DeviceStateActive, out var collection) != 0 || collection is null)
                return devices;

            try
            {
                if (collection.GetCount(out var count) != 0) return devices;
                for (uint i = 0; i < count; i++)
                {
                    if (collection.Item(i, out var dev) != 0 || dev is null) continue;
                    try
                    {
                        if (dev.GetId(out var id) != 0 || string.IsNullOrWhiteSpace(id)) continue;
                        string name = ReadFriendlyName(dev);
                        var (vol, muted) = ReadEndpointVolume(dev);
                        devices.Add(new PlaybackOutputDevice(id, name, string.Equals(id, defaultId, StringComparison.OrdinalIgnoreCase), vol, muted));
                    }
                    finally { Marshal.ReleaseComObject(dev); }
                }
            }
            finally { Marshal.ReleaseComObject(collection); }
        }
        catch { }
        finally { if (enumerator is not null) Marshal.ReleaseComObject(enumerator); }

        return devices.OrderByDescending(d => d.IsDefault).ThenBy(d => d.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    public bool SwitchPlaybackDevice(string deviceId)
    {
        if (_demo)
        {
            _demoDefaultDeviceId = deviceId;
            return true;
        }

        IPolicyConfig? policy = null;
        try
        {
            var type = Type.GetTypeFromCLSID(ClsidPolicyConfig);
            if (type is null) return false;
            policy = Activator.CreateInstance(type) as IPolicyConfig;
            if (policy is null) return false;

            int hr0 = policy.SetDefaultEndpoint(deviceId, 0);
            int hr1 = policy.SetDefaultEndpoint(deviceId, 1);
            int hr2 = policy.SetDefaultEndpoint(deviceId, 2);
            return hr0 == 0 || hr1 == 0 || hr2 == 0;
        }
        catch { return false; }
        finally { if (policy is not null) Marshal.ReleaseComObject(policy); }
    }

    public (int VolumePercent, bool IsMuted) GetMasterVolume()
    {
        if (_demo) return (_demoMasterVolume, _demoMasterMuted);

        IMMDeviceEnumerator? enumerator = null;
        IMMDevice? dev = null;
        try
        {
            enumerator = CreateEnumerator();
            if (enumerator.GetDefaultAudioEndpoint(0, 1, out dev) != 0 || dev is null) return (0, false);
            return ReadEndpointVolume(dev);
        }
        catch { return (0, false); }
        finally
        {
            if (dev is not null) Marshal.ReleaseComObject(dev);
            if (enumerator is not null) Marshal.ReleaseComObject(enumerator);
        }
    }

    public int SetMasterVolume(int percent)
    {
        int clamped = Math.Clamp(percent, 0, 100);
        if (_demo) { _demoMasterVolume = clamped; if (clamped > 0) _demoMasterMuted = false; return clamped; }

        WithMasterEndpoint(ep =>
        {
            var ctx = Guid.Empty;
            ep.SetMasterVolumeLevelScalar(clamped / 100f, ref ctx);
            if (clamped > 0) ep.SetMute(false, ref ctx);
        });
        return clamped;
    }

    public bool ToggleMasterMute()
    {
        if (_demo) { _demoMasterMuted = !_demoMasterMuted; return _demoMasterMuted; }

        bool result = false;
        WithMasterEndpoint(ep =>
        {
            ep.GetMute(out var muted);
            result = !muted;
            var ctx = Guid.Empty;
            ep.SetMute(result, ref ctx);
        });
        return result;
    }

    public AppAudioVolumeState GetSpotifyVolume()
    {
        if (_demo) return new(true, "Spotify", _demoSpotifyVolume, _demoSpotifyMuted);

        AppAudioVolumeState? found = null;
        VisitSpotifySessions(vol =>
        {
            if (found is not null) return;
            vol.GetMasterVolume(out var scalar);
            vol.GetMute(out var muted);
            found = new(true, "Spotify", (int)Math.Round(scalar * 100), muted);
        });
        if (found is not null) return found;

        var (masterVol, masterMuted) = GetMasterVolume();
        return new(false, "Master", masterVol, masterMuted);
    }

    public AppAudioVolumeState SetSpotifyOrMasterVolume(int percent, bool allowMasterFallback = true)
    {
        int clamped = Math.Clamp(percent, 0, 100);
        if (_demo)
        {
            _demoSpotifyVolume = clamped;
            if (clamped > 0) _demoSpotifyMuted = false;
            return new(true, "Spotify", _demoSpotifyVolume, _demoSpotifyMuted);
        }

        int updated = VisitSpotifySessions(vol =>
        {
            var ctx = Guid.Empty;
            vol.SetMasterVolume(clamped / 100f, ref ctx);
            if (clamped > 0) vol.SetMute(false, ref ctx);
        });
        if (updated > 0) return new(true, "Spotify", clamped, false);
        if (!allowMasterFallback) return GetSpotifyVolume();

        SetMasterVolume(clamped);
        return new(false, "Master", clamped, false);
    }

    public AppAudioVolumeState AdjustSpotifyOrMasterVolume(int deltaPercent)
    {
        var current = GetSpotifyVolume();
        return SetSpotifyOrMasterVolume(current.VolumePercent + deltaPercent);
    }

    public AppAudioVolumeState ToggleSpotifyOrMasterMute(bool allowMasterFallback = true)
    {
        if (_demo)
        {
            _demoSpotifyMuted = !_demoSpotifyMuted;
            return new(true, "Spotify", _demoSpotifyVolume, _demoSpotifyMuted);
        }

        bool? nextMute = null;
        int currentVol = 100;
        int updated = VisitSpotifySessions(vol =>
        {
            if (!nextMute.HasValue)
            {
                vol.GetMute(out var m);
                vol.GetMasterVolume(out var s);
                currentVol = (int)Math.Round(s * 100);
                nextMute = !m;
            }
            var ctx = Guid.Empty;
            vol.SetMute(nextMute.Value, ref ctx);
        });
        if (updated > 0) return new(true, "Spotify", currentVol, nextMute ?? false);
        if (!allowMasterFallback) return GetSpotifyVolume();

        bool masterMuted = ToggleMasterMute();
        var (volPct, _) = GetMasterVolume();
        return new(false, "Master", volPct, masterMuted);
    }

    private static int VisitSpotifySessions(Action<ISimpleAudioVolume> action)
    {
        int matched = 0;
        IMMDeviceEnumerator? enumerator = null;
        IMMDevice? dev = null;
        object? mgrObj = null;
        IAudioSessionEnumerator? sessionEnum = null;

        try
        {
            enumerator = CreateEnumerator();
            if (enumerator.GetDefaultAudioEndpoint(0, 1, out dev) != 0 || dev is null) return 0;
            var iid = IidAudioSessionManager2;
            if (dev.Activate(ref iid, ClsctxAll, IntPtr.Zero, out mgrObj) != 0 || mgrObj is not IAudioSessionManager2 mgr) return 0;
            if (mgr.GetSessionEnumerator(out sessionEnum) != 0 || sessionEnum is null) return 0;

            sessionEnum.GetCount(out var count);
            for (int i = 0; i < count; i++)
            {
                if (sessionEnum.GetSession(i, out var ctrl) != 0 || ctrl is null) continue;
                try
                {
                    if (ctrl is not IAudioSessionControl2 ctrl2 || ctrl is not ISimpleAudioVolume vol) continue;
                    ctrl2.GetProcessId(out var pid);
                    if (pid == 0) continue;
                    if (!IsSpotifyProcess((int)pid)) continue;
                    action(vol);
                    matched++;
                }
                finally { Marshal.ReleaseComObject(ctrl); }
            }
        }
        catch { }
        finally
        {
            if (sessionEnum is not null) Marshal.ReleaseComObject(sessionEnum);
            if (mgrObj is not null) Marshal.ReleaseComObject(mgrObj);
            if (dev is not null) Marshal.ReleaseComObject(dev);
            if (enumerator is not null) Marshal.ReleaseComObject(enumerator);
        }

        return matched;
    }

    private static bool IsSpotifyProcess(int pid)
    {
        try
        {
            using var p = Process.GetProcessById(pid);
            return p.ProcessName.Equals("Spotify", StringComparison.OrdinalIgnoreCase);
        }
        catch { return false; }
    }

    private static void WithMasterEndpoint(Action<IAudioEndpointVolume> action)
    {
        IMMDeviceEnumerator? enumerator = null;
        IMMDevice? dev = null;
        object? epObj = null;
        try
        {
            enumerator = CreateEnumerator();
            if (enumerator.GetDefaultAudioEndpoint(0, 1, out dev) != 0 || dev is null) return;
            var iid = IidAudioEndpointVolume;
            if (dev.Activate(ref iid, ClsctxAll, IntPtr.Zero, out epObj) == 0 && epObj is IAudioEndpointVolume ep)
                action(ep);
        }
        catch { }
        finally
        {
            if (epObj is not null) Marshal.ReleaseComObject(epObj);
            if (dev is not null) Marshal.ReleaseComObject(dev);
            if (enumerator is not null) Marshal.ReleaseComObject(enumerator);
        }
    }

    private static IMMDeviceEnumerator CreateEnumerator()
    {
        var type = Type.GetTypeFromCLSID(ClsidMmDeviceEnumerator)
            ?? throw new InvalidOperationException("MMDeviceEnumerator unavailable.");
        return (IMMDeviceEnumerator)Activator.CreateInstance(type)!;
    }

    private static string? GetDefaultId(IMMDeviceEnumerator enumerator)
    {
        if (enumerator.GetDefaultAudioEndpoint(0, 1, out var dev) != 0 || dev is null) return null;
        try { return dev.GetId(out var id) == 0 ? id : null; }
        finally { Marshal.ReleaseComObject(dev); }
    }

    private static string ReadFriendlyName(IMMDevice dev)
    {
        if (dev.OpenPropertyStore(StgmRead, out var store) != 0 || store is null) return "Audio Output";
        try
        {
            var key = PkeyFriendlyName;
            if (store.GetValue(ref key, out var pv) == 0)
            {
                try { return pv.GetString() ?? "Audio Output"; }
                finally { PropVariantClear(ref pv); }
            }
        }
        finally { Marshal.ReleaseComObject(store); }
        return "Audio Output";
    }

    private static (int Volume, bool Muted) ReadEndpointVolume(IMMDevice dev)
    {
        object? epObj = null;
        try
        {
            var iid = IidAudioEndpointVolume;
            if (dev.Activate(ref iid, ClsctxAll, IntPtr.Zero, out epObj) != 0 || epObj is not IAudioEndpointVolume ep) return (0, false);
            ep.GetMasterVolumeLevelScalar(out var scalar);
            ep.GetMute(out var muted);
            return ((int)Math.Round(scalar * 100), muted);
        }
        catch { return (0, false); }
        finally { if (epObj is not null) Marshal.ReleaseComObject(epObj); }
    }

    [DllImport("ole32.dll")]
    private static extern int PropVariantClear(ref PropVariant pvar);

    [StructLayout(LayoutKind.Sequential)]
    private struct PropertyKey(Guid fmtid, int pid)
    {
        public Guid Fmtid = fmtid;
        public int Pid = pid;
    }

    [StructLayout(LayoutKind.Explicit)]
    private struct PropVariant
    {
        [FieldOffset(0)] public ushort Vt;
        [FieldOffset(8)] public IntPtr PtrVal;
        public readonly string? GetString() => Vt == 31 && PtrVal != IntPtr.Zero ? Marshal.PtrToStringUni(PtrVal) : null;
    }

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDeviceEnumerator
    {
        [PreserveSig] int EnumAudioEndpoints(int dataFlow, uint dwStateMask, out IMMDeviceCollection ppDevices);
        [PreserveSig] int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice ppEndpoint);
        [PreserveSig] int GetDevice([MarshalAs(UnmanagedType.LPWStr)] string pwstrId, out IMMDevice ppDevice);
        [PreserveSig] int RegisterEndpointNotificationCallback(IntPtr pClient);
        [PreserveSig] int UnregisterEndpointNotificationCallback(IntPtr pClient);
    }

    [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDeviceCollection
    {
        [PreserveSig] int GetCount(out uint pcDevices);
        [PreserveSig] int Item(uint nDevice, out IMMDevice ppDevice);
    }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDevice
    {
        [PreserveSig] int Activate(ref Guid iid, uint dwClsCtx, IntPtr pActivationParams, [MarshalAs(UnmanagedType.IUnknown)] out object ppInterface);
        [PreserveSig] int OpenPropertyStore(uint stgmAccess, out IPropertyStore ppProperties);
        [PreserveSig] int GetId([MarshalAs(UnmanagedType.LPWStr)] out string ppstrId);
        [PreserveSig] int GetState(out uint pdwState);
    }

    [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPropertyStore
    {
        [PreserveSig] int GetCount(out uint cProps);
        [PreserveSig] int GetAt(uint iProp, out PropertyKey pkey);
        [PreserveSig] int GetValue(ref PropertyKey key, out PropVariant pv);
        [PreserveSig] int SetValue(ref PropertyKey key, ref PropVariant pv);
        [PreserveSig] int Commit();
    }

    [ComImport, Guid("F8679F50-850A-41CF-9C72-430F290290C8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPolicyConfig
    {
        [PreserveSig] int GetMixFormat([MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName, out IntPtr ppFormat);
        [PreserveSig] int GetDeviceFormat([MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName, bool bDefault, out IntPtr ppFormat);
        [PreserveSig] int ResetDeviceFormat([MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName);
        [PreserveSig] int SetDeviceFormat([MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName, IntPtr pEndpointFormat, IntPtr mixFormat);
        [PreserveSig] int GetProcessingPeriod([MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName, bool bDefault, IntPtr pmftDefaultPeriod, IntPtr pmftMinimumPeriod);
        [PreserveSig] int SetProcessingPeriod([MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName, IntPtr pmftPeriod);
        [PreserveSig] int GetShareMode([MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName, IntPtr pMode);
        [PreserveSig] int SetShareMode([MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName, IntPtr mode);
        [PreserveSig] int GetPropertyValue([MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName, bool bFxStore, ref PropertyKey key, out PropVariant pv);
        [PreserveSig] int SetPropertyValue([MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName, bool bFxStore, ref PropertyKey key, ref PropVariant pv);
        [PreserveSig] int SetDefaultEndpoint([MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName, int eRole);
        [PreserveSig] int SetEndpointVisibility([MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName, bool bVisible);
    }

    [ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioEndpointVolume
    {
        [PreserveSig] int RegisterControlChangeNotify(IntPtr pNotify);
        [PreserveSig] int UnregisterControlChangeNotify(IntPtr pNotify);
        [PreserveSig] int GetChannelCount(out uint pnChannelCount);
        [PreserveSig] int SetMasterVolumeLevel(float fLevelDB, ref Guid pguidEventContext);
        [PreserveSig] int SetMasterVolumeLevelScalar(float fLevel, ref Guid pguidEventContext);
        [PreserveSig] int GetMasterVolumeLevel(out float pfLevelDB);
        [PreserveSig] int GetMasterVolumeLevelScalar(out float pfLevel);
        [PreserveSig] int SetChannelVolumeLevel(uint nChannel, float fLevelDB, ref Guid pguidEventContext);
        [PreserveSig] int SetChannelVolumeLevelScalar(uint nChannel, float fLevel, ref Guid pguidEventContext);
        [PreserveSig] int GetChannelVolumeLevel(uint nChannel, out float pfLevelDB);
        [PreserveSig] int GetChannelVolumeLevelScalar(uint nChannel, out float pfLevel);
        [PreserveSig] int SetMute([MarshalAs(UnmanagedType.Bool)] bool bMute, ref Guid pguidEventContext);
        [PreserveSig] int GetMute([MarshalAs(UnmanagedType.Bool)] out bool pbMute);
    }

    [ComImport, Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioSessionManager2
    {
        [PreserveSig] int GetAudioSessionControl(IntPtr audioSessionGuid, uint streamFlags, out IAudioSessionControl sessionControl);
        [PreserveSig] int GetSimpleAudioVolume(IntPtr audioSessionGuid, uint streamFlags, out ISimpleAudioVolume audioVolume);
        [PreserveSig] int GetSessionEnumerator(out IAudioSessionEnumerator sessionEnum);
        [PreserveSig] int RegisterSessionNotification(IntPtr sessionNotification);
        [PreserveSig] int UnregisterSessionNotification(IntPtr sessionNotification);
        [PreserveSig] int RegisterDuckNotification([MarshalAs(UnmanagedType.LPWStr)] string sessionId, IntPtr duckNotification);
        [PreserveSig] int UnregisterDuckNotification(IntPtr duckNotification);
    }

    [ComImport, Guid("E2F5BB11-0570-40CA-ACDD-3AA01277DEE8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioSessionEnumerator
    {
        [PreserveSig] int GetCount(out int sessionCount);
        [PreserveSig] int GetSession(int sessionCount, out IAudioSessionControl session);
    }

    [ComImport, Guid("F4B1A599-7266-4319-A8CA-E70ACB11E8CD"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioSessionControl
    {
        [PreserveSig] int GetState(out int pRetVal);
        [PreserveSig] int GetDisplayName([MarshalAs(UnmanagedType.LPWStr)] out string pRetVal);
        [PreserveSig] int SetDisplayName([MarshalAs(UnmanagedType.LPWStr)] string value, ref Guid eventContext);
        [PreserveSig] int GetIconPath([MarshalAs(UnmanagedType.LPWStr)] out string pRetVal);
        [PreserveSig] int SetIconPath([MarshalAs(UnmanagedType.LPWStr)] string value, ref Guid eventContext);
        [PreserveSig] int GetGroupingParam(out Guid pRetVal);
        [PreserveSig] int SetGroupingParam(ref Guid @override, ref Guid eventContext);
        [PreserveSig] int RegisterAudioSessionNotification(IntPtr newNotifications);
        [PreserveSig] int UnregisterAudioSessionNotification(IntPtr newNotifications);
    }

    [ComImport, Guid("BFB7FF88-7239-4FC9-8FA2-07C950BE9C6D"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioSessionControl2
    {
        [PreserveSig] int GetState(out int pRetVal);
        [PreserveSig] int GetDisplayName([MarshalAs(UnmanagedType.LPWStr)] out string pRetVal);
        [PreserveSig] int SetDisplayName([MarshalAs(UnmanagedType.LPWStr)] string value, ref Guid eventContext);
        [PreserveSig] int GetIconPath([MarshalAs(UnmanagedType.LPWStr)] out string pRetVal);
        [PreserveSig] int SetIconPath([MarshalAs(UnmanagedType.LPWStr)] string value, ref Guid eventContext);
        [PreserveSig] int GetGroupingParam(out Guid pRetVal);
        [PreserveSig] int SetGroupingParam(ref Guid @override, ref Guid eventContext);
        [PreserveSig] int RegisterAudioSessionNotification(IntPtr newNotifications);
        [PreserveSig] int UnregisterAudioSessionNotification(IntPtr newNotifications);
        [PreserveSig] int GetSessionIdentifier([MarshalAs(UnmanagedType.LPWStr)] out string pRetVal);
        [PreserveSig] int GetSessionInstanceIdentifier([MarshalAs(UnmanagedType.LPWStr)] out string pRetVal);
        [PreserveSig] int GetProcessId(out uint pRetVal);
        [PreserveSig] int IsSystemSoundsSession();
        [PreserveSig] int SetDuckingPreference([MarshalAs(UnmanagedType.Bool)] bool optOut);
    }

    [ComImport, Guid("87CE5498-68D6-44E5-9215-6DA47EF883D8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ISimpleAudioVolume
    {
        [PreserveSig] int SetMasterVolume(float fLevel, ref Guid eventContext);
        [PreserveSig] int GetMasterVolume(out float pfLevel);
        [PreserveSig] int SetMute([MarshalAs(UnmanagedType.Bool)] bool bMute, ref Guid eventContext);
        [PreserveSig] int GetMute([MarshalAs(UnmanagedType.Bool)] out bool pbMute);
    }
}
