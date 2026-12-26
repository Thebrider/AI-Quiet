using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;

namespace AIQuiet
{
    // Only the explicit compatibility mode can start a take from capture.
    // Establish a fresh, known idle baseline every time focus changes.
    sealed class CaptureEdge
    {
        bool idle;
        internal bool Began(int state)
        {
            bool began=idle && state==1;
            idle=state==0;
            return began;
        }
    }

    static class HermesAudio
    {
        static readonly string file=Path.Combine(Environment.GetFolderPath(
            Environment.SpecialFolder.LocalApplicationData),"AIQuiet","hermes-audio.txt");
        static volatile string selected=Load(file);
        internal static string Selected { get {return selected;} }

        internal static bool SameImage(string path,string other)
        {
            return !String.IsNullOrEmpty(path) && String.Equals(path,other,StringComparison.OrdinalIgnoreCase);
        }
        internal static string Load(string location)
        {
            try
            {
                var info=new FileInfo(location);
                if(!info.Exists || info.Length>4096) return null;
                string path=File.ReadAllText(location);
                if(HermesPath.Allowed(path) && SameImage(Path.GetFullPath(path),path)) return path;
            }
            catch(Exception) {}
            return null;
        }
        internal static void Save(string location,string path)
        {
            if(path==null) {File.Delete(location);return;}
            if(!HermesPath.Allowed(path) || !SameImage(Path.GetFullPath(path),path))
                throw new ArgumentException("Expected a local Hermes desktop path");
            Directory.CreateDirectory(Path.GetDirectoryName(location));
            File.WriteAllText(location,path);
        }
        internal static void Select(string path)
        {
            Save(file,path);
            selected=path;
        }

        internal static HashSet<string> OpenImages()
        {
            var images=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach(string name in HermesPath.Names)
            foreach(Process proc in Process.GetProcessesByName(name))
            using(proc)
            {
                try
                {
                    if(proc.MainWindowHandle==IntPtr.Zero) continue;
                    string path;
                    CaptureProbe.Identify((uint)proc.Id,out path);
                    if(HermesPath.Allowed(path)) images.Add(path);
                }
                catch(Exception) {}
            }
            return images;
        }
    }
}
