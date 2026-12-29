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

namespace DragonBot
{
    internal sealed partial class Panel
    {
        const string StartupLink = "DragonBot.lnk";
        static bool SamePath(string left, string right) { return string.Equals(left,right,StringComparison.OrdinalIgnoreCase); }
        static bool IsReparsePoint(string path)
        {
            return (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0;
        }
        string LauncherPath()
        {
            var path = Path.Combine(launchRoot,"DragonBot.exe");
            if (!File.Exists(path) || IsReparsePoint(path)) throw new FileNotFoundException();
            return path;
        }
        static Obj ShortcutAt(string path)
        {
            if (!File.Exists(path)) return null;
            if (IsReparsePoint(path)) throw new InvalidDataException();
            string target, args;
            ShellLink.Read(path,out target,out args);
            return J("target",target,"args",args,"path",path);
        }
        void NewShortcut(string path, string launch, bool startHidden = false)
        {
            if (!SamePath(launch,LauncherPath()) || !SamePath(Path.GetExtension(path),".lnk") || File.Exists(path)) throw new InvalidDataException();
            string temp = Path.Combine(Path.GetDirectoryName(path),".dragonbot-"+NewId()+".lnk");
            string args = startHidden ? "--background" : "";
            try
            {
                ShellLink.Write(temp,launch,args,iconPath,startHidden ? "登录 Windows 后在系统托盘运行 DragonBot" : "打开 DragonBot");
                var saved = ShortcutAt(temp);
                if (saved == null || !SamePath(saved.S("target"),launch) || saved.S("args") != args) throw new InvalidDataException();
                File.Move(temp,path);
            }
            finally
            {
                if (File.Exists(temp)) File.Delete(temp);
            }
        }
        static Obj StartupItem(string folder, string launch)
        {
            if (!File.Exists(launch) || !Directory.Exists(folder)) throw new FileNotFoundException();
            Obj found = null;
            foreach (var name in new[] { StartupLink,"Astra QQ.lnk" })
            {
                var item = ShortcutAt(Path.Combine(folder,name));
                if (item == null) continue;
                string previous = Path.Combine(Path.GetDirectoryName(launch),"启动 DragonBot.cmd");
                if (found != null || (!SamePath(item.S("target"),launch) && !SamePath(item.S("target"),previous)) ||
                    !In(item.S("args"),"","--background")) throw new InvalidDataException();
                found = item;
            }
            return found;
        }
        void ReadAutoStart()
        {
            uiStartup.IsEnabled = false;
            if (probe) return;
            try
            {
                var item = StartupItem(host.StartupFolder,LauncherPath());
                if (host.StartupDisabled(item == null ? StartupLink : Path.GetFileName(item.S("path"))))
                {
                    uiStartup.IsChecked = false;
                    uiStartupHint.Text = "已被系统禁用，可在任务管理器的启动应用中启用";
                    return;
                }
                uiStartupHint.Text = "登录当前 Windows 账户后在托盘运行";
                uiStartup.IsChecked = item != null;
                uiStartup.IsEnabled = true;
            }
            catch (Exception ex)
            {
                uiStartup.IsChecked = false;
                uiStartupHint.Text = ex is InvalidDataException ? "启动快捷方式有冲突，未改动" : "未找到 DragonBot.exe 或无法读取启动文件夹";
            }
        }
        void ChangeAutoStart()
        {
            bool wanted = On(uiStartup);
            ReadAutoStart();
            if (!uiStartup.IsEnabled || wanted == On(uiStartup)) return;
            try
            {
                string launch = LauncherPath(), folder = host.StartupFolder;
                var item = StartupItem(folder,launch);
                if (wanted)
                {
                    if (item != null) throw new InvalidDataException();
                    NewShortcut(Path.Combine(folder,StartupLink),launch,true);
                }
                else
                {
                    if (item == null) throw new FileNotFoundException();
                    File.Delete(item.S("path"));
                }
                ReadAutoStart();
                if (!uiStartup.IsEnabled || On(uiStartup) != wanted) throw new IOException();
                Feedback("启动设置已保存");
            }
            catch { ReadAutoStart(); Feedback("无法更新启动设置，请检查启动文件夹。",true); }
        }
    }
}
