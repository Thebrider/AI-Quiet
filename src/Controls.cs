using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Automation;
using El = System.Windows.Automation.AutomationElement;

namespace AIQuiet
{
    static class Ui
    {
        static readonly bool Russian = System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName=="ru";
        internal static string Text(string en,string ru) { return Russian ? ru : en; }
    }

    static class Desktop
    {
        [StructLayout(LayoutKind.Sequential)] internal struct Pos { public int x, y; }
        delegate bool WindowProc(IntPtr w, IntPtr param);
        [DllImport("user32.dll")] static extern bool EnumWindows(WindowProc f, IntPtr p);
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr w, out uint pid);
        [DllImport("user32.dll")] static extern bool GetCursorPos(out Pos point);
        [DllImport("user32.dll")] static extern short GetAsyncKeyState(int key);
        [DllImport("user32.dll")] static extern int GetSystemMetrics(int key);
        [DllImport("user32.dll")] internal static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] internal static extern bool IsWindowVisible(IntPtr w);
        [DllImport("user32.dll")] internal static extern bool IsIconic(IntPtr w);
        [DllImport("user32.dll")] internal static extern bool SetProcessDpiAwarenessContext(IntPtr mode);
        internal static long Now { get {return Stopwatch.GetTimestamp() / (Stopwatch.Frequency / 1000); } }
        internal static uint Owner(IntPtr w) { uint id; GetWindowThreadProcessId(w, out id); return id; }
        internal static bool PrimaryDown() { return GetAsyncKeyState(GetSystemMetrics(23) == 0 ? 1 : 2) < 0; }
        internal static bool Pointer(out Pos pos) { return GetCursorPos(out pos); }
        internal static List<IntPtr> Windows(uint pid)
        {
            var found = new List<IntPtr>();
            EnumWindows(delegate(IntPtr w, IntPtr arg) {
                if (Owner(w) == pid && IsWindowVisible(w)) found.Add(w);
                return true;
            }, IntPtr.Zero);
            return found;
        }
        internal static El Id(El root, string id)
        {
            return root.FindFirst(TreeScope.Descendants, new PropertyCondition(El.AutomationIdProperty, id));
        }
    }

    enum Phase { Missing, Idle, Starting, Recording, Ending }

    // A nonstandard Hermes window still needs positive evidence from its composer.
    sealed class Dictation
    {
        readonly IntPtr window;
        readonly uint pid;
        readonly El root;
        El button, composer;
        long deepAt;
        internal long NextCheck;
        internal Phase Last;
        internal IntPtr Window { get {return window;} }
        internal bool Alive { get {return Desktop.Owner(window) == pid;} }
        internal readonly Client App;
        internal readonly bool Portable, ByAudio;
        internal readonly string Image;
        internal readonly CaptureEdge Edge=new CaptureEdge();

        // Shared by foreground detection and diagnostics. Do not let a UI
        // match loosen process identification for other windows or clients.
        internal static Dictation Open(IntPtr w) {return Refresh(w,null);}
        internal static Dictation Refresh(IntPtr w,Dictation previous)
        {
            uint owner=Desktop.Owner(w);
            if(owner==0) return null;
            string image;
            Client app=CaptureProbe.Identify(owner,out image);
            bool portable=app==Client.Other && HermesPath.Allowed(image);
            if(portable) app=Client.Hermes;
            if(app!=Client.Codex && app!=Client.Hermes) return null;
            if(app!=Client.Hermes) image=null;
            if(previous!=null && previous.window==w && previous.pid==owner && previous.App==app &&
               previous.Portable==portable && String.Equals(previous.Image,image,StringComparison.OrdinalIgnoreCase) &&
               previous.ByAudio==HermesAudio.SameImage(image,HermesAudio.Selected))
                return previous;
            var result=new Dictation(w,app,portable,image);
            return result.pid==owner && result.Alive ? result : null;
        }
        static readonly Dictionary<string, Phase> codexLabels = new Dictionary<string, Phase> {
            {"Диктовать", Phase.Idle}, {"Dictate", Phase.Idle},
            {"Запуск диктовки; нажмите, чтобы отменить", Phase.Starting},
            {"Starting dictation; click to cancel", Phase.Starting},
            {"Подготовка к диктовке", Phase.Starting}, {"Preparing dictation", Phase.Starting},
            {"Остановить диктовку", Phase.Recording}, {"Stop dictation", Phase.Recording},
            {"Отменить диктовку", Phase.Recording}, {"Cancel dictation", Phase.Recording},
            {"Завершить диктовку и отправить", Phase.Recording}, {"Finish dictation and send", Phase.Recording},
            {"Завершение диктовки", Phase.Ending}, {"Finishing dictation", Phase.Ending},
            {"Отменить расшифровку", Phase.Ending}, {"Cancel transcription", Phase.Ending}
        };
        static readonly Dictionary<string, Phase> hermesLabels = new Dictionary<string, Phase> {
            {"Диктовать", Phase.Idle}, {"Dictate", Phase.Idle},
            {"Выключить диктовку", Phase.Recording}, {"Turn off dictation", Phase.Recording},
            {"Голосовая диктовка", Phase.Idle}, {"Voice dictation", Phase.Idle},
            {"Остановить диктовку", Phase.Recording}, {"Stop dictation", Phase.Recording},
            {"Расшифровка диктовки", Phase.Ending}, {"Transcribing dictation", Phase.Ending}
        };
        static readonly Condition codexButtons = ButtonFilter(codexLabels,false);
        static readonly Condition hermesButtons = ButtonFilter(hermesLabels,true);
        static bool IsAction(ControlType type, bool hermes)
        {
            return type==ControlType.Button || (hermes && (type==ControlType.MenuItem || type==ControlType.CheckBox));
        }
        static Condition ButtonFilter(Dictionary<string,Phase> labels,bool hermes)
        {
            var names = new List<Condition>();
            foreach (string label in labels.Keys) names.Add(new PropertyCondition(El.NameProperty, label));
            Condition type=new PropertyCondition(El.ControlTypeProperty,ControlType.Button);
            if (hermes) type=new OrCondition(type,new PropertyCondition(El.ControlTypeProperty,ControlType.MenuItem),
                                              new PropertyCondition(El.ControlTypeProperty,ControlType.CheckBox));
            return new AndCondition(type,new OrCondition(names.ToArray()));
        }
        internal Dictation(IntPtr w) : this(w,Client.Codex) {}
        internal Dictation(IntPtr w, Client client, bool portable=false, string image=null)
        {
            if (client!=Client.Codex && client!=Client.Hermes) throw new ArgumentException("client");
            App=client;
            window = w;
            pid = Desktop.Owner(w);
            Portable=portable;
            Image=image;
            ByAudio=HermesAudio.SameImage(image,HermesAudio.Selected);
            if(!ByAudio) root = El.FromHandle(w);
        }
        internal static bool PortableButton(string style,string name)
        {
            if(String.IsNullOrEmpty(style) || String.IsNullOrEmpty(name) || !hermesLabels.ContainsKey(name))
                return false;
            string[] classes=style.Split((char[])null,StringSplitOptions.RemoveEmptyEntries);
            if(Array.IndexOf(classes,"portal-composer-mic")>=0) return true;
            if(name=="Dictate" || name=="Диктовать" || name=="Turn off dictation" || name=="Выключить диктовку")
                return false;
            return Array.IndexOf(classes,"portal-dictation")>=0 || Array.IndexOf(classes,"composer-control-size")>=0;
        }
        Phase Classify(El b)
        {
            Phase result;
            var labels=App==Client.Hermes ? hermesLabels : codexLabels;
            if(b==null) return Phase.Missing;
            string name=b.Current.Name;
            if(!labels.TryGetValue(name,out result)) return Phase.Missing;
            if(Portable)
            {
                if(!PortableButton(b.Current.ClassName,name)) return Phase.Missing;
                // Some wrappers expose the pressed state but keep the idle label.
                if(result==Phase.Idle && ToggleState.On.Equals(
                    b.GetCurrentPropertyValue(TogglePattern.ToggleStateProperty,true))) return Phase.Recording;
            }
            return result;
        }
        // Called only for a classified button. Classify already checked the
        // stronger portable rule, including on each read of a cached element.
        bool IsComposer(El b)
        {
            if(Portable) return true;
#if TEST
            if (b.Current.AutomationId == "dictation") return true;
#endif
            if (App==Client.Hermes)
            {
                string style=b.Current.ClassName;
                string name=b.Current.Name;
                if (style.Contains("portal-composer-mic")) return true;
                if (name=="Dictate" || name=="Диктовать" || name=="Turn off dictation" || name=="Выключить диктовку") return false;
                return b.Current.ControlType==ControlType.MenuItem || style.Contains("composer-control-size") ||
                       style.Contains("portal-dictation") || style.Contains("inline-flex");
            }
            return b.Current.ClassName.Contains("button-composer") ||
                   Classify(b) == Phase.Recording || Classify(b) == Phase.Ending;
        }
        Phase Find(El parent)
        {
            El best = null;
            Phase result = Phase.Missing;
            foreach (El b in parent.FindAll(TreeScope.Descendants,App==Client.Hermes ? hermesButtons : codexButtons))
            {
                Phase code = Classify(b);
                if (code==Phase.Missing || b.Current.IsOffscreen && (code==Phase.Idle || Portable && Last==Phase.Missing)) continue;
                if (!IsComposer(b)) continue;
                if (result==Phase.Missing || code==Phase.Recording || result==Phase.Idle && code!=Phase.Idle) { best = b; result = code; }
                if (result == Phase.Recording) break;
            }
            if (best != null)
            {
                button = best;
                if (parent == root || result == Phase.Idle)
                    composer = TreeWalker.ControlViewWalker.GetParent(best);
            }
            return result;
        }
        internal Phase Read()
        {
            if(ByAudio) return Phase.Missing;
            try
            {
                if (button != null)
                {
                    try {
                        Phase p = Classify(button);
                        if (p != Phase.Missing && (p != Phase.Idle || !button.Current.IsOffscreen)) return Last = p;
                    } catch (Exception) {}
                    button = null;
                }
                if (composer != null)
                {
                    try {
                        Phase p = Find(composer);
                        if (p != Phase.Missing) return Last = p;
                    } catch (Exception) {}
                    composer = null;
                }
                if (Desktop.Now >= deepAt)
                {
                    deepAt = Desktop.Now + 700;
                    return Last = Find(root);
                }
            } catch (Exception) {}
            return Last = Phase.Missing;
        }

        // The icon itself is an Image, one level below the actual button.
        internal bool Hit(int x, int y)
        {
            if(ByAudio) return false;
            try {
                var point = new Point(x,y);
                if (button != null && Last == Phase.Idle) {
                    try { if (!button.Current.BoundingRectangle.Contains(point)) return false; }
                    catch (Exception) { button = null; }
                }
                El node = El.FromPoint(point);
                for (int i=0; node != null && i<5; ++i)
                {
                    if (node.Current.ProcessId != pid) return false;
                    if (IsAction(node.Current.ControlType,App==Client.Hermes))
                    {
                        Phase p = Classify(node);
                        if ((p != Phase.Idle && p != Phase.Starting) || !IsComposer(node) ||
                            !node.Current.IsEnabled || node.Current.IsOffscreen) return false;
                        button = node;
                        composer = TreeWalker.ControlViewWalker.GetParent(node);
                        return true;
                    }
                    node = TreeWalker.RawViewWalker.GetParent(node);
                }
            } catch (Exception) {}
            return false;
        }
        internal bool Available {get {return button!=null && button.Current.IsEnabled && !button.Current.IsOffscreen;} }
        internal bool CenterHit()
        {
            if (button == null) return false;
            Rect r=button.Current.BoundingRectangle;
            return Hit((int)(r.Left+r.Width/2),(int)(r.Top+r.Height/2));
        }
    }

    // Phoenix's accessibility action can activate its whole window. For an
    // exposed control, address only that window with a client-area press.
    // Never use the desktop cursor, global input or a remembered position.
    static class PanelPress
    {
        [StructLayout(LayoutKind.Sequential)] struct ClientRect {internal int left,top,right,bottom;}
        [DllImport("user32.dll")] static extern bool GetClientRect(IntPtr w,out ClientRect rect);
        [DllImport("user32.dll")] static extern bool ScreenToClient(IntPtr w,ref Desktop.Pos pt);
        [DllImport("user32.dll")] static extern bool IsWindowEnabled(IntPtr w);
        [DllImport("user32.dll",EntryPoint="SendMessageTimeoutW",ExactSpelling=true)]
        static extern IntPtr Send(IntPtr w,uint msg,IntPtr wp,IntPtr lp,uint flags,uint timeout,out IntPtr result);

        internal static bool Inside(int x,int y,int width,int height,double bw,double bh)
        {
            return x>=0 && y>=0 && x<width && y<height && x<=32767 && y<=32767 &&
                   bw>=8 && bh>=8 && bw<=140 && bh<=140;
        }
        static bool PointFor(Channel c,El e,out Desktop.Pos pt)
        {
            pt=new Desktop.Pos();
            if(e==null || e.Current.ProcessId!=c.Pid || !e.Current.IsEnabled) return false;
#if !TEST
            if(e.Current.IsOffscreen) return false;
#endif
            if(!c.Stream && e.Current.AutomationId!=(e==c.Deaf ? "user-panel-deafen" : "user-panel-mute"))
                return false;
            Rect r=e.Current.BoundingRectangle;
            if(r.IsEmpty) return false;
            pt.x=(int)(r.X+r.Width/2);
            pt.y=(int)(r.Y+r.Height/2);
            ClientRect client;
            return ScreenToClient(c.Window,ref pt) && GetClientRect(c.Window,out client) &&
                Inside(pt.x,pt.y,client.right,client.bottom,r.Width,r.Height);
        }
        // null means no message was sent and the semantic action is available.
        // Once delivery starts we must not try a second toggle, even on timeout.
        internal static bool? Try(Channel c,El button,bool desired)
        {
            if(!c.Direct || Desktop.IsIconic(c.Window) || !Desktop.IsWindowVisible(c.Window) ||
               !IsWindowEnabled(c.Window) || Desktop.GetForegroundWindow()==c.Window) return null;
            Desktop.Pos first,second;
            if(!PointFor(c,button,out first)) return null;
            bool deaf=button==c.Deaf;
            string expected=c.Identity;
            if(!c.Refresh(true) || !c.Connected || expected!=c.Identity) return false;
            El current=deaf ? c.Deaf : c.Mic;
            if(!PointFor(c,current,out second) || first.x!=second.x || first.y!=second.y ||
               !Automation.Compare(button,current) || Channel.On(current)==desired ||
               Desktop.Owner(c.Window)!=c.Pid || !Desktop.IsWindowVisible(c.Window) ||
               !IsWindowEnabled(c.Window) || Desktop.IsIconic(c.Window)) return false;
            var point=(IntPtr)(first.x | (first.y<<16));
            IntPtr reply;
            try
            {
                Send(c.Window,0x201,(IntPtr)1,point,0x23,180,out reply); // WM_LBUTTONDOWN
            }
            finally
            {
                if(Desktop.Owner(c.Window)==c.Pid)
                    Send(c.Window,0x202,IntPtr.Zero,point,0x23,180,out reply); // WM_LBUTTONUP
            }
            return true; // Lease verifies the actual voice state.
        }
    }

    // Phoenix suspends its accessibility updates while minimized. The button
    // action can succeed even though the old tree still says "not deafened".
    // Let this GPUI window process one frame without changing its placement.
    static class PhoenixFrame
    {
        const uint Size=0x5, Paint=0xF;
        const int Restored=0, Minimized=1;
        [DllImport("user32.dll",EntryPoint="SendMessageTimeoutW",ExactSpelling=true)]
        static extern IntPtr Notify(IntPtr w,uint message,IntPtr wp,IntPtr lp,
                                    uint flags,uint timeout,out IntPtr result);

        internal static bool Refresh(Func<bool> current,Func<uint,int,bool> send)
        {
            if(!current() || !send(Size,Restored)) return false;
            bool painted=false,reset=false;
            try {painted=current() && send(Paint,0);}
            finally {if(current()) reset=send(Size,Minimized);}
            return painted && reset;
        }
        internal static bool Refresh(IntPtr window,uint pid)
        {
            return Refresh(()=>window!=IntPtr.Zero && pid!=0 && Desktop.Owner(window)==pid &&
                  Desktop.IsWindowVisible(window) && Desktop.IsIconic(window),
                delegate(uint message,int value) {
                    IntPtr result;
                    // Bound every round trip, including when the client exits.
                    return Notify(window,message,(IntPtr)value,IntPtr.Zero,0x23,180,out result)!=IntPtr.Zero;
                });
        }
    }

    // UI Automation providers can restore the application's top-level window
    // asynchronously, even when invoked on an off-screen child.
    sealed class WindowGuard
    {
        [StructLayout(LayoutKind.Sequential)] struct Input {internal uint Size,Time;}
        [DllImport("user32.dll")] static extern bool GetLastInputInfo(ref Input input);
        [DllImport("user32.dll")] static extern bool ShowWindowAsync(IntPtr window,int command);
        [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr window);

        readonly IntPtr window, previous;
        readonly bool minimized;
        readonly El previousControl;
        readonly uint pid, previousPid, inputTime;
        readonly long start;
#if TEST
        internal static volatile uint TestInput;
#endif
        static bool InputTime(out uint time)
        {
#if TEST
            // The off-screen WPF harness has no user. Do not follow the real
            // foreground window or depend on unrelated physical input.
            time=TestInput; return true;
#else
            Input input=new Input {Size=8};
            bool ok=GetLastInputInfo(ref input);
            time=input.Time;
            return ok;
#endif
        }
        static IntPtr Focus()
        {
#if TEST
            return IntPtr.Zero;
#else
            return Desktop.GetForegroundWindow();
#endif
        }
        WindowGuard(IntPtr w,uint owner,IntPtr focus,uint input)
        {
            window=w; pid=owner; previous=focus; previousPid=Desktop.Owner(focus);
            minimized=Desktop.IsIconic(w);
            // Windows can deny a foreground request from a tray process. Keep a
            // reference only to the already focused control of a dictation app.
            // Never inspect its text or select a different control.
            if(previousPid!=0 && focus!=w)
            {
                try
                {
                    string path;
                    Client app=CaptureProbe.Identify(previousPid,out path);
                    if(app==Client.Codex || app==Client.Hermes || HermesPath.Allowed(path))
                    {
                        var element=El.FocusedElement;
                        if(element!=null && element.Current.ProcessId==previousPid &&
                           element.Current.IsKeyboardFocusable) previousControl=element;
                    }
                }
                catch(Exception) {}
            }
            inputTime=input; start=Desktop.Now;
        }
        internal static WindowGuard Capture(IntPtr w,uint owner)
        {
            uint input;
            if(w==IntPtr.Zero || owner==0 || Desktop.Owner(w)!=owner ||
               !Desktop.IsWindowVisible(w) || !InputTime(out input)) return null;
            IntPtr focus=Focus();
            if(!Desktop.IsIconic(w) && (focus==IntPtr.Zero || focus==w)) return null;
            return new WindowGuard(w,owner,focus,input);
        }
        internal static bool Allowed(bool sameWindow,bool visible,bool sameInput,bool expectedFocus,long elapsed)
        {
            return sameWindow && visible && sameInput && expectedFocus && elapsed>=0 && elapsed<260;
        }
        // Never follow a recreated window, a different foreground application,
        // or a new user input. Do not retry a minimize after sending it once.
        void Observe(object ignored)
        {
            try
            {
                bool gaveBackFocus=false;
                for(;;)
                {
                    uint input;
                    IntPtr focus=Focus();
                    if(!Allowed(Desktop.Owner(window)==pid,Desktop.IsWindowVisible(window),
                        InputTime(out input) && input==inputTime,
                        focus==window || focus==previous || focus==IntPtr.Zero,Desktop.Now-start)) return;
                    if(minimized && !Desktop.IsIconic(window))
                    {
                        ShowWindowAsync(window,focus==window ? 6 : 7); // SW_MINIMIZE / SW_SHOWMINNOACTIVE
                        return;
                    }
                    if(!gaveBackFocus && focus==window && previous!=window && previousPid!=0 &&
                       Desktop.Owner(previous)==previousPid && Desktop.IsWindowVisible(previous) &&
                       !Desktop.IsIconic(previous))
                    {
                        gaveBackFocus=true;
                        if(!SetForegroundWindow(previous) && previousControl!=null)
                        {
                            Thread.Sleep(25);
                            if(Focus()==window && InputTime(out input) && input==inputTime &&
                               Desktop.Now-start<260 && Desktop.Owner(window)==pid &&
                               Desktop.Owner(previous)==previousPid && !Desktop.IsIconic(previous) &&
                               Desktop.IsWindowVisible(previous) && previousControl.Current.ProcessId==previousPid &&
                               previousControl.Current.IsKeyboardFocusable)
                                previousControl.SetFocus();
                        }
                        if(!minimized) return;
                    }
                    Thread.Sleep(12);
                }
            }
            catch(Exception) {}
        }
        internal void Watch() { ThreadPool.QueueUserWorkItem(Observe); }
    }

    // A verified Discord window. Prefer native stateful controls whenever available.
    sealed class Channel
    {
        internal IntPtr Window;
        internal uint Pid;
        internal El Panel, Status, Deaf, Mic;
        internal bool Connected;
        internal string Mode;
        internal bool Stream { get {return Mode=="Stream";} }
        internal string Identity;
        bool gpui;
        internal bool Direct;
        internal bool Suspended { get {return gpui && Desktop.IsIconic(Window);} }
        internal bool SyncPanel()
        {
            if(!Suspended) return true;
            return PhoenixFrame.Refresh(Window,Pid) || !Desktop.IsIconic(Window);
        }

        internal static Channel Locate()
        {
            Channel call=FindPanel();
            if (call!=null || !Running()) return call;
            // AccessKit sometimes exposes controls just after the first UIA lookup.
            foreach (int delay in new[]{45,120})
            {
                Thread.Sleep(delay);
                call=FindPanel();
                if (call!=null) break;
            }
            return call;
        }
        static Channel FindPanel()
        {
            Channel fallback=null;
            foreach (Process proc in Process.GetProcessesByName("Discord"))
            using (proc)
            {
                try {
                    string path=proc.MainModule.FileName;
                    string dir=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Discord");
                    if (!path.StartsWith(dir+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase)) continue;
                    foreach (IntPtr w in Desktop.Windows((uint)proc.Id))
                    {
                        Channel result=Open(w);
                        if (result==null) continue;
                        if (result.Connected && !result.Stream) return result;
                        if (fallback==null || result.Connected) fallback=result;
                    }
                } catch (Exception) {}
            }
            return fallback;
        }
        internal static bool Running()
        {
            Process[] clients=Process.GetProcessesByName("Discord");
            foreach (Process proc in clients) proc.Dispose();
            return clients.Length!=0;
        }
        internal static Channel Open(IntPtr w)
        {
            El app=El.FromHandle(w);
            string windowClass=app.Current.ClassName;
#if !TEST
            if (windowClass!="Zed::Window" && windowClass!="Chrome_WidgetWin_1") return null;
#endif
            var c=new Channel { Window=w, Pid=Desktop.Owner(w), gpui=windowClass=="Zed::Window" };
            if (app.Current.ProcessId!=c.Pid) return null;
            c.Direct=c.gpui;
            if (windowClass!="Chrome_WidgetWin_1")
            {
                c.Panel=Desktop.Id(app,"user-panels");
                if (c.Panel!=null)
                {
                    c.Mode="Phoenix";
                    return c.Refresh() ? c : null;
                }
            }
            c.Panel=app;
            if (windowClass!="Chrome_WidgetWin_1" && Desktop.Id(app,"call-header-title")!=null)
                c.Mode="Stream";
            else if (windowClass!="Zed::Window") c.Mode="Classic";
            else return null;
            return c.Refresh() ? c : null;
        }
        static string Stamp(El e) { return String.Join(".",e.GetRuntimeId()); }

        static readonly string[] MuteOff={"Mute","Mute microphone","Заглушить","Выключить микрофон","Отключить микрофон","Откл. микрофон"};
        static readonly string[] MuteOn={"Unmute","Unmute microphone","Вкл. микрофон","Включить микрофон","Снять заглушение","Разглушить"};
        static readonly string[] DeafenOff={"Deafen","Откл. звук","Отключить звук","Выключить звук","Отключить наушники"};
        static readonly string[] DeafenOn={"Undeafen","Вкл. звук","Включить звук","Включить наушники"};
        static readonly string[] Settings={"User Settings","Настройки пользователя","Настройки пользователя Discord"};
        static readonly string[] Disconnect={"Disconnect","Disconnect Call","Отключиться","Завершить звонок"};
        static readonly string[] Fullscreen={"Exit Full Screen","Exit Fullscreen","Выйти из полноэкранного режима"};
        static readonly string[] Watching={"Stop Watching","Stop Watching Stream","Прекратить просмотр","Перестать смотреть"};
        static readonly string[] MicOptions={"More Microphone Options","Больше настроек микрофона","Дополнительные настройки микрофона"};
        static bool In(string name, string[] labels)
        {
            foreach (var label in labels) if (String.Equals(name,label,StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }
        static Condition Filter(params string[][] labels)
        {
            var names=new List<Condition>();
            foreach(var group in labels)
                foreach(string label in group)
                    names.Add(new PropertyCondition(El.NameProperty,label,PropertyConditionFlags.IgnoreCase));
            return new AndCondition(new OrCondition(names.ToArray()),
                 new OrCondition(new PropertyCondition(El.ControlTypeProperty,ControlType.Button),
                                 new PropertyCondition(El.ControlTypeProperty,ControlType.CheckBox)));
        }
        static readonly Condition StreamControls=Filter(MuteOff,MuteOn,MicOptions,Watching,Fullscreen);
        static readonly Condition ClassicControls=Filter(MuteOff,MuteOn,DeafenOff,DeafenOn,Settings,Disconnect);
        // Full-screen Phoenix removes user-panels entirely. Only act on a
        // recognized stream toolbar with both call header and viewing controls.
        bool ReadStream()
        {
            var title=Desktop.Id(Panel,"call-header-title");
            var icon=Desktop.Id(Panel,"call-header-icon");
            if(title==null || icon==null) return false;
            El mic=null, watch=null, full=null, options=null;
            foreach (El b in Panel.FindAll(TreeScope.Descendants,StreamControls))
            {
                string name=b.Current.Name;
                if (In(name,MuteOff) || In(name,MuteOn)) {if(mic!=null)return false;mic=b;}
                else if (In(name,Watching)) watch=b;
                else if (In(name,Fullscreen)) full=b;
                else if (In(name,MicOptions)) options=b;
            }
            if (watch==null || mic==null || options==null || full==null) return false;
            Identity=Stamp(title)+"/"+Stamp(watch)+"/"+Stamp(options);
            Connected=true;
            Status=title; Mic=mic; Deaf=null;
            return true;
        }

        // Electron exposes localized buttons, usually next to User Settings.
        // Reject unrelated per-user and stream controls instead of guessing.
        bool ReadClassic()
        {
            var mics=new List<El>();
            var headphones=new List<El>();
            El disconnect=null, settings=null;
            foreach (El b in Panel.FindAll(TreeScope.Descendants,ClassicControls))
            {
                if (b.Current.IsOffscreen && !Desktop.IsIconic(Window)) continue;
                string name=b.Current.Name;
                if (In(name,MuteOn)||In(name,MuteOff)) mics.Add(b);
                else if (In(name,DeafenOn)||In(name,DeafenOff)) headphones.Add(b);
                else if (In(name,Settings)) settings=b;
                else if (In(name,Disconnect)) disconnect=b;
            }
            if (settings==null || headphones.Count!=1 || mics.Count==0) return false;
            var deaf=headphones[0];
            var d=deaf.Current.BoundingRectangle;
            El mic=null;
            foreach (El b in mics)
            {
                if (mics.Count>1)
                {
                    var r=b.Current.BoundingRectangle;
                    if (d.IsEmpty || r.IsEmpty || Math.Abs(r.Top-d.Top)>Math.Max(12,d.Height) ||
                        Math.Abs(r.Left-d.Left)>Math.Max(220,5*d.Width)) continue;
                }
                if(mic!=null)return false;
                mic=b;
            }
            if (mic==null) return false;
            Connected=disconnect!=null;
            Status=disconnect; Mic=mic; Deaf=deaf;
            Identity=Connected ? Stamp(disconnect)+"/"+Stamp(settings) : null;
            return true;
        }
        internal bool Refresh(bool rebind=false)
        {
            if (Desktop.Owner(Window)!=Pid) return false;
            if (rebind)
            {
                var app=El.FromHandle(Window);
                if (app.Current.ProcessId!=Pid) return false;
                var panel=Mode=="Phoenix" ? Desktop.Id(app,"user-panels") : app;
                if (panel==null) return false;
                Panel=panel;
            }
            if (Stream) return ReadStream();
            if (Mode=="Classic") return ReadClassic();
            El status=Desktop.Id(Panel,"rtc-status");
            El exit=Desktop.Id(Panel,"rtc-disconnect");
            El mic=Desktop.Id(Panel,"user-panel-mute");
            El deaf=Desktop.Id(Panel,"user-panel-deafen");
            if (mic==null || deaf==null) return false;
            Mic=mic; Deaf=deaf; Status=status;
            Connected=status!=null && exit!=null;
            Identity=Connected ? Stamp(status)+"/"+Stamp(exit)+"/"+Stamp(deaf) : null;
            return true;
        }
        internal static bool On(El e)
        {
            object p;
            if (e.TryGetCurrentPattern(TogglePattern.Pattern,out p))
            {
                ToggleState state=((TogglePattern)p).Current.ToggleState;
                if (state==ToggleState.Indeterminate) throw new InvalidOperationException();
                return state==ToggleState.On;
            }
            string name=e.Current.Name;
            if (In(name,MuteOn) || In(name,DeafenOn)) return true;
            if (In(name,MuteOff) || In(name,DeafenOff)) return false;
            throw new InvalidOperationException("Unknown audio control");
        }
        // Read again immediately before toggling. Never retry a write on timeout.
        internal bool Change(El e,bool desired) {return Set(e,desired,this);}
        internal static bool Set(El e,bool desired,Channel channel=null)
        {
            object p;
            if (!e.Current.IsEnabled || On(e)==desired) return false;
            if(channel!=null && channel.Direct)
            {
                bool? sent=PanelPress.Try(channel,e,desired);
                if(sent.HasValue) return sent.Value;
            }
            bool toggle=e.TryGetCurrentPattern(TogglePattern.Pattern,out p);
            if(!toggle) p=e.GetCurrentPattern(InvokePattern.Pattern);
            if(channel!=null)
            {
                if(Desktop.Owner(channel.Window)!=channel.Pid) return false;
                var guard=WindowGuard.Capture(channel.Window,channel.Pid);
                if(guard!=null)
                {
                    if(Desktop.Owner(channel.Window)!=channel.Pid || !e.Current.IsEnabled || On(e)==desired) return false;
                    guard.Watch();
                }
            }
            if(toggle) ((TogglePattern)p).Toggle();
            else ((InvokePattern)p).Invoke();
            return true;
        }
    }
}
