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
            bool found=false, recognized=false, portable=false;
            foreach(string name in names)
            foreach(Process p in Process.GetProcessesByName(name))
            using(p)
            {
                try
                {
                    uint pid=(uint)p.Id;
                    if(p.MainWindowHandle==IntPtr.Zero) continue;
                    found=true;
                    foreach(IntPtr w in Desktop.Windows(pid))
                    {
                        var ui=Dictation.Open(w);
                        if(ui==null || ui.App!=expected) continue;
                        if(ui.ByAudio)
                        {
                            using(var audio=new CaptureProbe())
                            {
                                int state=audio.Read(Client.Hermes,ui.Image);
                                if(state<0) return Ui.Text("Mic mode · session unavailable","По микрофону · сеанс недоступен");
                                return state==1 ? Ui.Text("Mic mode · mic in use","По микрофону · микрофон занят") :
                                    Ui.Text("Mic mode · waiting for capture","По микрофону · жду начала записи");
                            }
                        }
                        if(ui.Portable) portable=true; else recognized=true;
                        Phase phase=ui.Read();
                        if((phase==Phase.Recording || phase==Phase.Starting) && (!ui.Portable || ui.Available))
                            return Ui.Text("Dictating","Идёт диктовка");
                        if(phase==Phase.Idle && ui.Available)
                            return Ui.Text("Mic button detected","Кнопка диктовки найдена");
                    }
                }
                catch(Exception) { }
            }
            if(portable && HermesAudio.Selected!=null) return Ui.Text(
                "Different build. Turn Hermes mic mode off and back on.",
                "Другая сборка. Сними и снова поставь галочку «По микрофону Hermes».");
            if(portable) return Ui.Text("No button. Try “Hermes mic mode”","Кнопка не найдена. Попробуй „По микрофону Hermes“");
            if(recognized) return Ui.Text("Open a chat with a mic button","Открой чат с кнопкой микрофона");
            if(found && expected==Client.Hermes) return Ui.Text(
                "Window unavailable. Check access and AIQUIET_HERMES_EXE.",
                "Окно недоступно. Проверь права и путь AIQUIET_HERMES_EXE.");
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
            sb.AppendLine("Hermes — "+ClientStatus(Client.Hermes,HermesPath.Names));
            sb.Append("Codex — "+ClientStatus(Client.Codex,"ChatGPT"));
            return sb.ToString();
        }
    }
}
