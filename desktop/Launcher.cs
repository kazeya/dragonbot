// The Windows GUI runs on this process's STA. The panel still owns its
// dispatcher, single-instance guard, notification icon and worker lifetimes.
using System;
using System.IO;
using System.Management.Automation;
using System.Management.Automation.Runspaces;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;

[assembly: AssemblyTitle("DragonBot")]
[assembly: AssemblyDescription("DragonBot 桌面面板")]
[assembly: AssemblyProduct("DragonBot")]
[assembly: AssemblyVersion("2.2.0.0")]

internal static class Launcher
{
    [STAThread]
    private static int Main(string[] args)
    {
        bool check = args.Length == 1 && args[0] == "--check";
        bool background = args.Length == 1 &&
            String.Equals(args[0], "--background", StringComparison.OrdinalIgnoreCase);
        if (args.Length != 0 && !background && !check) return 2;

        try
        {
            string root = AppDomain.CurrentDomain.BaseDirectory;
            string app = Path.Combine(root, "app");
            bool portable = !Directory.Exists(Path.Combine(root, "desktop")) &&
                File.Exists(Path.Combine(app, "runtime", "portable.json"));
            if (!portable) app = root;
            string desktop = Path.Combine(app, "desktop");
            string entry = Path.Combine(desktop, portable ? "portable.ps1" : "panel.ps1");
            if (!File.Exists(entry) || !File.Exists(Path.Combine(desktop, "panel.ps1")) ||
                !File.Exists(Path.Combine(desktop, "panel.xaml")))
                throw new FileNotFoundException("找不到桌面面板。请完整解压压缩包，保留 DragonBot.exe 和旁边的文件夹。");

            Directory.SetCurrentDirectory(app);
            Environment.SetEnvironmentVariable("NODE_OPTIONS", null);
            Environment.SetEnvironmentVariable("NODE_PATH", null);
            Environment.SetEnvironmentVariable("ASTRA_QQ_DIR", desktop);
            Environment.SetEnvironmentVariable("ASTRA_QQ_BACKGROUND", background ? "yes" : null);
            RunPanel(entry, check);
            return 0;
        }
        catch (Exception ex)
        {
            if (check) Console.Error.WriteLine(ex.GetBaseException().Message);
            else MessageBox.Show("无法启动 DragonBot。" + Environment.NewLine +
                ex.GetBaseException().Message, "DragonBot", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return 1;
        }
    }

    private static void RunPanel(string entry, bool check)
    {
        // No shell command line, user profile or PowerShell child process.
        // UseCurrentThread keeps WPF callbacks on the same STA as the script.
        using (Runspace session = RunspaceFactory.CreateRunspace())
        {
            session.ApartmentState = ApartmentState.STA;
            session.ThreadOptions = PSThreadOptions.UseCurrentThread;
            session.Open();
            using (PowerShell panel = PowerShell.Create())
            {
                panel.Runspace = session;
                string code = File.ReadAllText(entry);
                if (check)
                {
                    // Read-only smoke check. Do not open a profile, run a worker
                    // or signal another instance on the same Windows desktop.
                    ScriptBlock.Create(code);
                    panel.AddScript(@"$ErrorActionPreference = 'Stop'
                        Add-Type -AssemblyName PresentationFramework
                        $root = $env:ASTRA_QQ_DIR
                        [void][scriptblock]::Create([IO.File]::ReadAllText((Join-Path $root 'panel.ps1')))
                        $w = [Windows.Markup.XamlReader]::Parse([IO.File]::ReadAllText((Join-Path $root 'panel.xaml')))
                        $w.Close()");
                }
                else panel.AddScript(code);
                panel.Invoke();
                // The panel handles recoverable errors (e.g. a missing optional
                // environment variable) itself. Terminating errors throw above.
                if (check && panel.Streams.Error.Count > 0)
                    throw new InvalidOperationException(panel.Streams.Error[0].ToString());
            }
        }
    }
}
