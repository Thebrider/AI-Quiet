#if !TEST
#error The isolated UI Automation harness must only be compiled with /define:TEST
#endif
using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Windows.Automation;
using El = System.Windows.Automation.AutomationElement;

namespace AIQuiet
{
    static class Integration
    {
        static int passed,failed;
        static readonly string mockPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "VoiceMock.exe");
        static void Assert(bool value,string label)
        {
            if (!value) throw new InvalidOperationException(label);
        }
        static void WaitFor(Func<bool> ready,string error,int ms=1500)
        {
            var sw=Stopwatch.StartNew();
            do
            {
                if (ready()) return;
                Thread.Sleep(20);
            } while(sw.ElapsedMilliseconds<ms);
            throw new TimeoutException(error);
        }
        static void State(Channel c,bool muted,bool deaf,string label)
        {
            WaitFor(()=>Channel.On(c.Mic)==muted && Channel.On(c.Deaf)==deaf,
                    label+" expected mute="+muted+", deaf="+deaf);
        }
        static void Invoke(El root,string id)
        {
            El ctrl=Desktop.Id(root,id);
            Assert(ctrl!=null && ctrl.Current.ProcessId==root.Current.ProcessId, "Missing mock button "+id);
            ((InvokePattern)ctrl.GetCurrentPattern(InvokePattern.Pattern)).Invoke();
        }
        static void Run(string label,string args,Action<Channel,El> test,Action<El> verifyLayout=null)
        {
            try
            {
                var start = new ProcessStartInfo(mockPath, "--seconds=25 "+args) {
                    WorkingDirectory=Path.GetDirectoryName(mockPath), UseShellExecute=false,
                    CreateNoWindow=true, WindowStyle=ProcessWindowStyle.Hidden
                };
                using(var p=Process.Start(start))
                {
                    IntPtr h=IntPtr.Zero;
                    El root=null;
                    try
                    {
                        WaitFor(()=>{
                            p.Refresh();
                            Assert(!p.HasExited,"Mock process exited before opening a window");
                            h=p.MainWindowHandle;
                            return h!=IntPtr.Zero;
                        }, "Mock window did not appear on the interactive desktop",7000);
                        Assert(p.MainModule.FileName.Equals(mockPath,StringComparison.OrdinalIgnoreCase), "Wrong executable");
                        Assert(Desktop.Owner(h)==(uint)p.Id, "HWND mismatch");
                        root=El.FromHandle(h);
                        Assert(root.Current.Name=="VoiceMock.UIA" && root.Current.ProcessId==p.Id, "UIA identity mismatch");
                        Assert(CaptureProbe.Identify((uint)p.Id)==Client.Other, "VoiceMock is neither Hermes nor Codex");
                        WaitFor(()=>Desktop.Id(root,"dictation")!=null, "Mock UI Automation tree not available",3500);
                        Assert(!p.HasExited && Desktop.Owner(h)==(uint)p.Id, "Mock exited early");
                        if(verifyLayout!=null) verifyLayout(root);
                        Channel c=Channel.Open(h);
                        Assert(c!=null && c.Pid==p.Id && c.Window==h,"Channel.Open failed");
                        test(c,root);
                    }
                    finally
                    {
                        try
                        {
                            // A borderless WPF tool window need not expose WindowPattern.
                            if(root!=null && !p.HasExited && Desktop.Owner(h)==p.Id &&
                               p.MainWindowHandle==h && root.Current.Name=="VoiceMock.UIA")
                                p.CloseMainWindow();
                            p.WaitForExit(350);
                        }
                        catch(Exception) { /* Mock always self-exits at its timeout. */ }
                    }
                }
                Console.WriteLine("PASS "+label);
                passed++;
            }
            catch(Exception e)
            {
                Console.WriteLine("FAIL "+label+" "+e);
                failed++;
            }
        }
        static void Baseline(bool muted,bool deaf,bool offline)
        {
            string args=(muted?" --mute":"")+(deaf?" --deaf":"")+(offline?" --offline":"");
            Run("restore "+(args.Length==0?"open":args.Trim()),args,(c,root)=>{
                var l=new Lease();
                Assert(c.Connected==!offline,"Incorrect channel detection");
                State(c,muted||deaf,deaf,"initial");
                l.Begin(c);
                bool expected=!deaf && !offline;
                Assert(l.Owns==expected,"Unexpected ownership on Begin");
                State(c,muted||deaf||expected,deaf||expected,"during");
                l.Check();
                Assert(l.Owns==expected,"Unexpected ownership on Check");
                l.End();
                Assert(!l.Owns,"Ownership retained after End");
                State(c,muted||deaf,deaf,"after");
                l.End();
                State(c,muted||deaf,deaf,"repeated End");
            });
        }
        static Lease StartLease(Channel c)
        {
            var l=new Lease();
            l.Begin(c);
            Assert(l.Owns,"Expected ownership");
            State(c,true,true,"begin");
            return l;
        }
        static void HermesCycle(string mode,string idle,string recording,string ending,string portableClass=null)
        {
            bool portable=portableClass!=null;
            string args="--"+mode+(portable ? " --class="+portableClass : "");
            Run((portable ? "Portable Hermes " : "Hermes ")+mode+" "+(ending==null ? "direct stop" : "transcription"),args,(c,r)=>{
                var d=new Dictation(c.Window,Client.Hermes,portable);
                var button=Desktop.Id(r,"dictation");
                Assert(button.Current.Name==idle,"Wrong idle label");
                WaitFor(()=>d.Read()==Phase.Idle,"Hermes idle not detected");
                if(portable) Assert(button.Current.ClassName==portableClass && d.Available,"Wrong portable mic control");
                Invoke(r,"dictation");
                WaitFor(()=>button.Current.Name==recording,"Unexpected recording label");
                WaitFor(()=>d.Read()==Phase.Recording,"Hermes recording not detected");
                Assert(new Dictation(c.Window,Client.Hermes,portable).Read()==Phase.Recording,"Late arrival during recording");
                var l=StartLease(c);
                Invoke(r,"dictation");
                if(ending!=null)
                {
                    WaitFor(()=>button.Current.Name==ending,"Unexpected transcription label");
                    WaitFor(()=>d.Read()==Phase.Ending,"Hermes ending not detected");
                    Assert(new Dictation(c.Window,Client.Hermes,portable).Read()==Phase.Ending,"Late arrival during transcription");
                }
                else
                {
                    WaitFor(()=>button.Current.Name==idle,"Portal should stop immediately",700);
                    Assert(d.Read()==Phase.Idle,"Expected direct return to idle");
                }
                l.Check();
                l.End();
                State(c,false,false,"Hermes stopped");
                WaitFor(()=>button.Current.Name==idle && d.Read()==Phase.Idle,"Hermes idle after stop",2500);
            });
        }
        static void PortableRejects(string mode,string name,string className)
        {
            string args="--"+mode+(className=="Button" ? "" : " --class="+className);
            Run("Portable Hermes ignores "+className+" / "+name,args,(c,r)=>{
                var button=Desktop.Id(r,"dictation");
                Assert(button.Current.Name==name && button.Current.ClassName==className,"Wrong negative control");
                var d=new Dictation(c.Window,Client.Hermes,true);
                Assert(d.Read()==Phase.Missing && !d.Available,"Unrelated portable control matched dictation");
                State(c,false,false,"unrelated portable control");
            });
        }
        static void UnrelatedButton(string mode,string name)
        {
            Run("Hermes ignores "+mode,"--"+mode,(c,r)=>{
                Assert(Desktop.Id(r,"dictation").Current.Name==name,"Wrong mock button label");
                var d=new Dictation(c.Window, Client.Hermes);
                Assert(d.Read()==Phase.Missing,"Unrelated voice control matched dictation");
                Assert(new Dictation(c.Window).Read()==Phase.Missing,"Codex accepted unrelated voice button");
                State(c,false,false,"unrelated button");
            });
        }
        static El FlatAction(El root,string label)
        {
            var condition=new AndCondition(new PropertyCondition(El.ControlTypeProperty,ControlType.Button),
                new PropertyCondition(El.NameProperty,label));
            El button=root.FindFirst(TreeScope.Descendants,condition);
            Assert(button!=null && button.Current.AutomationId=="" && button.Current.ProcessId==root.Current.ProcessId,
                   "Missing action button with an empty AutomationId: "+label);
            object pattern;
            Assert(button.TryGetCurrentPattern(InvokePattern.Pattern,out pattern) &&
                   !button.TryGetCurrentPattern(TogglePattern.Pattern,out pattern),"Expected Invoke-only action: "+label);
            return button;
        }
        static void InvokeLayout(bool fullscreen,bool ru,bool muted)
        {
            string mode=(fullscreen ? "fullscreen-" : "legacy-")+(ru ? "ru" : "en");
            string mute=ru ? (fullscreen ? "Заглушить" : "Отключить микрофон") : "Mute";
            string unmute=ru ? (fullscreen ? "Вкл. микрофон" : "Включить микрофон") : "Unmute";
            string deafen=ru ? "Откл. звук" : "Deafen";
            string undeafen=ru ? "Вкл. звук" : "Undeafen";
            string initial=muted ? unmute : mute;
            Run(mode+(muted?" muted":" live mic"),"--"+mode+(muted?" --mute":""),(c,r)=>{
                Assert(c.Connected,"Channel should be connected");
                Assert(c.Mic!=null && c.Mic.Current.Name==initial && Channel.On(c.Mic)==muted,"Incorrect initial mic");
                if(fullscreen) Assert(c.Deaf==null,"Full-screen stream has no deafen control");
                else Assert(c.Deaf!=null && c.Deaf.Current.Name==deafen && !Channel.On(c.Deaf),"Initial deafen mismatch");
                var l=new Lease();
                l.Begin(c);
                Assert(l.Owns,"Expected ownership during "+mode+": "+l.Result);
                WaitFor(()=>Channel.On(c.Mic) && c.Mic.Current.Name==unmute,"Mic not muted");
                if(!fullscreen)
                    WaitFor(()=>Channel.On(c.Deaf) && c.Deaf.Current.Name==undeafen,"Deafen not confirmed");
                l.Check();
                Assert(l.Owns,"Ownership lost while recording");
                l.End();
                Assert(!l.Owns,"Ownership retained after stop");
                WaitFor(()=>Channel.On(c.Mic)==muted && c.Mic.Current.Name==initial,"Mic not restored");
                if(!fullscreen)
                {
                    State(c,muted,false,"legacy restore");
                    Assert(FlatAction(r,deafen).Current.ItemStatus=="request-2","Unexpected deafen invocation count");
                }
                Assert(FlatAction(r,initial).Current.ItemStatus==(fullscreen && !muted ? "request-2" : "request-0"),
                       "Unexpected mic invocation count");
                Assert(r.Current.ItemStatus!="unexpected-action","An unrelated action was invoked");
            },r=>{
                Assert(Desktop.Id(r,"user-panels")==null,"Unexpected user panel");
                FlatAction(r,initial);
                if(fullscreen)
                {
                    El title=Desktop.Id(r,"call-header-title"), icon=Desktop.Id(r,"call-header-icon");
                    Assert(title!=null && title.Current.ControlType==ControlType.Text,"Missing call title");
                    Assert(icon!=null && icon.Current.ControlType==ControlType.Image,"Missing call icon");
                    FlatAction(r,ru ? "Больше настроек микрофона" : "More Microphone Options");
                    FlatAction(r,ru ? "Прекратить просмотр" : "Stop Watching");
                    FlatAction(r,ru ? "Выйти из полноэкранного режима" : "Exit Full Screen");
                }
                else
                {
                    FlatAction(r,deafen);
                    FlatAction(r,ru ? "Настройки пользователя" : "User Settings");
                    FlatAction(r,ru ? "Отключиться" : "Disconnect");
                }
            });
        }
        static void ReopeningWindow(bool classic,bool minimized)
        {
            string layout=classic ? "Classic" : "Phoenix";
            string args="--reopen"+(classic ? " --legacy-en" : "")+(minimized ? " --minimized" : "");
            Run(layout+(minimized ? " keeps minimized" : " keeps open"),args,(c,r)=>{
                Assert(c.Mode==layout,"Wrong layout for window-state test");
                WaitFor(()=>Desktop.IsIconic(c.Window)==minimized,"Wrong initial window state");
                State(c,false,false,"before deafen");
                var l=StartLease(c);
                WaitFor(()=>r.Current.ItemStatus=="shown-1","Mock did not show itself at deafen");
                WaitFor(()=>Desktop.IsIconic(c.Window)==minimized,"Window state changed at deafen");
                l.Check();
                Assert(l.Owns,"Lost ownership during the window transition");
                State(c,true,true,"while deafened");
                l.End();
                Assert(!l.Owns && !l.Warning,"Failed to restore after window transition");
                WaitFor(()=>r.Current.ItemStatus=="shown-2","Mock did not show itself at undeafen");
                WaitFor(()=>Desktop.IsIconic(c.Window)==minimized,"Window state changed at undeafen");
                State(c,false,false,"after undeafen");
                Assert(c.Deaf.Current.ItemStatus=="request-2","Unexpected request count");
            });
        }
        [MTAThread]
        static int Main()
        {
            if (!Environment.UserInteractive || Thread.CurrentThread.GetApartmentState()!=ApartmentState.MTA)
            {
                Console.Error.WriteLine("ERROR: VoiceMock requires an interactive Windows desktop and an MTA thread. No UI tests ran.");
                return 2;
            }
            Baseline(false,false,false);
            if (failed!=0)
            {
                Console.Error.WriteLine("ERROR: The first UI Automation scenario failed. Stopping before the remaining tests.");
                return 1;
            }
            Run("Phoenix direct deafen stays in background","--native",(c,r)=>{
                Assert(c.Mode=="Phoenix" && !Desktop.IsIconic(c.Window),"Expected normal Phoenix window");
                Assert(c.Deaf.Current.AutomationId=="user-panel-deafen","Unexpected deafen control");
                c.Direct=true;
                State(c,false,false,"before direct deafen");
                IntPtr foreground=Desktop.GetForegroundWindow();
                Assert(foreground!=c.Window,"Mock unexpectedly has focus");
                var l=StartLease(c);
                Assert(r.Current.ItemStatus=="native-1" && c.Deaf.Current.ItemStatus=="request-1",
                       "Expected a single direct button pair at deafen");
                Assert(Desktop.GetForegroundWindow()==foreground,"Foreground changed at deafen");
                l.Check();
                l.End();
                State(c,false,false,"after direct undeafen");
                Assert(!l.Owns && !l.Warning,"Failed to restore direct deafen");
                Assert(r.Current.ItemStatus=="native-2" && c.Deaf.Current.ItemStatus=="request-2",
                       "Expected one more direct button pair at undeafen");
                Assert(Desktop.GetForegroundWindow()==foreground,"Foreground changed at undeafen");
            });
            ReopeningWindow(false,true);
            ReopeningWindow(true,true);
            ReopeningWindow(false,false);
            foreach(string layout in new[]{"","--legacy-en"})
            {
                Run("respect explicit window restore "+layout,layout+" --minimized --manual-window",(c,r)=>{
                    WaitFor(()=>Desktop.IsIconic(c.Window),"Mock was not minimized");
                    var l=StartLease(c);
                    ++WindowGuard.TestInput;
                    Invoke(r,"dictation");
                    WaitFor(()=>r.Current.ItemStatus=="shown-1","No manual restore");
                    Thread.Sleep(320);
                    Assert(!Desktop.IsIconic(c.Window),"Re-minimized after input");
                    l.End();
                    State(c,false,false,"restored voice");
                    Assert(!Desktop.IsIconic(c.Window),"Re-minimized at end after manual restore");
                });
            }
            foreach(string layout in new[]{"","--legacy-en"})
            {
                Run("restore after unavailable UI "+layout,layout+" --gap",(c,r)=>{
                    var l=StartLease(c);
                    Invoke(r,"dictation");
                    WaitFor(()=>Desktop.Id(r,"unavailable")!=null,"Missing simulated UI outage");
                    l.Check();
                    l.End();
                    Assert(!l.Warning && !l.Owns,"Did not wait for the same panel to return");
                    State(c,false,false,"after outage");
                    Assert(c.Deaf.Current.ItemStatus=="request-2","Unexpected request count");
                });
                Run("preserve and report lingering mute "+layout,layout+" --sticky",(c,r)=>{
                    var l=StartLease(c);
                    l.End();
                    State(c,true,false,"lingering mute");
                    Assert(l.Warning && l.Result==Ui.Text("Audio restored. Mic still muted","Звук вернулся. Микрофон выключен"),"Did not warn about muted mic");
                    Assert(c.Deaf.Current.ItemStatus=="request-2","Unexpected request count");
                });
            }
            Run("slow deafen (1800 ms)","--late --slower",(c,r)=>{
                var l=StartLease(c);
                l.End();
                State(c,false,false,"after slow deafen");
                Assert(c.Deaf.Current.ItemStatus=="request-2","Unexpected request count");
            });
            Run("timeout never repeats or claims a late toggle","--late --timeout",(c,r)=>{
                var l=new Lease();
                l.Begin(c);
                Assert(!l.Owns && l.Warning,"Unconfirmed deafen was claimed");
                WaitFor(()=>Channel.On(c.Deaf),"Missing late deafen",2500);
                l.Check();
                l.End();
                State(c,true,true,"unconfirmed change");
                Assert(c.Deaf.Current.ItemStatus=="request-1","Repeated an unconfirmed request");
            });
            for(int i=1;i<8;i++) Baseline((i&1)!=0,(i&2)!=0,(i&4)!=0);
            Run("delayed deafen (850 ms) without duplicate toggles","--late",(c,r)=>{
                State(c,false,false,"before delayed deafen");
                var sw=Stopwatch.StartNew();
                var l=StartLease(c);
                Assert(sw.ElapsedMilliseconds>=800,"Mock did not delay its state change");
                Assert(c.Deaf.Current.ItemStatus=="request-1","Expected one deafen request");
                l.Check();
                l.End();
                Assert(!l.Owns,"Delayed deafen still owned after stop");
                State(c,false,false,"after delayed deafen");
                Assert(c.Deaf.Current.ItemStatus=="request-2","Expected exactly one restore request");
            });
            Run("manual undeafen","",(c,r)=>{
                var l=StartLease(c);
                Assert(Channel.Set(c.Deaf,false),"Failed to manually undeafen");
                State(c,false,false,"manual");
                l.Check();
                Assert(!l.Owns,"Lost manual override");
                l.End();
                State(c,false,false,"post-manual");
            });
            Run("manual undeafen and re-deafen"," --mute",(c,r)=>{
                var l=StartLease(c);
                Assert(Channel.Set(c.Deaf,false),"Failed to manually undeafen");
                State(c,true,false,"manual with prior mute");
                l.Check();
                Assert(!l.Owns,"Expected release after manual change");
                Assert(Channel.Set(c.Deaf,true),"Failed to manually re-deafen");
                State(c,true,true,"manual re-deafen");
                l.End();
                State(c,true,true,"manual re-deafen preserved");
            });
            Run("disconnect then Check and End","",(c,r)=>{
                var l=StartLease(c);
                Invoke(r,"rtc-disconnect");
                WaitFor(()=>Desktop.Id(r,"rtc-status")==null && Desktop.Id(r,"rtc-disconnect")==null,"Disconnect failed");
                l.Check();
                Assert(!l.Owns,"Expected release on disconnect");
                l.End();
                State(c,true,true,"disconnect");
            });
            Run("disconnect right before End","",(c,r)=>{
                var l=StartLease(c);
                Invoke(r,"rtc-disconnect");
                WaitFor(()=>Desktop.Id(r,"rtc-status")==null && Desktop.Id(r,"rtc-disconnect")==null,"Disconnect failed");
                l.End();
                Assert(!l.Owns,"Expected release at end");
                State(c,true,true,"disconnect before End");
            });
            Run("dictation Idle -> Recording -> Ending -> Idle","",(c,r)=>{
                var d=new Dictation(c.Window);
                WaitFor(()=>d.Read()==Phase.Idle,"Expected Idle");
                Invoke(r,"dictation");
                WaitFor(()=>d.Read()==Phase.Recording,"Expected Recording");
                var l=StartLease(c);
                Invoke(r,"dictation");
                WaitFor(()=>d.Read()==Phase.Ending,"Expected Ending");
                l.Check();
                l.End();
                State(c,false,false,"recording ended");
                WaitFor(()=>d.Read()==Phase.Idle,"Expected return to Idle",2500);
            });
            HermesCycle("portal-ru","Диктовать","Выключить диктовку",null);
            HermesCycle("portal-en","Dictate","Turn off dictation",null);
            HermesCycle("classic-ru","Голосовая диктовка","Остановить диктовку","Расшифровка диктовки");
            HermesCycle("classic-en","Voice dictation","Stop dictation","Transcribing dictation");
            HermesCycle("portal-ru","Диктовать","Выключить диктовку",null,"portal-composer-mic");
            HermesCycle("classic-en","Voice dictation","Stop dictation","Transcribing dictation","composer-control-size");
            Run("Portable Hermes pressed state with unchanged label","--portal-en --class=toggle",(c,r)=>{
                var d=new Dictation(c.Window,Client.Hermes,true);
                var b=Desktop.Id(r,"dictation");
                var toggle=(TogglePattern)b.GetCurrentPattern(TogglePattern.Pattern);
                Assert(d.Read()==Phase.Idle && b.Current.Name=="Dictate","Missing idle toggle");
                toggle.Toggle();
                WaitFor(()=>d.Read()==Phase.Recording && b.Current.Name=="Dictate","Pressed state not detected");
                var l=StartLease(c);
                toggle.Toggle();
                WaitFor(()=>d.Read()==Phase.Idle,"Toggle off not detected");
                l.End();
                State(c,false,false,"restored after toggle");
            });
            PortableRejects("portal-ru","Диктовать","Button");
            PortableRejects("portal-ru","Диктовать","portal-composer-mic-extra");
            PortableRejects("other-en","Voice options","portal-composer-mic");
            UnrelatedButton("other-ru","Голос");
            UnrelatedButton("other-en","Voice options");
            for(int i=0;i<8;i++) InvokeLayout((i&4)!=0,(i&2)!=0,(i&1)!=0);
            Console.WriteLine("VoiceMock-only: "+passed+" passed, "+failed+" failed.");
            return failed==0 ? 0 : 1;
        }
    }
}
