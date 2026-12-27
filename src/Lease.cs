using System;
using System.Threading;

namespace AIQuiet
{
    // Only the instance which turned deafen on may take it off.
    // If the user intervenes, or the call changes, give up ownership.
    sealed class Lease
    {
#if TEST
        // UI tests must never touch a real audio endpoint.
        sealed class DiscordOutput : IDisposable
        {
            internal bool Begin() {return true;}
            internal void Check() {}
            internal bool End() {return true;}
            public void Dispose() {}
        }
#endif
        DiscordOutput output;
        bool micChanged, outputMuted;
        Channel call;
        string identity;
        bool wasMuted;
        internal bool Owns { get; private set; }
        internal bool Warning { get; private set; }
        internal string Result = Ui.Text("Waiting","Ожидание");

        // A slow or re-rendered Discord panel may acknowledge the toggle late.
        // Retry observations only. A second write could undo the first one.
        bool WaitFor(Channel c, bool target)
        {
            long start = Desktop.Now;
            bool rebind=false;
            int frame=0;
            do
            {
                Thread.Sleep(rebind ? 55 : 20);
                try
                {
                    if (c.Suspended && frame<2 && Desktop.Now-start>=(frame==0 ? 75 : 470))
                    {
                        frame++;
                        c.SyncPanel();
                        rebind=true;
                    }
                    if (c.Refresh(rebind))
                    {
                        if (!c.Connected || identity!=c.Identity) return false;
                        if (Channel.On(c.Stream ? c.Mic : c.Deaf)==target) return true;
                    }
                }
                catch (Exception) { /* A transient UIA failure is not a state change. */ }
                rebind=true;
            } while (Desktop.Now-start < 2200);
            return false;
        }
        // A minimized panel may temporarily stop exposing its controls. Retry
        // reads only, never follow a different window, connection or panel.
        bool RestoreSnapshot()
        {
            if(!call.SyncPanel()) return false;
            long start=Desktop.Now;
            do
            {
                if (Desktop.Owner(call.Window)!=call.Pid) return false;
                try
                {
                    if (call.Refresh(true))
                        return call.Connected && identity==call.Identity;
                }
                catch (Exception) { }
                Thread.Sleep(100);
            } while (Desktop.Now-start < 1800);
            return false;
        }
        void StartStream()
        {
            wasMuted=Channel.On(call.Mic);
            micChanged=false;
            if (!wasMuted)
            {
                if (!call.Change(call.Mic,true) || !WaitFor(call,true))
                {
                    Drop(Ui.Text("Check the stream microphone","Проверь микрофон на стриме"),true);
                    return;
                }
                micChanged=true;
            }
            Owns=true;
            output=new DiscordOutput();
            outputMuted=output.Begin();
            Warning=!outputMuted;
            Result=outputMuted ? Ui.Text("Stream and mic muted","Стрим и микрофон заглушены") :
                                 Ui.Text("Mic muted. Check stream audio.","Микрофон выключен. Проверь звук стрима.");
        }

        bool RestoreOutput()
        {
            if (output==null) return true;
            bool ok=false;
            try { ok=output.End(); }
            catch (Exception) {}
            finally
            {
                try {output.Dispose();} catch (Exception) {ok=false;}
                output=null;
            }
            return ok;
        }
        void EndStream()
        {
            Owns=false;
            bool restored=RestoreOutput();
            if (micChanged)
            {
                if (!RestoreSnapshot())
                {
                    Drop(Ui.Text("Stream changed. Check the mic.","Стрим изменился. Проверь микрофон."),true);
                    return;
                }
                if (Channel.On(call.Mic) && (!call.Change(call.Mic,false) || !WaitFor(call,false)))
                {
                    Drop(Ui.Text("Check the mic button in Discord","Проверь микрофон в Discord"),true);
                    return;
                }
            }
            if (!restored || !outputMuted)
            {
                Drop(Ui.Text("Check Discord in Volume mixer","Проверь Discord в микшере громкости"),true);
                return;
            }
            Result=wasMuted ? Ui.Text("Stream restored. Mic stayed muted","Звук стрима вернулся. Микрофон выключен") :
                              Ui.Text("Stream and mic restored","Стрим и микрофон восстановлены");
        }

