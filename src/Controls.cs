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

    // Match the composer's own controls inside an already verified desktop window.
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
        internal Dictation(IntPtr w, Client client)
        {
            if (client!=Client.Codex && client!=Client.Hermes) throw new ArgumentException("client");
            App=client;
            window = w;
            pid = Desktop.Owner(w);
            root = El.FromHandle(w);
        }
        Phase Classify(El b)
        {
            Phase result;
            var labels=App==Client.Hermes ? hermesLabels : codexLabels;
            return b != null && labels.TryGetValue(b.Current.Name, out result) ? result : Phase.Missing;
        }
        bool IsComposer(El b)
        {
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
                if (b.Current.IsOffscreen && code == Phase.Idle) continue;
                if (!IsComposer(b)) continue;
                if (code != Phase.Missing && (result==Phase.Missing || code==Phase.Recording || result==Phase.Idle && code!=Phase.Idle)) { best = b; result = code; }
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
        internal bool CenterHit()
        {
            if (button == null) return false;
            Rect r=button.Current.BoundingRectangle;
            return Hit((int)(r.Left+r.Width/2),(int)(r.Top+r.Height/2));
        }
    }

    // Restrict writes to the two user controls of the local Discord Phoenix client.
    sealed class Channel
    {
        internal IntPtr Window;
        internal uint Pid;
        internal El Panel, Status, Deaf, Mic;
        internal bool Connected;
        internal string Identity;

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
                        if (result!=null) return result;
                    }
                } catch (Exception) {}
            }
            return null;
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
#if !TEST
            if (app.Current.ClassName != "Zed::Window") return null;
#endif
            El panel=Desktop.Id(app,"user-panels");
            if (panel == null) return null;
            var c=new Channel { Window=w, Pid=Desktop.Owner(w), Panel=panel };
            if (!c.Refresh()) return null;
            return c;
        }
        static string Stamp(El e) { return String.Join(".",e.GetRuntimeId()); }
        internal bool Refresh(bool rebind=false)
        {
            if (Desktop.Owner(Window)!=Pid) return false;
            if (rebind)
            {
                var app=El.FromHandle(Window);
                if (app.Current.ProcessId!=Pid) return false;
                var panel=Desktop.Id(app,"user-panels");
                if (panel==null) return false;
                Panel=panel;
            }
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
            var p=(TogglePattern)e.GetCurrentPattern(TogglePattern.Pattern);
            ToggleState state=p.Current.ToggleState;
            if (state==ToggleState.Indeterminate) throw new InvalidOperationException();
            return state==ToggleState.On;
        }
        // Read again immediately before toggling. Never retry a write on timeout.
        internal static bool Set(El e,bool desired)
        {
            if (!e.Current.IsEnabled || On(e)==desired) return false;
            ((TogglePattern)e.GetCurrentPattern(TogglePattern.Pattern)).Toggle();
            return true;
        }
    }
}
