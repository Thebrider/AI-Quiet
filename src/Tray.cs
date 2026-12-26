using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.IO.MemoryMappedFiles;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using System.Text;
using System.Reflection;

[assembly: AssemblyTitle("AI Quiet")]
[assembly: AssemblyDescription("Automatically deafen Discord during dictation in Codex and Hermes Desktop")]
[assembly: AssemblyProduct("AI Quiet")]
[assembly: AssemblyVersion("1.4.0.0")]

namespace AIQuiet
{
    sealed class Tray : ApplicationContext
    {
        const string token=@"Local\AIQuiet.v1.";
        readonly Watcher watcher=new Watcher();
        readonly NotifyIcon icon = new NotifyIcon();
        readonly System.Windows.Forms.Timer timer=new System.Windows.Forms.Timer();
        readonly EventWaitHandle exit;
        readonly Icon ready, busy, off;
        readonly ToolStripMenuItem state, last, pause, startup, quit;
        readonly MemoryMappedFile info=MemoryMappedFile.CreateNew(token+"Status",2048);
        readonly string link=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Startup),"AIQuiet.lnk");
        string previous;
        volatile string report;
        readonly ToolStripMenuItem diagnostics, micMode;
        bool leaving;
        [DllImport("user32.dll")] static extern bool DestroyIcon(IntPtr h);
        static Icon MakeIcon(Color color)
        {
            using (var picture=new Bitmap(32,32))
            using (var g=Graphics.FromImage(picture))
            using (var fill=new SolidBrush(color))
            using (var pen=new Pen(Color.FromArgb(21,29,44),3.3f))
            {
                g.SmoothingMode=SmoothingMode.AntiAlias;
                g.FillEllipse(fill,1,1,30,30);
                pen.StartCap=pen.EndCap=LineCap.Round;
                int[] lengths={3,7,10,5,2};
                for(int i=0;i<5;i++) g.DrawLine(pen,6+5*i,16-lengths[i],6+5*i,16+lengths[i]);
                IntPtr h=picture.GetHicon();
                try {using(Icon temp=Icon.FromHandle(h)) return (Icon)temp.Clone();}
                finally { DestroyIcon(h); }
            }
        }
        static ToolStripMenuItem Item(ContextMenuStrip menu,string name, EventHandler click)
        {
            var item=new ToolStripMenuItem(name);
            if(click!=null) item.Click+=click;
            else item.Enabled=false;
            menu.Items.Add(item);
            return item;
        }
        Tray(EventWaitHandle signal)
        {
            exit=signal;
            ready=MakeIcon(Color.FromArgb(100,233,206));
            busy=MakeIcon(Color.FromArgb(255,182,76));
            off=MakeIcon(Color.LightGray);
            var menu=new ContextMenuStrip();
            state=Item(menu,"AI Quiet",null);
            last=Item(menu,"",null);
            menu.Items.Add(new ToolStripSeparator());
            diagnostics=Item(menu,Ui.Text("Check apps…","Проверить приложения…"),delegate{
                diagnostics.Enabled=false;
                ThreadPool.QueueUserWorkItem(delegate{
                    try { report=Readiness.Check()+"\n\n"+watcher.Last; }
                    catch (Exception) { report=Ui.Text("Check failed. Restore your windows and retry.","Открой окна приложений и повтори проверку."); }
                });
            });
            micMode=Item(menu,Ui.Text("Hermes mic mode","По микрофону Hermes"),ToggleMicMode);
            pause=Item(menu,Ui.Text("Pause","Приостановить"),delegate{watcher.Paused=!watcher.Paused;});
            startup=Item(menu,Ui.Text("Start with Windows","Запускать вместе с Windows"),ToggleStartup);
            quit=Item(menu,Ui.Text("Exit","Выйти"),delegate { RequestExit(); });
            menu.Opening+=delegate {
                startup.Checked=File.Exists(link);
                micMode.Checked=HermesAudio.Selected!=null;
                micMode.Enabled=micMode.Checked || !watcher.InSession && !leaving;
            };
            icon.ContextMenuStrip=menu;
            icon.Icon=ready;
            icon.Text="AI Quiet";
            icon.Visible=true;
            timer.Interval=220;
            timer.Tick+=Tick;
            timer.Start();
            var thread=new Thread(watcher.Run){Name="AI Quiet",IsBackground=true};
            thread.SetApartmentState(ApartmentState.MTA);
            thread.Start();
        }
        void ToggleMicMode(object sender,EventArgs args)
        {
            string title=micMode.Text;
            try
            {
                if(HermesAudio.Selected!=null)
                {
                    if(watcher.InSession && MessageBox.Show(Ui.Text(
                        "Turn off mic mode now? This can restore your Discord microphone during a recording.",
                        "Выключить режим сейчас? Микрофон Discord может включиться во время записи."),
                        title,MessageBoxButtons.YesNo,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)!=DialogResult.Yes) return;
                    HermesAudio.Select(null);
                    return;
                }
                var images=HermesAudio.OpenImages();
                if(images.Count!=1)
                {
                    MessageBox.Show(images.Count==0 ? Ui.Text(
                        "Open the Hermes desktop window first. Check AIQUIET_HERMES_EXE if set.",
                        "Сначала открой окно Hermes. Если задана AIQUIET_HERMES_EXE, проверь путь.") :
                        Ui.Text("Keep only one Hermes build open and retry.",
                                "Оставь открытой одну сборку Hermes и попробуй снова."),title);
                    return;
                }
                string image=System.Linq.Enumerable.Single(images);
                string message=Ui.Text(
                    "Use this mode if the dictation button is missing. In the active Hermes window, ANY new mic session can silence Discord, including a voice call. An always-open mic may prevent detection or restoration.\n\n",
                    "Этот режим пригодится, если кнопка диктовки не найдена. В активном окне Hermes любое новое включение микрофона заглушит Discord, даже голосовой чат. Если микрофон постоянно занят, режим может не сработать или не вернуть звук.\n\n")+
                    image+Ui.Text("\n\nSave this path locally and enable mic mode?",
                    "\n\nСохранить этот путь на компьютере и включить режим?");
                if(MessageBox.Show(message,title,MessageBoxButtons.YesNo,MessageBoxIcon.Question,
                    MessageBoxDefaultButton.Button2)==DialogResult.Yes && !watcher.InSession)
                    HermesAudio.Select(image);
            }
            catch(Exception)
            {
                MessageBox.Show(Ui.Text("Could not change mic mode. Check the local AIQuiet folder.",
                    "Не удалось изменить режим. Проверь папку AIQuiet в LocalAppData."),title);
            }
        }
        void ToggleStartup(object sender,EventArgs args)
        {
            try
            {
                dynamic shell=Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
                dynamic shortcut=shell.CreateShortcut(link);
                if (File.Exists(link))
                {
                    if (!String.Equals((string)shortcut.TargetPath,Application.ExecutablePath,StringComparison.OrdinalIgnoreCase))
                        throw new IOException(Ui.Text("This shortcut points to a different file.","Этот ярлык ведёт к другому файлу."));
                    File.Delete(link);
                }
                else
                {
                    shortcut.TargetPath=Application.ExecutablePath;
                    shortcut.WorkingDirectory=AppDomain.CurrentDomain.BaseDirectory;
                    shortcut.Description=Ui.Text("Deafen Discord during dictation in Codex and Hermes Desktop","Управление звуком Discord при диктовке в Codex и Hermes Desktop");
                    shortcut.Save();
                }
            }
            catch(Exception e) { MessageBox.Show(e.Message,Ui.Text("AI Quiet startup","Автозапуск AI Quiet")); }
        }
        void RequestExit()
        {
            leaving=true; watcher.Stop=true;
            pause.Enabled=false; quit.Enabled=false;
        }
        void Tick(object sender,EventArgs args)
        {
            if (exit.WaitOne(0)) RequestExit();
            if (watcher.Ended.WaitOne(0)) { ExitThread(); return; }
            string text=leaving ? Ui.Text("Exiting after dictation","Выйду после диктовки") : watcher.State;
            string msg=text+"\n"+watcher.Last;
            if (msg!=previous)
            {
                state.Text="AI Quiet · "+text;
                last.Text=watcher.Last;
                icon.Text=state.Text.Substring(0,Math.Min(63,state.Text.Length));
                icon.Icon=watcher.InSession ? busy : watcher.Paused ? off : ready;
                pause.Text=watcher.Paused ? Ui.Text("Resume","Возобновить") : Ui.Text("Pause","Приостановить");
                pause.Enabled=!watcher.InSession && !leaving;
                quit.Text=watcher.InSession ? Ui.Text("Exit after dictation","Выйти после диктовки") : Ui.Text("Exit","Выйти");
                using(var map=info.CreateViewAccessor())
                {
                    var data=Encoding.UTF8.GetBytes(msg);
                    map.WriteArray(4,data,0,data.Length);
                    map.Write(0,data.Length);
                }
                previous=msg;
            }
            if (report!=null)
            {
                string message=report;
                report=null;
                diagnostics.Enabled=true;
                MessageBox.Show(message,"AI Quiet "+Assembly.GetExecutingAssembly().GetName().Version.ToString(3),MessageBoxButtons.OK,MessageBoxIcon.Information);
            }
            if(watcher.Alarm!=null)
            {
                string alert=watcher.Alarm;
                watcher.Alarm=null;
                icon.ShowBalloonTip(3000,"AI Quiet",alert,ToolTipIcon.Warning);
            }
        }
        protected override void ExitThreadCore()
        {
            timer.Stop();
            icon.Visible=false;
            icon.Dispose();
            ready.Dispose(); busy.Dispose(); off.Dispose();
            info.Dispose();
            base.ExitThreadCore();
        }
        [STAThread]
        static void Main(string[] args)
        {
            if(args.Length>0 && args[0]=="--stop")
            {
                EventWaitHandle s;
                if(EventWaitHandle.TryOpenExisting(token+"Exit",out s)) using(s) s.Set();
                return;
            }
            bool created;
            using(var mutex=new Mutex(true,token+"Instance",out created))
            {
                if(!created) return;
                Desktop.SetProcessDpiAwarenessContext(new IntPtr(-4));
                Application.EnableVisualStyles();
                using(var signal=new EventWaitHandle(false,EventResetMode.AutoReset,token+"Exit"))
                using(var context=new Tray(signal)) Application.Run(context);
            }
        }
    }
}
