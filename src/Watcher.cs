using System;
using System.Collections.Generic;
using System.Threading;

namespace AIQuiet
{
    sealed class Completion
    {
        long quietSince=-1;
        internal bool Started, Captured;
        readonly Client app;
        readonly bool byAudio;
        internal Completion(Client app=Client.Codex,bool byAudio=false)
        {
            this.app=app;
            this.byAudio=byAudio;
        }
        internal bool Finished(Phase phase, int audio, bool alive, bool held, long elapsed)
        {
            if (audio==1) Captured=true;
            if (byAudio)
            {
                // A renderer can keep capturing after its window disappears.
                if (audio==1 || audio<0 && alive) {quietSince=-1;return false;}
                if (quietSince<0) quietSince=elapsed;
                return elapsed-quietSince>=500;
            }
            // Hermes can keep a separate wake-word stream open indefinitely.
            // Its confirmed off switch is authoritative, even with that stream.
            bool hermes=app==Client.Hermes;
            bool explicitOff=phase==Phase.Idle || phase==Phase.Ending;
            if (phase==Phase.Recording || phase==Phase.Starting || (audio==1 && !hermes))
            {
                Started=true;
                quietSince=-1;
                return false;
            }
            if (hermes && alive && !explicitOff && audio==1) {quietSince=-1;return false;}
            if (held && !Started) {quietSince=-1;return false;}
            if (quietSince<0) quietSince=elapsed;
            long quiet=elapsed-quietSince;
            if (!alive) return quiet>=450;
            if (explicitOff)
                return quiet >= (Started ? 175 : hermes ? 1500 : 900);
            // A tab may be changing. Don't assume a lost UIA element means Stop.
            if (audio<0) return false;
            return quiet >= (Captured ? 650 : 1900);
        }
    }

    sealed class Take
    {
        internal readonly Dictation Source;
        internal readonly Completion Done;
        internal readonly long Began=Desktop.Now;
        internal Take(Dictation source,bool clicked)
        {
            Source=source;
            Done=new Completion(source.App,source.ByAudio){Started=!clicked,Captured=source.ByAudio};
        }
    }

    sealed class Watcher
    {
        internal volatile bool Stop, Paused, InSession;
        internal volatile string State=Ui.Text("Starting","Запуск");
        internal volatile string Last=Ui.Text("No dictation yet","Пока не было записей");
        internal volatile string Alarm;
        internal readonly ManualResetEvent Ended = new ManualResetEvent(false);
        readonly CaptureProbe audio = new CaptureProbe();
        long start, checkAt, nextFocus, nextSample;
        Dictation source;
        readonly List<Take> takes=new List<Take>();
        Lease lease;
        IntPtr focus;
        bool down;
        string origin;
        string selection;
        bool captured;
        int firstMs;

        void Begin(bool clicked)
        {
            takes.Add(new Take(source,clicked));
            if (InSession)
            {
                if (!origin.Contains(source.App.ToString())) origin+=" + "+source.App;
                Last=origin+" · "+lease.Result;
                return;
            }
            start=Desktop.Now;
            origin=source.App+(source.ByAudio ? Ui.Text(" · mic mode"," · по микрофону") :
                               clicked ? Ui.Text(" · button"," · кнопка") : Ui.Text(" · dictation"," · диктовка"));
            captured=false;
            InSession=true;
            State=Ui.Text("Checking Discord","Проверяю Discord");
            lease=new Lease();
            Channel channel=null;
            try { channel=Channel.Locate(); } catch (Exception) {}
            if (channel==null && !Channel.Running()) lease.Result=Ui.Text("Discord is not running","Discord не запущен");
            else lease.Begin(channel);
            firstMs=(int)(Desktop.Now-start);
            Last=origin+" · "+lease.Result;
            State=lease.Result;
            if (lease.Warning) Alarm=lease.Result;
            checkAt=nextSample=0;
        }

