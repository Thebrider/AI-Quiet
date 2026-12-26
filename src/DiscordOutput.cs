using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace AIQuiet
{
    // WASAPI IAudioSessionEvents. Notifications may arrive on another thread.
    [ComVisible(true), Guid("24918ACC-64B3-37C1-8CA9-74A66E9957A8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IAudioLeaseEvents
    {
        [PreserveSig] int OnDisplayNameChanged(IntPtr name, IntPtr context);
        [PreserveSig] int OnIconPathChanged(IntPtr path, IntPtr context);
        [PreserveSig] int OnSimpleVolumeChanged(float volume, [MarshalAs(UnmanagedType.Bool)] bool muted, IntPtr context);
        [PreserveSig] int OnChannelVolumeChanged(uint count, IntPtr values, uint channel, IntPtr context);
        [PreserveSig] int OnGroupingParamChanged(IntPtr group, IntPtr context);
        [PreserveSig] int OnStateChanged(int state);
        [PreserveSig] int OnSessionDisconnected(int reason);
    }

    // Only the owning MTA thread enumerates, changes and releases render sessions.
    internal sealed class DiscordOutput : IDisposable
    {
        internal abstract class Stream : IDisposable
        {
            internal readonly string Id;
            internal bool Owned;
            internal volatile bool Unmuted, Disconnected;
            protected Stream(string id) { Id = id; }
            internal abstract bool Muted { get; }
            internal abstract bool Gone { get; }
            internal abstract void Observe();
            internal abstract void SetMute(bool value);
            public abstract void Dispose();
        }

        private readonly Func<List<Stream>> enumerate;
        private readonly Dictionary<string, Stream> held = new Dictionary<string, Stream>(StringComparer.Ordinal);
        private readonly Stopwatch clock = Stopwatch.StartNew();
        private long nextScan;
        private bool running, manual, disposed;

        internal DiscordOutput() : this(Enumerate) { }
        internal DiscordOutput(Func<List<Stream>> source) { enumerate = source; }

        internal bool Begin()
        {
            if (disposed || Thread.CurrentThread.GetApartmentState() != ApartmentState.MTA) return false;
            if (running) return true;
            if (held.Count != 0 && !End()) return false;
            manual = false;
            try
            {
                AddNew();
                if (held.Count == 0) return false;
                running = true;
                return true;
            }
            catch
            {
                End(); // Roll back even if SetMute succeeded but readback failed.
                return false;
            }
        }

        internal void Check()
        {
            if (!running || manual || clock.ElapsedMilliseconds < nextScan) return;
            nextScan = clock.ElapsedMilliseconds + 250;
            try
            {
                foreach (var s in held.Values)
                {
                    if (s.Unmuted || (!s.Gone && !s.Muted))
                    {
                        s.Unmuted = manual = true;
                        return;
                    }
                }
                AddNew();
            }
            catch { /* Retry a transient device change on the next scan. Keep ownership for End. */ }
        }

        private void AddNew()
        {
            var list = enumerate();
            try
            {
                for (int i = 0; i < list.Count; ++i)
                {
                    Stream s = list[i];
                    if (held.ContainsKey(s.Id) || s.Gone) continue;
                    s.Observe();
                    held.Add(s.Id, s);
                    list[i] = null; // The lease, not the enumerator, now owns this COM reference.
                    if (s.Muted) continue;
                    if (s.Unmuted) { manual = true; break; }
                    s.Owned = true;
                    s.SetMute(true);
                    if (!s.Muted) throw new InvalidOperationException("Render session did not mute.");
                }
            }
            finally { foreach (var s in list) if (s != null) s.Dispose(); }
        }

        // If a surviving session could not be restored, retain its handle for another End.
        internal bool End()
        {
            running = false;
            foreach (var s in new List<Stream>(held.Values))
            {
                try
                {
                    if (s.Owned && !s.Unmuted && !s.Gone && s.Muted && !s.Unmuted)
                    {
                        s.SetMute(false);
                        if (s.Muted && !s.Unmuted) continue;
                    }
                }
                catch { if (!s.Disconnected && !s.Unmuted) continue; }
                held.Remove(s.Id);
                s.Dispose();
            }
            return held.Count == 0;
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            for (int attempt = 0; attempt < 3 && !End(); ++attempt) Thread.Sleep(20);
            foreach (var s in held.Values) s.Dispose();
            held.Clear();
        }

        internal static string Inspect()
        {
            try
            {
                var sessions = Enumerate();
                try
                {
                    int muted = 0;
                    foreach (var s in sessions) if (s.Muted) ++muted;
                    return "active=" + sessions.Count + " muted=" + muted;
                }
                finally { foreach (var s in sessions) s.Dispose(); }
            }
            catch { return "active=-1 muted=-1"; }
        }

        [ComVisible(true), ClassInterface(ClassInterfaceType.None)]
        private sealed class Listener : IAudioLeaseEvents
        {
            private readonly Stream stream;
            internal Listener(Stream owner) { stream = owner; }
            public int OnSimpleVolumeChanged(float volume, bool muted, IntPtr context)
            {
                // We only mute during capture. Observing an unmute permanently relinquishes
                // this session, even if the user re-mutes it between two polls.
                if (!muted) stream.Unmuted = true;
                return 0;
            }
            public int OnSessionDisconnected(int reason) { stream.Disconnected = true; return 0; }
            public int OnStateChanged(int state) { if (state == 2) stream.Disconnected = true; return 0; }
            public int OnDisplayNameChanged(IntPtr name, IntPtr context) { return 0; }
            public int OnIconPathChanged(IntPtr path, IntPtr context) { return 0; }
            public int OnChannelVolumeChanged(uint count, IntPtr values, uint channel, IntPtr context) { return 0; }
            public int OnGroupingParamChanged(IntPtr group, IntPtr context) { return 0; }
        }

        private sealed class RenderStream : Stream
        {
            private ISession session;
            private readonly uint pid;
            private Listener listener;
            private Guid context = Guid.NewGuid();
            internal RenderStream(string id, ISession value, uint process) : base(id)
            {
                session = value;
                pid = process;
            }
            internal override bool Muted
            {
                get { bool value; ((IVolume)session).GetMute(out value); return value; }
            }
            internal override bool Gone
            {
                get
                {
                    if (Disconnected) return true;
                    int state;
                    session.GetState(out state);
                    return state == 2; // An idle but surviving session still needs restoring.
                }
            }
            internal override void Observe()
            {
                var sink = new Listener(this);
                session.Register(sink);
                listener = sink;
            }
            internal override void SetMute(bool value)
            {
                uint owner;
                if (((ISession2)session).GetProcessId(out owner) != 0 || owner != pid || !Verified(owner))
                    throw new InvalidOperationException("Render session owner changed.");
                if (!Unmuted && !Gone) ((IVolume)session).SetMute(value, ref context);
            }
            public override void Dispose()
            {
                if (session == null) return;
                try { if (listener != null) session.Unregister(listener); }
                catch (COMException) { }
                finally { Release(session); session = null; listener = null; }
            }
        }

        private static readonly string Root = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Discord") + "\\";
        private static readonly Regex Install = new Regex(
            @"\A(?:(?:app|phoenix)-[0-9]+(?:\.[0-9]+){1,4}\\)?Discord\.exe\z",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        private static bool Verified(uint pid)
        {
            IntPtr process = OpenProcess(0x1000, false, pid);
            if (process == IntPtr.Zero) return false;
            try
            {
                uint n = 1024;
                var text = new StringBuilder((int)n);
                if (!QueryFullProcessImageName(process, 0, text, ref n)) return false;
                string exe = text.ToString();
                return exe.StartsWith(Root, StringComparison.OrdinalIgnoreCase) && Install.IsMatch(exe.Substring(Root.Length));
            }
            finally { CloseHandle(process); }
        }

        private static List<Stream> Enumerate()
        {
            var result = new List<Stream>();
            var ids = new HashSet<string>(StringComparer.Ordinal);
            IDevices devices = null;
            ICollection endpoints = null;
            try
            {
                devices = (IDevices)new DeviceEnumerator();
                devices.EnumAudioEndpoints(0, 1, out endpoints); // eRender, DEVICE_STATE_ACTIVE
                uint count;
                endpoints.GetCount(out count);
                for (uint i = 0; i < count; ++i)
                {
                    IDevice endpoint = null;
                    ISessionManager manager = null;
                    ISessions sessions = null;
                    try
                    {
                        endpoints.Item(i, out endpoint);
                        Guid iid = typeof(ISessionManager).GUID;
                        endpoint.Activate(ref iid, 23, IntPtr.Zero, out manager);
                        manager.GetSessionEnumerator(out sessions);
                        int n;
                        sessions.GetCount(out n);
                        for (int j = 0; j < n; ++j)
                        {
                            ISession session = null;
                            try
                            {
                                sessions.GetSession(j, out session);
                                int state;
                                session.GetState(out state);
                                if (state != 1) continue;
                                uint pid;
                                var info = (ISession2)session;
                                // A shared session's initial PID is not a reliable owner.
                                if (info.GetProcessId(out pid) != 0 || pid == 0 || !Verified(pid)) continue;
                                string id;
                                info.GetInstanceId(out id);
                                if (String.IsNullOrEmpty(id) || !ids.Add(id)) continue;
                                result.Add(new RenderStream(id, session, pid));
                                session = null;
                            }
                            finally { Release(session); }
                        }
                    }
                    finally { Release(sessions); Release(manager); Release(endpoint); }
                }
                return result;
            }
            catch
            {
                foreach (var s in result) s.Dispose();
                throw;
            }
            finally { Release(endpoints); Release(devices); }
        }
        private static void Release(object obj) { if (obj != null) Marshal.ReleaseComObject(obj); }

        [ComImport, Guid("87CE5498-68D6-44E5-9215-6DA47EF883D8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IVolume
        {
            void Unused1(); void Unused2();
            void SetMute([MarshalAs(UnmanagedType.Bool)] bool value, ref Guid context);
            void GetMute([MarshalAs(UnmanagedType.Bool)] out bool value);
        }
        [DllImport("kernel32.dll")]
        private static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        private static extern bool QueryFullProcessImageName(IntPtr process, uint flags, StringBuilder path, ref uint n);
        [DllImport("kernel32.dll")]
        private static extern bool CloseHandle(IntPtr handle);

        [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
        private class DeviceEnumerator { }
        [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IDevices { void EnumAudioEndpoints(int flow, uint mask, out ICollection devices); }
        [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface ICollection
        {
            void GetCount(out uint count);
            void Item(uint index, out IDevice device);
        }
        [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IDevice
        {
            void Activate(ref Guid iid, uint clsctx, IntPtr parameters, out ISessionManager manager);
        }
        [ComImport, Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface ISessionManager
        {
            void Unused1(); void Unused2();
            void GetSessionEnumerator(out ISessions sessions);
        }
        [ComImport, Guid("E2F5BB11-0570-40CA-ACDD-3AA01277DEE8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface ISessions
        {
            void GetCount(out int n);
            void GetSession(int i, out ISession session);
        }
        [ComImport, Guid("F4B1A599-7266-4319-A8CA-E70ACB11E8CD"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface ISession
        {
            void GetState(out int state);
            void Unused2(); void Unused3(); void Unused4(); void Unused5(); void Unused6(); void Unused7();
            void Register(IAudioLeaseEvents listener);
            void Unregister(IAudioLeaseEvents listener);
        }
        [ComImport, Guid("BFB7FF88-7239-4FC9-8FA2-07C950BE9C6D"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface ISession2
        {
            void Unused1(); void Unused2(); void Unused3(); void Unused4();
            void Unused5(); void Unused6(); void Unused7(); void Unused8();
            void Unused9(); void Unused10(); void GetInstanceId([MarshalAs(UnmanagedType.LPWStr)]out string id);
            [PreserveSig] int GetProcessId(out uint pid);
        }
    }
}