        void Drop(string reason, bool warn)
        {
            Owns=false;
            if (!RestoreOutput()) {warn=true;reason=Ui.Text("Check Discord in Volume mixer","Проверь Discord в микшере громкости");}
            Result=reason;
            Warning=warn;
        }
        internal void Begin(Channel channel)
        {
            if (Owns) return;
            call=channel;
            Warning=false;
            try
            {
                if (call==null) {Drop(Ui.Text("Discord voice panel unavailable","Панель Discord недоступна"),true);return;}
                if (call.Suspended && (!call.SyncPanel() || !call.Refresh(true)))
                {Drop(Ui.Text("Could not check minimized Discord","Не удалось проверить свёрнутый Discord"),true);return;}
                if (!call.Connected) {Drop(Ui.Text("Not in a voice channel","Вне канала"),false);return;}
                identity=call.Identity;
                if (call.Stream) {StartStream();return;}
                if (Channel.On(call.Deaf)) {Drop(Ui.Text("Already deafened","Звук уже отключён"),false);return;}
                wasMuted=Channel.On(call.Mic);
                if (!call.Change(call.Deaf,true)) {Drop(Ui.Text("Deafen control unavailable","Переключатель недоступен"),true);return;}
                if (!WaitFor(call,true)) {Drop(Ui.Text("Deafen unconfirmed. Check Discord manually.","Отключение не подтверждено. Проверь Discord вручную."),true);return;}
                Owns=true;
                Result=Ui.Text("Discord deafened","Discord заглушён");
            }
            catch (Exception) {Drop(Ui.Text("Check your Discord audio","Проверь звук в Discord"),true);}
        }
        internal void Check()
        {
            if (!Owns) return;
            try
            {
                if (Desktop.Owner(call.Window)!=call.Pid) {Drop(Ui.Text("Discord window closed","Окно Discord закрыто"),true);return;}
                if (output!=null) output.Check();
                if (!call.Refresh(true)) return;
                if (!call.Connected || identity!=call.Identity) {Drop(Ui.Text("Connection changed","Соединение изменилось"),true);return;}
                if (!Channel.On(call.Stream ? call.Mic : call.Deaf)) {Drop(Ui.Text("Manual change detected","Звук изменён вручную"),false);return;}
            }
            catch (Exception) { /* Temporary UIA failure. End requires a fresh, verified snapshot. */ }
        }
        internal void End()
        {
            if (!Owns) return;
            try
            {
                if (call.Stream) {EndStream();return;}
                if (!RestoreSnapshot())
                { Drop(Ui.Text("Could not verify the call. Check Discord audio.","Не удалось проверить звонок. Проверь звук в Discord."),true);return; }
                if (!Channel.On(call.Stream ? call.Mic : call.Deaf)) {Drop(Ui.Text("Manual change detected","Звук изменён вручную"),false);return;}
                Owns=false;
                if (!call.Change(call.Deaf,false) || !WaitFor(call,false))
                { Drop(Ui.Text("Check the deafen button in Discord","Проверь наушники в Discord"),true);return; }
                // Discord normally preserves the manual mute itself. Never issue an
                // unmute command for the microphone, even if a mute remains on.
                if (wasMuted || Channel.On(call.Mic))
                {
                    Thread.Sleep(wasMuted ? 90 : 300);
                    if (!RestoreSnapshot() || Channel.On(call.Deaf))
                    {Drop(Ui.Text("Check the mic button in Discord","Проверь микрофон в Discord"),true);return;}
                    bool muted=Channel.On(call.Mic);
                    if (!wasMuted && muted)
                    {Drop(Ui.Text("Audio restored. Mic still muted","Звук вернулся. Микрофон выключен"),true);return;}
                    if (wasMuted && !muted)
                    {
                        call.Change(call.Mic,true);
                        Thread.Sleep(100);
                        if (!RestoreSnapshot() || !Channel.On(call.Mic)) {Drop(Ui.Text("Check the mic button in Discord","Проверь микрофон в Discord"),true);return;}
                    }
                }
                Result=wasMuted ? Ui.Text("Microphone stayed muted","Микрофон остался выключен") : Ui.Text("Audio restored","Звук восстановлен");
            }
            catch (Exception) { Drop(Ui.Text("Check your Discord audio","Проверь звук в Discord"),true); }
        }
    }
}
