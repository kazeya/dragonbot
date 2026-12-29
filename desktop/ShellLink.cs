using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;

namespace DragonBot
{
    // Read link metadata without resolving, tracking or launching its target.
    // The method order is the Windows SDK's IShellLinkW vtable.
    [ComImport, Guid("000214F9-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IShellLinkW
    {
        void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder path, int size, IntPtr findData, uint flags);
        void GetIDList(out IntPtr id);
        void SetIDList(IntPtr id);
        void GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder text, int size);
        void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string text);
        void GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder path, int size);
        void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string path);
        void GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder text, int size);
        void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string text);
        void GetHotkey(out short key);
        void SetHotkey(short key);
        void GetShowCmd(out int command);
        void SetShowCmd(int command);
        void GetIconLocation([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder path, int size, out int index);
        void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string path, int index);
        void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string path, uint reserved);
        void Resolve(IntPtr owner, uint flags);
        void SetPath([MarshalAs(UnmanagedType.LPWStr)] string path);
    }

    internal static class ShellLink
    {
        static IShellLinkW Create()
        {
            return (IShellLinkW)Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("00021401-0000-0000-C000-000000000046"),true));
        }
        public static void Read(string path, out string target, out string args)
        {
            var link = Create();
            try
            {
                ((IPersistFile)link).Load(path,0);
                var text = new StringBuilder(32768);
                link.GetPath(text,text.Capacity,IntPtr.Zero,0);
                target = text.ToString();
                text.Clear();
                link.GetArguments(text,text.Capacity);
                args = text.ToString();
            }
            finally { Marshal.ReleaseComObject(link); }
        }
        public static void Write(string path,string target,string args,string icon,string description)
        {
            var link = Create();
            try
            {
                link.SetPath(target);
                link.SetWorkingDirectory(Path.GetDirectoryName(target));
                link.SetArguments(args);
                link.SetIconLocation(icon,0);
                link.SetDescription(description);
                link.SetShowCmd(1);
                ((IPersistFile)link).Save(path,true);
            }
            finally { Marshal.ReleaseComObject(link); }
        }
    }
}
