using System;
using System.Diagnostics;
using System.Text;

namespace AIQuiet
{
    // An on-demand, read-only report. No chat text, account names or paths.
    internal static class Readiness
    {
        static string ClientStatus(Client expected, params string[] names)
        {
            bool found=false, recognized=false;
            foreach(string name in names)
            foreach(Process p in Process.GetProcessesByName(name))
            using(p)
            {
                try
                {
                    uint pid=(uint)p.Id;
                    if(p.MainWindowHandle==IntPtr.Zero) continue;
                    found=true;
                    if(CaptureProbe.Identify(pid)!=expected) continue;
                    recognized=true;
                    foreach(IntPtr w in Desktop.Windows(pid))
                    {
                        var ui=new Dictation(w,expected);
                        Phase phase=ui.Read();
                        if(phase==Phase.Recording || phase==Phase.Starting)
                            return Ui.Text("Dictating","Идёт диктовка");
                        if(phase==Phase.Idle && ui.Available)
                            return Ui.Text("Mic button detected","Кнопка диктовки найдена");
                    }
                }
                catch(Exception) { }
            }
            if(recognized) return Ui.Text("Open a chat with a mic button","Открой чат с кнопкой микрофона");
            return found ? Ui.Text("Unrecognized desktop build","Сборка не распознана") :
                           Ui.Text("No desktop window","Окно не найдено");
        }
        internal static string Check()
        {
            var sb=new StringBuilder();
            Channel call=Channel.Locate();
            string status;
            if(call==null)
                status=Channel.Running() ? Ui.Text("Open the main window. Voice controls unavailable.","Открой главное окно. Кнопки связи не найдены.") :
                                           Ui.Text("Not running","Не запущен");
            else if(!call.Connected) status=call.Mode+Ui.Text(" · Not connected"," · Вне канала");
            else if(call.Stream) status=Ui.Text("Full screen · microphone and mixer","Полный экран · микрофон и микшер");
            else status=call.Mode+Ui.Text(" · Voice controls found"," · Кнопки связи найдены");
            sb.AppendLine("Discord — "+status);
            if(call!=null && call.Stream) sb.AppendLine(Ui.Text("Discord audio · ","Звук Discord · ")+DiscordOutput.Inspect());
            sb.AppendLine("Hermes — "+ClientStatus(Client.Hermes,"Hermes","Hermes Agent","Hermes Desktop","Hermes Light","hermes-canary","hermes-light-canary"));
            sb.Append("Codex — "+ClientStatus(Client.Codex,"ChatGPT"));
            return sb.ToString();
        }
    }
}
