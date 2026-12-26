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
    foreach(string name in new[]{"ChatGPT","Hermes","Hermes Agent","Hermes Desktop","Hermes Light","hermes-canary","hermes-light-canary"})
    {
        int recognized=0,unrelated=0;
        foreach(Process p in Process.GetProcessesByName(name))
        using(p)
        {
            if(p.MainWindowHandle==IntPtr.Zero) continue;
            bool matched=false;
            foreach(IntPtr hwnd in Desktop.Windows((uint)p.Id))
            {
                var ui=Dictation.Open(hwnd);
                if(ui==null) continue;
                matched=true;
                Client app=ui.App;
                if(ui.ByAudio)
                {
                    using(var audio=new CaptureProbe())
                    {
                        int state=audio.Read(app,ui.Image);
                        Console.WriteLine("Hermes mic mode: capture={0}", state);
                        if(state!=0) recording=true;
                    }
                    continue;
                }
                var sw=Stopwatch.StartNew();
                Phase phase=ui.Read();
                long ms=sw.ElapsedMilliseconds;
                bool foreground=hwnd==Desktop.GetForegroundWindow();
                if(phase==Phase.Recording || phase==Phase.Starting) recording=true;
                Console.WriteLine("{0}: phase={1} foreground={2} center={3} lookup={4}ms portable={5}",app,phase,foreground,
                  foreground && phase==Phase.Idle && ui.CenterHit(),ms,ui.Portable);
            }
            if(matched) recognized++; else unrelated++;
        }
        Console.WriteLine("{0}: matched={1} others={2}", name,recognized,unrelated);
    }
    var channel=Channel.Locate();
    if(channel!=null) Console.WriteLine("Discord connected={0} muted={1} deafened={2} mode={3}",
            channel.Connected,Channel.On(channel.Mic),channel.Stream ? "n/a" : Channel.On(channel.Deaf).ToString(),channel.Mode);
    else Console.WriteLine("Discord panel not detected");
    Console.WriteLine("Discord render "+DiscordOutput.Inspect());
    using(var probe=new CaptureProbe()) Console.WriteLine("Audio capture: Codex={0} Hermes={1}",probe.Read(Client.Codex),probe.Read(Client.Hermes));
    return recording ? 2 : 0;
 }
}
