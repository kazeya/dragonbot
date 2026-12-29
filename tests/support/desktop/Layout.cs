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
        void ShowTestWindow()
        {
            window.ShowInTaskbar = false;
            window.ShowActivated = false;
            window.WindowStartupLocation = WindowStartupLocation.Manual;
            window.Top = window.Left = -20000;
            Fit(1366,768);
            window.Show();
            Pump();
        }
        void RenderPage(string page,string name)
        {
            Pump();
            window.UpdateLayout();
            var visible = Pages.Where(k => Control<FrameworkElement>(k+"View").Visibility == Visibility.Visible).ToArray();
            Check(visible.Length == 1 && visible[0] == page,"exactly one visible page "+page);
            Check(Control<FrameworkElement>(page+"View").ActualHeight > 0,"layout height "+page);
            var surface = (FrameworkElement)window.Content;
            var bitmap = new RenderTargetBitmap((int)Math.Ceiling(surface.ActualWidth),(int)Math.Ceiling(surface.ActualHeight),96,96,PixelFormats.Pbgra32);
            bitmap.Render(surface);
            var png = new PngBitmapEncoder();
            png.Frames.Add(BitmapFrame.Create(bitmap));
            using (var file = File.Create(Path.Combine(repo,name+".png"))) png.Save(file);
        }
        void CheckLayout()
        {
            ShowTestWindow();
            var report = stats.Clone();
            report.Merge(J("type","online","calls",5,"turns",8,"notes",6,"webMode","auto","proactive",true,"contextWindow",272000,
                "contextTrigger",223040,"callSound","native","cameraMode","invite","autoRecord","off","voiceChoice","bailin",
                "inviteMinutes",5,"captionModel","auto","topicQuiet",6,"topicInterval",30,"topicCooldown",40,"biliEnabled",true,
                "pushed",1,"pushLimit",5,"searchEngine","Exa","browsed",2,"browseLimit",5,"handled",4,"bubbles",7,
                "tokens",8423,"searches",2,"webCalls",2,"exaCalls",2,"lastInput",1130,"lastCached",920,"lastWritten",210,
                "estimatedHistory",16300,"contextChars",10624,"compressions",1,"summaryTurns",12,"retrieval","关键词","hits",2));
            WorkerEvent(Active,report);
            ReceiveBili(J("phase","idle"));
            ReceivePhone(J("result","ready","mode","quick","port",5400));
            LiveView("idle");
            foreach (var page in new[] {"Home","Usage","Settings","Live","LiveOptions","Bili","Help","Memory","Companions"})
            {
                View(page);
                RenderPage(page,page);
            }
            uiCompanionApi.IsChecked = true;
            RenderPage("Companions","Providers");
            View("Home");
            ReceiveState(J("type","noKey"));
            View("Home");
            RenderPage("Connect","Connect");
        }
        void CheckPreview()
        {
            ShowTestWindow();
            View("Live");
            LoadPreviewSdk();
            foreach (var id in new[] {"silver","whale"})
            {
                Entry()["avatar"] = id;
                // Use the production timer inside a dispatcher frame. WebView2
                // cannot be initialized before a UI synchronization context exists.
                var loop = new DispatcherFrame();
                DateTime limit = Now.AddSeconds(42);
                EventHandler watch = (sender,e) =>
                {
                    if (Now >= limit || (preview != null && In(preview.Phase,"ready","static"))) loop.Continue = false;
                };
                timer.Tick += watch;
                timer.Start();
                try { Dispatcher.PushFrame(loop); }
                finally { timer.Stop(); timer.Tick -= watch; }
                Check(preview != null,"preview started "+id);
                Check(preview.Phase == "ready" && preview.Helper == null && uiCenterStage.Opacity == 1 &&
                    uiLivePicture.Visibility == Visibility.Collapsed && In(uiStageEngine.Text,"LangCore","Cubism"),id+" preview "+uiLiveArtHint.Text);
                Check(preview.View.CoreWebView2.IsMuted && !preview.View.CoreWebView2.Settings.AreHostObjectsAllowed,"preview permissions");
                StopPreview();
                Check(uiCenterStage.Children.Count == 0 && preview == null,"dispose preview");
            }
            Entry()["avatar"] = "off";
            UpdatePreview();
            Check(preview.Phase == "static" && preview.View == null,"explicitly disabled preview");
            View("Home");
            Check(preview == null && OS.Links.Count == 0,"no external navigation");
            NoCommands();
        }
    }
}
