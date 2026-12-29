namespace DragonBot
{
    using System;
    using System.IO;
    using System.Linq;
    using System.Text;
    using System.Diagnostics;
    using System.Media;
    using System.Threading;
    using System.Threading.Tasks;
    using System.Windows;
    using System.Windows.Controls;
    using System.Windows.Controls.Primitives;
    using System.Windows.Threading;

    internal sealed class Fixture : DesktopServices
    {
        public bool Disabled, Answer;
        public int Confirmations, Plays;
        public string LastMessage = "";
        public Action DuringPrompt;
        public readonly System.Collections.Generic.List<string> Links = new System.Collections.Generic.List<string>();
        public override bool Ask(Window owner,string message,string title)
        {
            Confirmations++;
            LastMessage = message;
            if (DuringPrompt != null) DuringPrompt();
            return Answer;
        }
        public override void OpenBrowser(string url) { Links.Add(url); }
        public override void Play(SoundPlayer player) { Plays++; }
        public override string UserSetting(string name) { return ""; }
        public override string StartupFolder { get { return Path.Combine(Directory.GetCurrentDirectory(),"links"); } }
        public override bool StartupDisabled(string name) { return Disabled; }
    }

    internal static class DesktopTests
    {
        [STAThread]
        public static int Main(string[] args)
        {
            Console.OutputEncoding = Panel.Utf8;
            try
            {
                string root = Directory.GetCurrentDirectory();
                if (!Path.GetFileName(root).StartsWith("qq-workers-",StringComparison.Ordinal) ||
                    root != Environment.GetEnvironmentVariable("LOCALAPPDATA") || args.Length != 1)
                    throw new InvalidOperationException("fixture only");
                var os = new Fixture();
                Directory.CreateDirectory(os.StartupFolder);
                using (var panel = Panel.FixturePanel(root,"AstraQQ",os)) panel.RunChecks(args[0]);
                Console.WriteLine("completed "+Panel.Assertions+" assertions");
                return 0;
            }
            catch (Exception e)
            {
                Console.Error.WriteLine(e.ToString());
                return 1;
            }
        }
    }

    internal sealed partial class Panel
    {
        internal static int Assertions;
        Fixture OS { get { return (Fixture)host; } }
        Obj menus;
        internal static Panel FixturePanel(string root,string folder,Fixture services)
        {
            string data = Directory.CreateDirectory(Path.Combine(root,folder)).FullName;
            var instance = new Panel(root,data,false,true,services);
            instance.menus = Obj.Parse(File.ReadAllText(Path.Combine(root,"menu.json")));
            return instance;
        }
        static void Check(bool condition,string reason)
        {
            if (!condition) throw new InvalidOperationException("Assertion failed: "+reason);
            Assertions++;
        }
        static void Reject<T>(Action action,string label) where T:Exception
        {
            try { action(); }
            catch (T) { Assertions++; return; }
            throw new InvalidOperationException("Expected rejection: "+label);
        }
        static void Click(ButtonBase button)
        {
            Check(button.IsEnabled,"button disabled "+button.Name);
            button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        }
        void Pump()
        {
            window.Dispatcher.Invoke(DispatcherPriority.Background,new Action(delegate {}));
        }
        static void Until(Func<bool> done,Action pump,string reason,int timeout = 13000)
        {
            var duration = Stopwatch.StartNew();
            do
            {
                pump();
                if (done()) { Assertions++; return; }
                Thread.Sleep(12);
            }
            while (duration.ElapsedMilliseconds < timeout);
            throw new TimeoutException(reason);
        }
        Obj ReadPacket()
        {
            var read = Active.Read;
            if (read == null || !read.Wait(4000) || read.Result == null) throw new TimeoutException("no packet");
            Active.Read = Active.Worker.StandardOutput.ReadLineAsync();
            return Obj.Parse(read.Result);
        }
        void Echo()
        {
            var entry = NewProfile("astra","Astra");
            entry.Merge(J("openaiKey","test-only","useEnv",false,"useDeepLocal",false));
            book.Add(entry);
            ActivateProfile("astra");
            Restart();
            Check(Connected && ReadPacket().O("profile").S("name") == "Astra","isolated bridge handshake");
            Active.Phase = "online";
            connected = hasReport = true;
            state = "online";
            stats = J("calls",0,"qqState","online","callMinutes",15,"voiceChoice","bailin","callSound","native",
                "callAvailable",true,"rvcReady",true,"rvcModel","m1234567890123456","rvcIndex","none","rvcIndexRate",0,
                "rvcPitch",-2,"asrModel","sensevoice","senseLanguage","zh","asrPauseMs",600,"sightIdle",6,"sightActive",2.5);
            Active.Report = stats;
            Active.Menu = J("type","callMenu","captionModels",menus.A("caption"),"ranges",menus.O("ranges"),
                "engines",J("asr",true,"models",J("irodori",true,"voxcpm",true,"breeze",false)),
                "rvc",J("models",new[] { J("id",stats.S("rvcModel"),"name","本机模型") }));
            SetCallChoices(Active.Menu);
            SetNativeMenu(menus.O("native"));
            SyncCallOptions();
            SetAvailable();
            View("Home");
        }
        internal void RunChecks(string mode)
        {
            Check(Thread.CurrentThread.GetApartmentState()==ApartmentState.STA,"WPF thread apartment");
            Check(!typeof(Panel).Assembly.GetReferencedAssemblies().Any(a => a.Name.EndsWith(".Automation")),"unexpected host");
            switch (mode)
            {
                case "layout": Echo(); CheckLayout(); break;
                case "preview": Echo(); CheckPreview(); break;
                case "workers": CheckWorkers(); break;
                case "models": Echo(); CheckModels(); break;
                case "profiles": CheckProfiles(); break;
                case "calls": Echo(); CheckCalls(); break;
                case "preferences": Echo(); CheckPreferences(); break;
                case "voices": Echo(); CheckVoices(); break;
                case "memory": Echo(); CheckMemory(); break;
                case "native": Echo(); CheckNative(); break;
                case "host": CheckHost(); break;
                default: throw new InvalidOperationException("unknown desktop test");
            }
        }
    }
}
