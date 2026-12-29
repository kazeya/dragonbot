using System;
using System.Diagnostics;
using System.Media;
using System.Windows;

namespace DragonBot
{
    // Keep OS side effects separate from view state and the worker protocol.
    internal class DesktopServices
    {
        public virtual bool Ask(Window owner,string message,string title)
        {
            return MessageBox.Show(owner,message,title,MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)
                == MessageBoxResult.Yes;
        }
        public virtual void OpenBrowser(string url)
        {
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true, WindowStyle = ProcessWindowStyle.Normal });
        }
        public virtual void Play(SoundPlayer sample) { sample.Play(); }
        public virtual string UserSetting(string name)
        {
            return Environment.GetEnvironmentVariable(name,EnvironmentVariableTarget.User) ?? "";
        }
        public virtual string StartupFolder { get { return Environment.GetFolderPath(Environment.SpecialFolder.Startup); } }
        public virtual bool StartupDisabled(string name)
        {
            foreach (var hive in new[] {"HKEY_CURRENT_USER","HKEY_LOCAL_MACHINE"})
            {
                var reg = hive+@"\Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\StartupFolder";
                var bytes = Microsoft.Win32.Registry.GetValue(reg,name,null) as byte[];
                if (bytes != null && bytes.Length > 0 && (bytes[0] == 3 || bytes[0] == 7)) return true;
            }
            return false;
        }
    }
}
