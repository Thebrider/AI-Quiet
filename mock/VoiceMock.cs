using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Threading;
using System.Runtime.InteropServices;
using System.Threading;

internal sealed class VoiceMock : Window
{
    const int GWL_EXSTYLE = -20;
    const int WS_EX_TOOLWINDOW = 0x80, WS_EX_APPWINDOW = 0x40000, WS_EX_NOACTIVATE = 0x8000000;
    const int SWP_NOACTIVATE = 0x10, SWP_NOZORDER = 4, SWP_SHOWWINDOW = 0x40;
    [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr wnd, int id);
    [DllImport("user32.dll")] static extern int SetWindowLong(IntPtr wnd, int id, int value);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr wnd, IntPtr after, int x, int y, int width, int height, int flags);

    static T Identify<T>(T c, string id, string label) where T : ContentControl
    {
        AutomationProperties.SetAutomationId(c, id);
        AutomationProperties.SetName(c, label);
        if (!(c is GroupBox)) c.Content = label;
        return c;
    }

    // Let UIA return immediately, as a client might before its state catches up.
    // Keep an independent request counter to catch a second, unsafe toggle.
    sealed class DeafenButton : CheckBox
    {
        internal bool Late;
        readonly DispatcherTimer pending = new DispatcherTimer();
        int requests;

        internal DeafenButton()
        {
            pending.Interval = TimeSpan.FromMilliseconds(850);
            pending.Tick += delegate { pending.Stop(); IsChecked = true; };
        }

        protected override void OnToggle()
        {
            AutomationProperties.SetItemStatus(this, "request-" + (++requests));
            if (Late && IsChecked != true)
            {
                if (!pending.IsEnabled) pending.Start();
                return;
            }
            base.OnToggle();
        }
    }

    readonly CheckBox mute = Identify(new CheckBox(), "user-panel-mute", "Выключить микрофон");
    readonly DeafenButton deafen = Identify(new DeafenButton(), "user-panel-deafen", "Выключить звук");
    readonly Button dictation = new Button();
    readonly DispatcherTimer finish = new DispatcherTimer();
    bool priorMute;
    int step;

    // One label represents an unrelated static button. Portal has no
    // intermediate transcription phase. Classic and Codex both have one.
    static string[] Labels(string[] args)
    {
        foreach (var arg in args)
        {
            switch (arg)
            {
                case "--portal-ru": return new[] { "Диктовать", "Выключить диктовку" };
                case "--portal-en": return new[] { "Dictate", "Turn off dictation" };
                case "--classic-ru": return new[] { "Голосовая диктовка", "Остановить диктовку", "Расшифровка диктовки" };
                case "--classic-en": return new[] { "Voice dictation", "Stop dictation", "Transcribing dictation" };
                case "--other-ru": return new[] { "Голос" };
                case "--other-en": return new[] { "Voice options" };
            }
        }
        return new[] { "Диктовать", "Остановить диктовку", "Завершение диктовки" };
    }

    VoiceMock(bool muted, bool deaf, bool offline, bool late, string[] labels)
    {
        Title = "VoiceMock.UIA";
        Width = 400;
        Height = 240;
        Left = -16000;
        Top = -16000;
        WindowStartupLocation = WindowStartupLocation.Manual;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        ShowActivated = false;
        Opacity = 0;
        SourceInitialized += delegate {
            IntPtr h = new WindowInteropHelper(this).Handle;
            int ex = GetWindowLong(h,GWL_EXSTYLE);
            SetWindowLong(h,GWL_EXSTYLE,(ex | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE) & ~WS_EX_APPWINDOW);
        };
        Loaded += delegate {
            SetWindowPos(new WindowInteropHelper(this).Handle, IntPtr.Zero,
                -27000, -27000, 400, 240, SWP_NOACTIVATE | SWP_NOZORDER | SWP_SHOWWINDOW);
        };
        var root = new StackPanel();
        Content = root;
        var controls = new StackPanel();
        root.Children.Add(Identify(new GroupBox { Content = controls }, "user-panels", "User panels"));
        if (!offline)
        {
            var status = Identify(new Button(), "rtc-status", "Голосовая связь установлена");
            var disconnect = Identify(new Button(), "rtc-disconnect", "Отключиться");
            disconnect.Click += delegate {
                controls.Children.Remove(status);
                controls.Children.Remove(disconnect);
            };
            controls.Children.Add(status);
            controls.Children.Add(disconnect);
        }
        controls.Children.Add(mute);
        controls.Children.Add(deafen);
        mute.IsChecked = muted;
        deafen.Checked += delegate {
            priorMute = mute.IsChecked == true;
            mute.IsChecked = true;
        };
        deafen.Unchecked += delegate { mute.IsChecked = priorMute; };
        mute.Unchecked += delegate {
            if (deafen.IsChecked == true)
            {
                priorMute = false;
                deafen.IsChecked = false;
            }
        };
        deafen.Late = late;
        deafen.IsChecked = deaf;
        Identify(dictation, "dictation", labels[0]);
        root.Children.Add(Identify(new GroupBox { Content = dictation }, "composer", "Composer"));
        finish.Interval = TimeSpan.FromSeconds(1);
        finish.Tick += delegate {
            finish.Stop();
            step = 0;
            Identify(dictation, "dictation", labels[0]);
        };
        dictation.Click += delegate {
            if (labels.Length == 1 || finish.IsEnabled) return;
            step = (step + 1) % labels.Length;
            Identify(dictation, "dictation", labels[step]);
            if (step == 2) finish.Start();
        };
    }

    [STAThread]
    static int Main(string[] args)
    {
        try
        {
            int seconds = 90;
            foreach (var arg in args)
                if (arg.StartsWith("--seconds="))
                    seconds = Math.Min(115,Math.Max(1,Int32.Parse(arg.Substring(10))));
            using (new Timer(delegate { Environment.Exit(0); }, null, seconds*1000, Timeout.Infinite))
            {
                var app = new Application();
                return app.Run(new VoiceMock(Array.IndexOf(args,"--mute")>=0,
                    Array.IndexOf(args,"--deaf")>=0, Array.IndexOf(args,"--offline")>=0,
                    Array.IndexOf(args,"--late")>=0, Labels(args)));
            }
        }
        catch (Exception ex)
        {
            System.IO.File.WriteAllText(System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "mock-error.txt"), ex.ToString());
            return 2;
        }
    }
}
