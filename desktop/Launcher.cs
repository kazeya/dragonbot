using System;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Windows;
using System.Windows.Threading;

[assembly: AssemblyTitle("DragonBot")]
[assembly: AssemblyDescription("DragonBot 桌面面板")]
[assembly: AssemblyProduct("DragonBot")]
[assembly: AssemblyVersion("2.2.0.0")]

namespace DragonBot
{
    internal static class Launcher
    {
        [STAThread]
        static int Main(string[] args)
        {
            bool check = args.Length == 1 && args[0] == "--check";
            bool background = args.Length == 1 && string.Equals(args[0],"--background",StringComparison.OrdinalIgnoreCase);
            if (args.Length > 0 && !check && !background) return 2;
            try
            {
                Environment.SetEnvironmentVariable("NODE_OPTIONS",null);
                Environment.SetEnvironmentVariable("NODE_PATH",null);
                string root = Path.GetFullPath(AppDomain.CurrentDomain.BaseDirectory);
                bool portable = !Directory.Exists(Path.Combine(root,"desktop")) &&
                    File.Exists(Path.Combine(root,"app","runtime","portable.json"));
                string app = portable ? Path.Combine(root,"app") : root;
                if (!File.Exists(Path.Combine(app,"desktop","panel.xaml")))
                    throw new FileNotFoundException("找不到桌面面板。请完整解压压缩包，保留 DragonBot.exe 和旁边的文件夹。");
                Directory.SetCurrentDirectory(app);

                // --check binds the actual XAML and handlers, without a profile,
                // mutex, tray, network connection or worker.
                if (check)
                {
                    using (var probe = new Panel(app,null,portable,true)) probe.Check();
                    return 0;
                }
                string data = portable ? Path.Combine(root,"用户数据") :
                    Path.Combine(Environment.GetEnvironmentVariable("LOCALAPPDATA") ??
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"AstraQQ");
                if (portable) PreparePortable(root,app,data);
                Directory.CreateDirectory(data);
                string suffix = portable ? "_" + Panel.Hash(Panel.Utf8.GetBytes(Path.GetFullPath(data).ToUpperInvariant())).ToUpperInvariant() : "";
                using (var open = new EventWaitHandle(false,EventResetMode.AutoReset,@"Local\AstraQQ_Open_v1"+suffix))
                using (var guard = new Mutex(false,@"Local\AstraQQ_Private_v1"+suffix))
                {
                    bool acquired;
                    try { acquired = guard.WaitOne(0); } catch (AbandonedMutexException) { acquired = true; }
                    if (!acquired) { if (!background) open.Set(); return 0; }
                    try
                    {
                        // Shared with the source updater. An open handle prevents a
                        // concurrent update even if either process exits abruptly.
                        using (var lease = DesktopLease(data))
                        using (var panel = new Panel(app,data,portable,background)) panel.Run(open);
                    }
                    finally { guard.ReleaseMutex(); }
                }
                return 0;
            }
            catch (Exception ex)
            {
                if (check)
                {
                    using (var error = new StreamWriter(Console.OpenStandardError(),Panel.Utf8))
                        error.WriteLine(ex.GetBaseException().Message);
                }
                else MessageBox.Show("无法启动 DragonBot。" + Environment.NewLine + ex.GetBaseException().Message,
                    "DragonBot",MessageBoxButton.OK,MessageBoxImage.Error);
                return 1;
            }
        }

        internal static FileStream DesktopLease(string data)
        {
            string path = Path.Combine(data,"desktop.lock");
            try
            {
                if (File.Exists(path) && (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
                    throw new InvalidDataException("锁文件异常。");
                return new FileStream(path,FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None);
            }
            catch (IOException) { throw new IOException("正在更新或程序已打开。请稍后再试。"); }
        }

        static void PreparePortable(string root, string app, string data)
        {
            var build = Obj.Parse(File.ReadAllText(Path.Combine(app,"runtime","portable.json")));
            if (build.I("format") != 1 || (build.S("edition") != "lite" && build.S("edition") != "full") ||
                build.O("required").Count == 0) throw new InvalidDataException("绿色版清单不完整，请检查下载的文件。");
            foreach (var part in build.O("required"))
            {
                var name = part.Key;
                if (!name.StartsWith("app/",StringComparison.Ordinal) || name.Contains(":") || name.Contains("\\") ||
                    name.Contains("..")) throw new InvalidDataException("组件路径无效。");
                var file = new FileInfo(Path.Combine(root,name));
                if (!file.Exists || file.Length != Convert.ToInt64(part.Value))
                    throw new InvalidDataException("未完整解压或文件已改变。请把原包解压到较短的新目录，保留原来的「用户数据」。\n"+name);
            }
            try
            {
                var folder = Directory.CreateDirectory(data);
                if ((folder.Attributes & FileAttributes.ReparsePoint) != 0) throw new IOException();
                using (new FileStream(Path.Combine(data,Path.GetRandomFileName()),FileMode.CreateNew,FileAccess.Write,FileShare.None,1,FileOptions.DeleteOnClose))
                {}
            }
            catch { throw new IOException("无法写入「用户数据」。请把 DragonBot 整个文件夹放到自己可写的磁盘目录。"); }
            Environment.SetEnvironmentVariable("PATH",Path.Combine(app,"runtime")+";"+Path.Combine(app,"local","bin")+";"+
                Environment.GetEnvironmentVariable("PATH"));
        }
    }
}
