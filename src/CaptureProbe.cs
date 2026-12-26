using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace AIQuiet
{
    internal enum Client { Unknown=-1, Other=0, Codex=1, Hermes=2 }

    // Both the window owner and the audio service use the desktop executable.
    // Neither a bare "hermes.exe" (also the CLI) nor electron.exe identifies it.
    internal static class HermesPath
    {
        internal static readonly string[] Names = { "Hermes","Hermes Agent","Hermes Desktop",
            "Hermes Light","hermes-canary","hermes-light-canary" };

        private static readonly string configured = Environment.GetEnvironmentVariable("AIQUIET_HERMES_EXE");
        private static readonly HashSet<string> locations = BuildLocations(
            configured,
            Environment.GetEnvironmentVariable("HERMES_HOME"),
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles));
        private static readonly Stopwatch clock = Stopwatch.StartNew();
        private static string cachedPath;
        private static long validUntil;

        private static readonly HashSet<string> desktopProducts = new HashSet<string>(
            StringComparer.OrdinalIgnoreCase) {
            "Hermes", "Hermes Desktop", "Hermes Agent", "Hermes Light",
            "Hermes Canary", "Hermes Agent Canary", "Hermes Light Canary"
        };

        // This is only a shortlist. A name alone never starts a recording.
        private static bool Candidate(string path)
        {
            if (String.IsNullOrEmpty(path) || path.Length < 4 || path[1] != ':' ||
                path[2] != '\\' || !Char.IsLetter(path[0]) || path.IndexOf(':', 2) >= 0)
                return false;
            foreach(string name in Names)
                if(path.EndsWith(@"\"+name+".exe", StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        internal static bool Allowed(string path, string choice, HashSet<string> paths)
        {
            return Candidate(path) && (String.IsNullOrWhiteSpace(choice) || paths.Contains(path));
        }
        internal static bool Allowed(string path) { return Allowed(path,configured,locations); }

        internal static HashSet<string> BuildLocations(string configured, string home,
            string profile, string localData, string programFiles)
        {
            var result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            // An explicit choice is exclusive. A typo cannot select a different installation.
            if (!String.IsNullOrWhiteSpace(configured))
            {
                Add(result, configured, "");
                return result;
            }
            foreach (string build in new[] { "win-unpacked", "win-arm64-unpacked", "win-ia32-unpacked" })
            {
                string tail = Path.Combine(@"hermes-agent\apps\desktop\release", build, "Hermes.exe");
                Add(result, home, tail);
                Add(result, profile, Path.Combine(".hermes", tail));
                Add(result, localData, Path.Combine("hermes", tail));
            }
            Add(result, localData, @"Programs\Hermes\Hermes.exe");
            Add(result, programFiles, @"Hermes\Hermes.exe");
            return result;
        }

        private static void Add(HashSet<string> result, string root, string suffix)
        {
            if (String.IsNullOrWhiteSpace(root)) return;
            try
            {
                root = Environment.ExpandEnvironmentVariables(root.Trim().Trim('"')).Replace('/', '\\');
                // Never resolve a relative path against the launcher's working directory.
                if (root.Length < 3 || root[1] != ':' || root[2] != '\\' ||
                    !Char.IsLetter(root[0]) || root.IndexOf(':', 2) >= 0) return;
                string path = Path.GetFullPath(Path.Combine(root, suffix));
                if (Candidate(path)) result.Add(path);
            }
            catch (ArgumentException) { }
            catch (NotSupportedException) { }
            catch (IOException) { }
        }

        internal static bool Matches(string path)
        {
            if (!Candidate(path)) return false;
            bool known = locations.Contains(path);
            if (!String.IsNullOrWhiteSpace(configured) && !known) return false;
            lock (locations)
            {
                if (clock.ElapsedMilliseconds < validUntil &&
                    String.Equals(path, cachedPath, StringComparison.OrdinalIgnoreCase)) return true;
                // Check only the running image and its own Electron resources.
                // No directory scan, shortcut enumeration or profile access.
                try
                {
                    string resources = Path.Combine(Path.GetDirectoryName(path), "resources");
                    if (!File.Exists(Path.Combine(resources, "app.asar")))
                        return false;
                    var version = FileVersionInfo.GetVersionInfo(path);
                    if (!desktopProducts.Contains(version.ProductName)) return false;
                    // Retain compatibility with explicit paths and earlier standard
                    // installations. Else require another Hermes-specific signal.
                    if (!known &&
                        !String.Equals(version.CompanyName, "Nous Research", StringComparison.OrdinalIgnoreCase) &&
                        !String.Equals(version.CompanyName, "Nous Research Inc.", StringComparison.OrdinalIgnoreCase) &&
                        !File.Exists(Path.Combine(resources, "app.asar.unpacked", "dist", ".hermes-product")))
                        return false;
                    cachedPath = path;
                    validUntil = clock.ElapsedMilliseconds + 30000;
                    return true;
                }
                catch (IOException) { return false; }
                catch (UnauthorizedAccessException) { return false; }
                catch (System.ComponentModel.Win32Exception) { return false; }
            }
        }
    }

    // Call Read and Dispose on the same MTA worker. Reads audio session
    // metadata only. Never creates an audio stream or accesses sample buffers.
    public sealed class CaptureProbe : IDisposable
    {
        private readonly List<ISessionManager> managers = new List<ISessionManager>();
        private readonly Stopwatch clock = Stopwatch.StartNew();
        private long refreshAt;
        private bool partial, disposed;

        // Only accept sessions belonging to the expected desktop client.
        // Never interpret -1 as a request to unmute the user.
        public int Read() { return Read(Client.Codex); }
        internal int Read(Client expected, string image=null)
        {
            if (expected!=Client.Codex && expected!=Client.Hermes) return -1;
            if (disposed || Thread.CurrentThread.GetApartmentState() != ApartmentState.MTA)
                return -1;
            try
            {
                if (clock.ElapsedMilliseconds >= refreshAt) Refresh();
                bool unknown = partial || managers.Count==0;
                foreach (ISessionManager manager in managers)
                {
                    try
                    {
                        int result = Scan(manager,expected,image);
                        if (result > 0) return 1;
                        if (result < 0) unknown = true;
                    }
                    catch (COMException)
                    {
                        unknown = true;
                        refreshAt = Math.Min(refreshAt, clock.ElapsedMilliseconds + 500);
                    }
                }
                return unknown ? -1 : 0;
            }
            catch (Exception)
            {
                partial = true;
                refreshAt = clock.ElapsedMilliseconds + 500;
                return -1;
            }
        }

        private void Refresh()
        {
            Clear();
            partial = false;
            IDevices devices = null;
            ICollection endpoints = null;
            try
            {
                devices = (IDevices)new DeviceEnumerator();
                devices.EnumAudioEndpoints(1, 1, out endpoints); // eCapture, DEVICE_STATE_ACTIVE
                uint count;
                endpoints.GetCount(out count);
                for (uint i = 0; i < count; ++i)
                {
                    IDevice device = null;
                    try
                    {
                        endpoints.Item(i, out device);
                        Guid iid = typeof(ISessionManager).GUID;
                        ISessionManager manager;
                        device.Activate(ref iid, 23, IntPtr.Zero, out manager);
                        managers.Add(manager);
                    }
                    catch (COMException) { partial = true; }
                    finally { Release(device); }
                }
                refreshAt = clock.ElapsedMilliseconds + (partial || count == 0 ? 500 : 2500);
            }
            finally { Release(endpoints); Release(devices); }
        }

        private static int Scan(ISessionManager manager,Client expected,string image)
        {
            ISessions sessions = null;
            bool unknown = false;
            try
            {
                manager.GetSessionEnumerator(out sessions);
                int count;
                sessions.GetCount(out count);
                for (int i = 0; i < count; ++i)
                {
                    ISession session = null;
                    try
                    {
                        sessions.GetSession(i, out session);
                        int state;
                        session.GetState(out state);
                        if (state != 1) continue; // AudioSessionStateActive
                        uint pid;
                        int hr = ((ISession2)session).GetProcessId(out pid);
                        // AUDCLNT_S_NO_SINGLE_PROCESS reports the first owner of
                        // a shared stream, not the current speaker. Ignore it.
                        if (hr == 0x0889000D) continue;
                        if (hr != 0 || pid == 0) { unknown = true; continue; }
                        string path;
                        Client match = Inspect(pid,out path,image!=null);
                        // For a specific Hermes window even another genuine build is unrelated.
                        if (image!=null)
                        {
                            if(HermesAudio.SameImage(image,path)) return 1;
                            if(path==null) unknown=true;
                            continue;
                        }
                        if (match == expected) return 1;
                        if (match == Client.Unknown) unknown = true;
                    }
                    catch (COMException) { unknown = true; }
                    finally { Release(session); }
                }
            }
            finally { Release(sessions); }
            return unknown ? -1 : 0;
        }

        internal static Client Identify(uint pid)
        {
            string ignored;
            return Identify(pid,out ignored);
        }
        internal static Client Identify(uint pid,out string image)
        {
            return Inspect(pid,out image,false);
        }

        // Comparing a pinned path does not require opening the Electron package
        // or reading version metadata on every audio poll.
        private static Client Inspect(uint pid,out string image,bool pathOnly)
        {
            image=null;
            IntPtr process = OpenProcess(0x1000, false, pid); // PROCESS_QUERY_LIMITED_INFORMATION
            if (process == IntPtr.Zero) return Client.Unknown;
            try
            {
                uint length=1024;
                var path=new StringBuilder((int)length);
                if (!QueryFullProcessImageName(process,0,path,ref length)) return Client.Unknown;
                string exe=image=path.ToString();
                if(pathOnly) return Client.Other;
                if (HermesPath.Matches(exe))
                    return Client.Hermes;
                if (!exe.EndsWith(@"\app\ChatGPT.exe",StringComparison.OrdinalIgnoreCase)) return Client.Other;
                length=128;
                var name = new StringBuilder((int)length);
                int rc = GetPackageFamilyName(process, ref length, name);
                if (rc == 15700) return Client.Other;
                if (rc != 0) return Client.Unknown;
                return String.Equals(name.ToString(), "OpenAI.Codex_2p2nqsd0c76g0",
                                   StringComparison.OrdinalIgnoreCase) ? Client.Codex : Client.Other;
            }
            finally { CloseHandle(process); }
        }

        public void Dispose()
        {
            disposed = true;
            Clear();
        }

        private void Clear()
        {
            foreach (ISessionManager m in managers) Release(m);
            managers.Clear();
        }

        private static void Release(object obj)
        {
            if (obj != null) Marshal.ReleaseComObject(obj);
        }

        [DllImport("kernel32.dll")]
        private static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        private static extern int GetPackageFamilyName(IntPtr process, ref uint n, StringBuilder name);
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
        private interface ISession { void GetState(out int state); }
        [ComImport, Guid("BFB7FF88-7239-4FC9-8FA2-07C950BE9C6D"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface ISession2
        {
            void Unused1(); void Unused2(); void Unused3(); void Unused4();
            void Unused5(); void Unused6(); void Unused7(); void Unused8();
            void Unused9(); void Unused10(); void Unused11();
            [PreserveSig] int GetProcessId(out uint pid);
        }
    }
}