        void Listen()
        {
            if (Desktop.Now<nextSample) return;
            for (int i=takes.Count-1;i>=0;i--)
            {
                Take t=takes[i];
                bool alive=t.Source.Alive;
                Phase p=alive ? t.Source.Read() : Phase.Missing;
                int result=audio.Read(t.Source.App,t.Source.Image);
                bool cancelled=t.Source.ByAudio && !HermesAudio.SameImage(t.Source.Image,HermesAudio.Selected);
                bool finished=cancelled || t.Done.Finished(p,result,alive,!t.Source.ByAudio && Desktop.PrimaryDown(),Desktop.Now-t.Began);
                captured|=t.Done.Captured;
                if (finished) takes.RemoveAt(i);
            }
            long now=Desktop.Now;
            nextSample=now+55;
            if (now >= checkAt)
            {
                lease.Check();
                checkAt=now+220;
                State=lease.Result;
            }
            if (takes.Count==0)
            {
                lease.End();
                Last=origin+" · "+lease.Result+" · "+firstMs+Ui.Text(" ms"," мс") +
                     (captured ? Ui.Text(" · capture detected"," · захват подтверждён") : Ui.Text(" · button only"," · по кнопке"));
                if (lease.Warning) Alarm=lease.Result;
                lease=null;
                source=null;
                InSession=false;
                focus=IntPtr.Zero;
                State=Ui.Text("Ready","Готов");
            }
        }

        void Ready(string message) { if (!InSession) State=message; }
        int Detect()
        {
            if (Paused) { State=Ui.Text("Paused","Приостановлено"); focus=IntPtr.Zero;source=null;return 160; }
            IntPtr fg=Desktop.GetForegroundWindow();
            long now=Desktop.Now;
            if (fg!=focus || now>=nextFocus || selection!=HermesAudio.Selected)
            {
                selection=HermesAudio.Selected;
                var next=Dictation.Refresh(fg,fg==focus ? source : null);
                if(next!=source) down=false;
                source=next;
                nextFocus=now+1800;
                focus=fg;
            }
            if (source==null) { Ready(Ui.Text("Waiting for Codex or Hermes","Жду Codex или Hermes")); return 40; }
            foreach (Take t in takes)
                if (t.Source.Window==fg && t.Source.Alive) return 32;
            if (source.ByAudio)
            {
                if (now<source.NextCheck) return 20;
                source.NextCheck=now+110;
                int state=audio.Read(Client.Hermes,source.Image);
                if (source.Edge.Began(state) && Desktop.GetForegroundWindow()==fg && source.Alive &&
                    HermesAudio.SameImage(source.Image,HermesAudio.Selected))
                {
                    Begin(false);
                    return 10;
                }
                Ready(state<0 ? Ui.Text("Hermes · capture unavailable","Hermes · сеанс недоступен") :
                      state==1 ? Ui.Text("Hermes · mic already active","Hermes · микрофон уже занят") :
                      Ui.Text("Hermes · waiting for capture","Hermes · жду начала записи"));
                return 25;
            }
            bool pressed=Desktop.PrimaryDown();
            bool edge=pressed && !down;
            down=pressed;
            Desktop.Pos pt;
            if (edge && Desktop.Pointer(out pt) && source.Hit(pt.x,pt.y) && Desktop.GetForegroundWindow()==fg && source.Alive)
            {
                Begin(true);
                return 10;
            }
            if (now>=source.NextCheck)
            {
                Phase p=source.Read();
                if ((p==Phase.Starting || p==Phase.Recording) && (!source.Portable || source.Available) &&
                    Desktop.GetForegroundWindow()==fg && source.Alive)
                {
                    Begin(false);
                    return 10;
                }
                source.NextCheck=now+(p==Phase.Missing ? 850 : 110);
                Ready(source.App+(p==Phase.Missing ? Ui.Text(" · waiting for mic button"," · жду кнопку") : Ui.Text(" · ready for dictation"," · готов к диктовке")));
            }
            return 12;
        }

        internal void Run()
        {
            try
            {
                // Initialise UIA before the first press. No audio streams are opened.
                try {Channel.Locate();} catch (Exception) {}
                while (!Stop || InSession)
                {
                    try
                    {
                        int delay=40;
                        try { if (!Stop) delay=Detect(); }
                        catch (Exception) { focus=IntPtr.Zero;source=null;Ready(Ui.Text("Retrying","Повторяю проверку")); }
                        if (InSession) Listen();
                        Thread.Sleep(delay);
                    }
                    catch (Exception)
                    {
                        if (!InSession) {focus=IntPtr.Zero; source=null;}
                        State=Ui.Text("Retrying","Повторяю проверку");
                        Thread.Sleep(400);
                    }
                }
            }
            finally { audio.Dispose(); Ended.Set(); }
        }
    }
}
