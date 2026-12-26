using System;
using System.Threading;

namespace AIQuiet
{
    // Only the instance which turned deafen on may take it off.
    // If the user intervenes, or the call changes, give up ownership.
    sealed class Lease
    {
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
            do
            {
                Thread.Sleep(rebind ? 55 : 20);
                try
                {
                    if (c.Refresh(rebind))
                    {
                        if (!c.Connected || identity!=c.Identity) return false;
                        if (Channel.On(c.Deaf)==target) return true;
                    }
                }
                catch (Exception) { /* A transient UIA failure is not a state change. */ }
                rebind=true;
            } while (Desktop.Now-start < 1450);
            return false;
        }
        void Drop(string reason, bool warn)
        {
            Owns=false;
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
                if (!call.Connected) {Drop(Ui.Text("Not in a voice channel","Вне канала"),false);return;}
                identity=call.Identity;
                if (Channel.On(call.Deaf)) {Drop(Ui.Text("Already deafened","Звук уже отключён"),false);return;}
                wasMuted=Channel.On(call.Mic);
                if (!Channel.Set(call.Deaf,true)) {Drop(Ui.Text("Deafen control unavailable","Переключатель недоступен"),true);return;}
                if (!WaitFor(call,true)) {Drop(Ui.Text("Could not confirm deafen. Check Discord.","Не удалось подтвердить отключение"),true);return;}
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
                if (!call.Refresh(true)) return;
                if (!call.Connected || identity!=call.Identity) {Drop(Ui.Text("Connection changed","Соединение изменилось"),true);return;}
                if (!Channel.On(call.Deaf)) {Drop(Ui.Text("Manual change detected","Звук изменён вручную"),false);return;}
            }
            catch (Exception) { /* Temporary UIA failure. End requires a fresh, verified snapshot. */ }
        }
        internal void End()
        {
            if (!Owns) return;
            try
            {
                bool readable=false;
                for (int i=0; i<5 && !readable; i++)
                {
                    if (i>0) Thread.Sleep(110);
                    try { readable=call.Refresh(true); } catch (Exception) {}
                }
                if (!readable || !call.Connected || identity!=call.Identity)
                { Drop(Ui.Text("Call changed. Check your audio.","Проверь звук после смены канала"),true);return; }
                if (!Channel.On(call.Deaf)) {Drop(Ui.Text("Manual change detected","Звук изменён вручную"),false);return;}
                Owns=false;
                if (!Channel.Set(call.Deaf,false) || !WaitFor(call,false))
                { Drop(Ui.Text("Check the deafen button in Discord","Проверь наушники в Discord"),true);return; }
                // Discord normally preserves the manual mute itself. Never issue an
                // unmute command for the microphone, even if a mute remains on.
                if (wasMuted)
                {
                    Thread.Sleep(90);
                    if (!call.Refresh(true) || identity!=call.Identity || Channel.On(call.Deaf))
                    {Drop(Ui.Text("Check the mic button in Discord","Проверь микрофон в Discord"),true);return;}
                    if (!Channel.On(call.Mic))
                    {
                        Channel.Set(call.Mic,true);
                        Thread.Sleep(100);
                        if (!call.Refresh(true) || call.Identity!=identity || !Channel.On(call.Mic)) {Drop(Ui.Text("Check the mic button in Discord","Проверь микрофон в Discord"),true);return;}
                    }
                }
                Result=wasMuted ? Ui.Text("Microphone stayed muted","Микрофон остался выключен") : Ui.Text("Audio restored","Звук восстановлен");
            }
            catch (Exception) { Drop(Ui.Text("Check your Discord audio","Проверь звук в Discord"),true); }
        }
    }
}
