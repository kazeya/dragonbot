namespace DragonBot
{
    using System;
    using System.Collections.Generic;
    using System.Diagnostics;
    using System.Globalization;
    using System.IO;
    using System.Linq;
    using System.Text;
    using System.Text.RegularExpressions;
    using System.Threading.Tasks;
    using System.Windows;
    using System.Windows.Controls;
    using System.Windows.Controls.Primitives;
    using System.Windows.Input;
    using System.Windows.Media;
    using System.Windows.Media.Imaging;
    using System.Windows.Threading;
    using Forms = System.Windows.Forms;

    internal sealed partial class Panel
    {
        void CheckHost()
        {
            Check();
            Check(LauncherPath() == Path.Combine(repo,"DragonBot.exe"),"relative executable");
            Check(window.Icon != null && window.Icon.Width > 0,"icon");
            uiHomeTab.ApplyTemplate();
            foreach (var name in new[] {"Highlight","Active"})
                Check(uiHomeTab.Template.FindName(name,uiHomeTab) != null,"tab template "+name);
            foreach (var size in new[] {new Size(1366,768),new Size(1024,600),new Size(640,480)})
            {
                Fit(size.Width,size.Height);
                Check(window.Width <= size.Width && window.Height <= size.Height,"work area");
                var surface = (FrameworkElement)window.Content;
                surface.Measure(new Size(window.Width,window.Height));
                surface.Arrange(new Rect(0,0,window.Width,window.Height));
                surface.UpdateLayout();
            }
            var ranges = menus.O("ranges");
            foreach (var pair in ranges)
            {
                string key = pair.Key;
                var range = ranges.O(key);
                var field = Control<TextBox>(char.ToUpperInvariant(key[0])+key.Substring(1));
                Check((string)field.Tag == key,"setting "+key);
                string hint = range.S("min")+"–"+range.S("max");
                System.Windows.Automation.AutomationProperties.SetHelpText(field,hint);
                field.ApplyTemplate();
                Check(field.Template.FindName("PART_ContentHost",field) != null,"number edit "+key);
                string unit = range.Or("unit",In(key,"callMinutes","inviteMinutes") ? "分钟" : "秒");
                Check(((TextBlock)field.Template.FindName("Unit",field)).Text == unit,"unit "+key);
                Check(((TextBlock)field.Template.FindName("Range",field)).Text == hint,"range "+key);
            }
            Check(uiNativePicker.Items.Count == 0 && uiNativeDesignPanel.Visibility == Visibility.Collapsed,"empty editor");
            Check(uiFallbackSky.Visibility == Visibility.Visible,"missing banner");
            uiArt.Source = window.Icon;
            Pump();
            Check(uiFallbackSky.Visibility == Visibility.Collapsed,"local banner");
            string sdk = Directory.CreateDirectory(Path.Combine(dir,@"components\webview2\1.0.4443.33")).FullName;
            string dll = Path.Combine(sdk,"Microsoft.Web.WebView2.Core.dll");
            Reject<FileNotFoundException>(LoadPreviewSdk,"missing SDK");
            File.WriteAllText(dll,"abc",Utf8);
            Check(FileHash(dll) == "ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad","digest");
            Reject<InvalidDataException>(LoadPreviewSdk,"changed SDK");
            Check(previewSdk == null,"unverified runtime");
            string folder = OS.StartupFolder, launch = LauncherPath();
            ReadAutoStart();
            Check(uiStartup.IsEnabled && !On(uiStartup),"clean startup");
            uiStartup.IsChecked = true;
            Click(uiStartup);
            var link = StartupItem(folder,launch);
            Check(On(uiStartup) && link.S("target") == launch && link.S("args") == "--background","own startup "+uiFooterText.Text);
            OS.Disabled = true;
            ReadAutoStart();
            Check(!On(uiStartup) && !uiStartup.IsEnabled,"Windows disabled startup");
            OS.Disabled = false;
            ReadAutoStart();
            uiStartup.IsChecked = false;
            Click(uiStartup);
            Check(!File.Exists(link.S("path")) && !On(uiStartup),"remove own startup");
            string legacy = Path.Combine(folder,"Astra QQ.lnk");
            NewShortcut(legacy,launch);
            ShellLink.Write(legacy,Path.Combine(launchRoot,"启动 DragonBot.cmd"),"",iconPath,"旧链接");
            ReadAutoStart();
            Check(uiStartup.IsEnabled && On(uiStartup),"previous shortcut");
            NewShortcut(link.S("path"),launch,true);
            ReadAutoStart();
            Check(!uiStartup.IsEnabled && File.Exists(legacy),"duplicate shortcut conflict");
            ShellLink.Write(legacy,iconPath,"",iconPath,"其他程序");
            File.Delete(link.S("path"));
            ChangeAutoStart();
            Check(!uiStartup.IsEnabled && ShortcutAt(legacy).S("target") == iconPath,"unrelated target preserved");
            Check(NewProfile("astra","Astra").B("useEnv") && NewProfile("astra","Astra").B("useDeepLocal"),"ordinary defaults");
            using (var moved = new Panel(repo,dir,true,true,OS))
            {
                var p = moved.NewProfile("astra","Astra");
                Check(!p.B("useEnv") && !p.B("useDeepLocal") && moved.Runtime() == "","portable credential and runtime defaults");
                string runtime = Path.Combine(Directory.CreateDirectory(Path.Combine(repo,"runtime")).FullName,"node.exe");
                File.WriteAllText(runtime,"placeholder");
                Check(moved.Runtime() == runtime,"bundled Node");
            }
            window.ShowInTaskbar = false;
            window.WindowStartupLocation = WindowStartupLocation.Manual;
            window.Top = window.Left = -20000;
            window.Opacity = 0;
            trayMenu.MenuItems[2].PerformClick();
            Pump();
            Check(window.IsVisible,"open");
            preview = new Portrait { Phase = "static" };
            Click(uiMinimize);
            Pump();
            Check(window.IsVisible && window.WindowState == WindowState.Minimized && !allowAutoOpen && preview == null,"minimize");
            trayMenu.MenuItems[2].PerformClick();
            Pump();
            Check(window.IsVisible && window.WindowState == WindowState.Normal,"restore");
            Click(uiClose);
            Check(!window.IsVisible && !quitting && frame.Continue,"hide");
            ShowPanel();
            window.Close();
            Check(!window.IsVisible && !quitting && frame.Continue,"system close");
            RequestQuit();
            ShowPanel();
            Check(!window.IsVisible && quitting && !frame.Continue,"quit");
        }
    }
}
