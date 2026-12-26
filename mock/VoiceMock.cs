using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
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

    // Expose the web composer's UIA class while keeping the native Invoke pattern.
    sealed class ComposerButton : Button
    {
        readonly string className;
        internal ComposerButton(string name) { className = name; }
        protected override AutomationPeer OnCreateAutomationPeer() { return new Peer(this); }

        sealed class Peer : ButtonAutomationPeer
        {
            internal Peer(ComposerButton button) : base(button) { }
            protected override string GetClassNameCore() { return ((ComposerButton)Owner).className; }
        }
    }

    readonly CheckBox mute = Identify(new CheckBox(), "user-panel-mute", "Выключить микрофон");
    readonly DeafenButton deafen = Identify(new DeafenButton(), "user-panel-deafen", "Выключить звук");
    sealed class DictationSwitch : CheckBox
    {
        protected override AutomationPeer OnCreateAutomationPeer() { return new Peer(this); }
        sealed class Peer : CheckBoxAutomationPeer
        {
            internal Peer(DictationSwitch button) : base(button) { }
            protected override string GetClassNameCore() {return "portal-composer-mic";}
        }
    }
    readonly System.Windows.Controls.Primitives.ButtonBase dictation;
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

    Button AddAction(StackPanel root, string name, Action action = null)
    {
        var b = Identify(new Button(), "", name);
        AutomationProperties.SetItemStatus(b, "request-0");
        int requests = 0;
        b.Click += delegate {
            AutomationProperties.SetItemStatus(b, "request-" + (++requests));
            if (action == null) AutomationProperties.SetItemStatus(this, "unexpected-action");
            else action();
        };
        root.Children.Add(b);
        return b;
    }

    // Both layouts are deliberately flat. Neither supplies a user-panels group,
    // button IDs, or TogglePattern. The accessible name describes the next action.
    void AddInvokeLayout(StackPanel root, bool fullscreen, bool ru, bool muted)
    {
        if (fullscreen)
        {
            var title = new TextBlock { Text = "Mock Stream" };
            AutomationProperties.SetAutomationId(title, "call-header-title");
            AutomationProperties.SetName(title, title.Text);
            var icon = new Image { Width = 16, Height = 16 };
            AutomationProperties.SetAutomationId(icon, "call-header-icon");
            AutomationProperties.SetName(icon, "Mock Stream Icon");
            root.Children.Add(title);
            root.Children.Add(icon);
        }
        bool deaf = false;
        Button mic = null, headphones = null;
        string muteLabel = ru ? (fullscreen ? "Заглушить" : "Отключить микрофон") : "Mute";
        string unmuteLabel = ru ? (fullscreen ? "Вкл. микрофон" : "Включить микрофон") : "Unmute";
        string deafLabel = ru ? "Откл. звук" : "Deafen";
        string undeafLabel = ru ? "Вкл. звук" : "Undeafen";
        Action render = delegate {
            Identify(mic, "", (muted || deaf) ? unmuteLabel : muteLabel);
            if (headphones != null) Identify(headphones, "", deaf ? undeafLabel : deafLabel);
        };
        mic = AddAction(root, muted ? unmuteLabel : muteLabel, delegate {
            muted = !(muted || deaf);
            deaf = false;
            render();
        });
        if (fullscreen)
        {
            AddAction(root, ru ? "Больше настроек микрофона" : "More Microphone Options");
            AddAction(root, ru ? "Прекратить просмотр" : "Stop Watching");
            AddAction(root, ru ? "Выйти из полноэкранного режима" : "Exit Full Screen");
        }
        else
        {
            headphones = AddAction(root, deafLabel, delegate { deaf = !deaf; render(); });
            AddAction(root, ru ? "Настройки пользователя" : "User Settings");
            AddAction(root, ru ? "Отключиться" : "Disconnect");
        }
    }

    VoiceMock(bool muted, bool deaf, bool offline, bool late, string[] labels, string layout, string buttonClass)
    {
        if(buttonClass=="toggle") dictation=new DictationSwitch();
        else dictation = buttonClass == null ? new Button() : new ComposerButton(buttonClass);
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
        if (layout != null)
            AddInvokeLayout(root,layout.StartsWith("--fullscreen-"),layout.EndsWith("-ru"),muted);
        else
            AddPanel(root, muted, deaf, offline, late);
        AddComposer(root, labels);
    }

    void AddPanel(StackPanel root, bool muted, bool deaf, bool offline, bool late)
    {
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
    }

    void AddComposer(StackPanel root, string[] labels)
    {
        Identify(dictation, "dictation", labels[0]);
        root.Children.Add(Identify(new GroupBox { Content = dictation }, "composer", "Composer"));
        if(dictation is DictationSwitch) return;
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
            string buttonClass = null;
            string layout = Array.Find(args, arg => arg=="--fullscreen-ru" || arg=="--fullscreen-en" ||
                                                   arg=="--legacy-ru" || arg=="--legacy-en");
            foreach (var arg in args)
                if (arg.StartsWith("--seconds="))
                    seconds = Math.Min(115,Math.Max(1,Int32.Parse(arg.Substring(10))));
                else if (arg.StartsWith("--class=")) buttonClass = arg.Substring(8);
            using (new Timer(delegate { Environment.Exit(0); }, null, seconds*1000, Timeout.Infinite))
            {
                var app = new Application();
                return app.Run(new VoiceMock(Array.IndexOf(args,"--mute")>=0,
                    Array.IndexOf(args,"--deaf")>=0, Array.IndexOf(args,"--offline")>=0,
                    Array.IndexOf(args,"--late")>=0, Labels(args), layout, buttonClass));
            }
        }
        catch (Exception ex)
        {
            System.IO.File.WriteAllText(System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "mock-error.txt"), ex.ToString());
            return 2;
        }
    }
}
