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
        // One-shot model/portrait helpers communicate through redirected pipes only.
        sealed class CompanionHelper : IDisposable
        {
            public Process Child;
            public Task<string> Read;
            public DateTime Until;
            public void Dispose() { CloseChild(Child,80); Child = null; }
        }
        CompanionHelper StartHelper(Obj request)
        {
            string exe = Runtime();
            if (exe == "") throw new FileNotFoundException();
            var child = StartNode(NodeInfo(exe,"companion-tools.mjs"));
            try
            {
                var job = new CompanionHelper { Child = child, Read = child.StandardOutput.ReadLineAsync(), Until = Now.AddSeconds(16) };
                WriteLine(child,request);
                if (request.S("action") != "preview") child.StandardInput.Close();
                return job;
            }
            catch { CloseChild(child,0); throw; }
        }
        Obj LocalCheck(Obj request)
        {
            using (var job = StartHelper(request))
            {
                if (!job.Read.Wait(4500) || string.IsNullOrEmpty(job.Read.Result)) throw new InvalidDataException();
                return Obj.Parse(job.Read.Result);
            }
        }
    }
}
