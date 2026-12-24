using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace DirtRadio;

internal sealed class Mixer : IDisposable
{
    private sealed class Original(float level, bool muted)
    {
        internal readonly float Level = level;
        internal bool KeepMuted = muted;
        internal bool MutedByUs;
    }

    // A process may have multiple streams, restart, or move between output devices.
    // The instance ID (unlike the session identifier or PID) is unique to a session lifetime.
    private readonly Dictionary<(int Pid, string Instance), Original> originals = new();
    private bool disposed;

    public bool Set(int volumePercent, bool muted)
    {
        lock (originals)
        {
            if (disposed) return false;
            return VisitSessions(Math.Clamp(volumePercent, 0, 100) / 100f, muted);
        }
    }

    public void Dispose()
    {
        lock (originals)
        {
            if (disposed) return;
            disposed = true;
            if (originals.Count != 0) VisitSessions(null, false);
            originals.Clear();
        }
    }

    // Enumerate on every Set, even when the target volume didn't change. Never retain an RCW
    // across calls/threads; a missing endpoint or a closed session must not block the others.
    private bool VisitSessions(float? target, bool mute)
    {
        bool found = false;
        try
        {
            using var enumerator = Own((IMMDeviceEnumerator)new MMDeviceEnumerator());
            using var devices = Own(enumerator.Value.EnumAudioEndpoints(0 /* render */, 1 /* active */));
            uint count = devices.Value.GetCount();
            for (uint i = 0; i < count; i++)
            {
                try
                {
                    using var device = Own(devices.Value.Item(i));
                    var iid = typeof(IAudioSessionManager2).GUID;
                    using var manager = Own(device.Value.Activate(ref iid, 23 /* CLSCTX_ALL */, IntPtr.Zero));
                    using var sessions = Own(manager.Value.GetSessionEnumerator());
                    int size = sessions.Value.GetCount();
                    for (int j = 0; j < size; j++)
                    {
                        try
                        {
                            using var session = Own(sessions.Value.GetSession(j));
                            if (Update((IAudioSessionControl2)session.Value, target, mute)) found = true;
                        }
                        catch (Exception) { /* Session expired or access was revoked. */ }
                    }
                }
                catch (Exception) { /* Device unplugged or disabled. */ }
            }
        }
        catch (Exception) { return false; }
        return found;
    }

    private bool Update(IAudioSessionControl2 session, float? target, bool mute)
    {
        // GetProcessId may return a valid PID with AUDCLNT_S_NO_SINGLE_PROCESS. Only S_OK
        // proves this is a single-process session. Never touch system sounds or endpoint volume.
        if (session.GetProcessId(out int pid) != 0 || !YandexProcess.IsOfficial(pid) ||
            session.GetState() == 2 /* expired */) return false;
        string instance = session.GetSessionInstanceIdentifier();
        if (string.IsNullOrEmpty(instance)) return false;

        var volume = (ISimpleAudioVolume)session;
        float level = volume.GetMasterVolume();
        bool muted = volume.GetMute() != 0;
        if (!originals.TryGetValue((pid, instance), out var original))
        {
            if (!target.HasValue) return false; // Never alter a new session during disposal.
            original = new Original(level, muted);
            originals.Add((pid, instance), original);
        }

        if (!muted) original.MutedByUs = false;
        if (muted && !original.MutedByUs) original.KeepMuted = true;
        bool shouldMute = mute || original.KeepMuted;
        if (shouldMute && !muted)
        {
            volume.SetMute(1, IntPtr.Zero);
            original.MutedByUs = true;
        }
        float wanted = target ?? original.Level;
        if (level != wanted) volume.SetMasterVolume(wanted, IntPtr.Zero);
        // Set the correct level before lifting only a mute we applied ourselves.
        if (!shouldMute && original.MutedByUs)
        {
            volume.SetMute(0, IntPtr.Zero);
            original.MutedByUs = false;
        }
        return true;
    }

    private static Com<T> Own<T>(T value) where T : class => new(value);

    private readonly struct Com<T>(T value) : IDisposable where T : class
    {
        internal T Value { get; } = value;
        public void Dispose() => Marshal.ReleaseComObject(Value);
    }

    // Windows SDK mmdeviceapi.h, audiopolicy.h, audioclient.h. COM interop translates HRESULT
    // and the final out parameter unless PreserveSig is specified. Keep all intervening slots.
    [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
    private class MMDeviceEnumerator { }

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDeviceEnumerator
    {
        IMMDeviceCollection EnumAudioEndpoints(int flow, uint state);
    }

    [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDeviceCollection
    {
        uint GetCount();
        IMMDevice Item(uint index);
    }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDevice
    {
        IAudioSessionManager2 Activate(ref Guid iid, uint context, IntPtr parameters);
    }

    [ComImport, Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioSessionManager2
    {
        void GetAudioSessionControl(ref Guid id, uint flags, out IntPtr control);
        void GetSimpleAudioVolume(ref Guid id, uint flags, out IntPtr volume);
        IAudioSessionEnumerator GetSessionEnumerator();
    }

    [ComImport, Guid("E2F5BB11-0570-40CA-ACDD-3AA01277DEE8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioSessionEnumerator
    {
        int GetCount();
        [return: MarshalAs(UnmanagedType.IUnknown)] object GetSession(int index);
    }

    [ComImport, Guid("BFB7FF88-7239-4FC9-8FA2-07C950BE9C6D"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioSessionControl2
    {
        int GetState();
        void GetDisplayName(out IntPtr name);
        void SetDisplayName(IntPtr name, IntPtr context);
        void GetIconPath(out IntPtr path);
        void SetIconPath(IntPtr path, IntPtr context);
        void GetGroupingParam(out Guid id);
        void SetGroupingParam(ref Guid id, IntPtr context);
        void RegisterAudioSessionNotification(IntPtr events);
        void UnregisterAudioSessionNotification(IntPtr events);
        void GetSessionIdentifier(out IntPtr id);
        [return: MarshalAs(UnmanagedType.LPWStr)] string GetSessionInstanceIdentifier();
        [PreserveSig] int GetProcessId(out int pid);
    }

    [ComImport, Guid("87CE5498-68D6-44E5-9215-6DA47EF883D8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ISimpleAudioVolume
    {
        void SetMasterVolume(float level, IntPtr context);
        float GetMasterVolume();
        void SetMute(int mute, IntPtr context);
        int GetMute();
    }
}
