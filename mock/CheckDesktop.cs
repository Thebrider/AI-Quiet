using System;
using System.Diagnostics;
using System.Threading;
using AIQuiet;
class CheckDesktop
{
 [MTAThread] static int Main()
 {
    Desktop.SetProcessDpiAwarenessContext(new IntPtr(-4));
    bool recording=false;
    foreach(string name in new[]{"ChatGPT","Hermes"})
    {
        int recognized=0,unrelated=0;
        foreach(Process p in Process.GetProcessesByName(name))
        using(p)
        {
            Client app=CaptureProbe.Identify((uint)p.Id);
            if(app==Client.Other || app==Client.Unknown){ unrelated++;continue; }
            recognized++;
            if(p.MainWindowHandle==IntPtr.Zero) continue;
            foreach(IntPtr hwnd in Desktop.Windows((uint)p.Id))
            {
                var ui=new Dictation(hwnd,app);
                var sw=Stopwatch.StartNew();
                Phase phase=ui.Read();
                long ms=sw.ElapsedMilliseconds;
                bool foreground=hwnd==Desktop.GetForegroundWindow();
                if(phase==Phase.Recording || phase==Phase.Starting) recording=true;
                Console.WriteLine("{0}: phase={1} foreground={2} center={3} lookup={4}ms",app,phase,foreground,
                  foreground && phase==Phase.Idle && ui.CenterHit(),ms);
            }
        }
        Console.WriteLine("{0}: matched={1} others={2}", name,recognized,unrelated);
    }
    var channel=Channel.Locate();
    if(channel!=null) Console.WriteLine("Discord connected={0} muted={1} deafened={2}",
            channel.Connected,Channel.On(channel.Mic),Channel.On(channel.Deaf));
    using(var probe=new CaptureProbe()) Console.WriteLine("Audio capture: Codex={0} Hermes={1}",probe.Read(Client.Codex),probe.Read(Client.Hermes));
    return recording ? 2 : 0;
 }
}
