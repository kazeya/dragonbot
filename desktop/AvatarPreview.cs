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
using System.Reflection;

namespace DragonBot
{
    internal sealed partial class Panel
    {
        // Load the optional WPF control only for the call page. Machines without the
        // component can still open and use all non-preview pages.
        sealed class Portrait
        {
            public string Mark, Phase, Url = "";
            public DateTime Next, Until;
            public CompanionHelper Helper;
            public dynamic View;
            public Task Ready;
            public void CloseHelper()
            {
                if (Helper != null) Helper.Dispose();
                Helper = null;
            }
        }
        Portrait preview;
        Assembly previewSdk;
        void LoadPreviewSdk()
        {
            if (previewSdk != null) return;
            if (!Environment.Is64BitProcess) throw new FileNotFoundException();
            string path = Path.Combine(portable ? localRoot : dir,@"components\webview2\1.0.4443.33");
            var hashes = new Dictionary<string,string> {
                { "Microsoft.Web.WebView2.Core.dll","93698A7F03AD4EB61E011223BB705E3C1A2A8B8D0585208B0DB3FB09C6367816" },
                { "Microsoft.Web.WebView2.Wpf.dll","9A33CB7ACDB47E2A507807E975BB19390C82731DA231E66328856933297128D8" },
                { "WebView2Loader.dll","DD047A017443D2464760E48A135908E95A87D4B2A08E12E2B60CE54D94596044" }
            };
            foreach (var pair in hashes)
                if (!string.Equals(FileHash(Path.Combine(path,pair.Key)),pair.Value,StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException();
            var core = Assembly.LoadFrom(Path.Combine(path,"Microsoft.Web.WebView2.Core.dll"));
            var wpf = Assembly.LoadFrom(Path.Combine(path,"Microsoft.Web.WebView2.Wpf.dll"));
            core.GetType("Microsoft.Web.WebView2.Core.CoreWebView2Environment",true)
                .GetMethod("SetLoaderDllFolderPath").Invoke(null,new object[] {path});
            previewSdk = wpf;
        }
        void StopPreview()
        {
            var current = preview;
            if (current == null) return;
            preview = null;
            uiCenterStage.Opacity = 0;
            uiStageLight.Fill = ColorBrush("#9187C7");
            uiStageEngine.Text = "Live2D";
            uiCenterStage.Children.Clear();
            if (uiLiveQr.Visibility != Visibility.Visible) Show(uiLivePicture,true);
            if (current.View != null) try { current.View.Dispose(); } catch {}
            current.CloseHelper();
            if (!quitting) WriteState(state);
        }
        void StagePlaceholder(string mark, string message)
        {
            StopPreview();
            preview = new Portrait { Mark = mark, Phase = "static", Next = Now.AddSeconds(1) };
            uiStageEngine.Text = "形象";
            uiLiveArtHint.Text = message;
            WriteState(state);
        }
        void StartPreview(string mark, Obj entry)
        {
            StopPreview();
            if (entry.S("avatar") == "off") { StagePlaceholder(mark,"这位伙伴已关闭 Live2D"); return; }
            uiLiveArtHint.Text = "正在加载形象…";
            var current = preview = new Portrait { Mark = mark, Phase = "starting", Until = Now.AddSeconds(40) };
            try
            {
                LoadPreviewSdk();
                current.Helper = StartHelper(J("action","preview","avatar",entry.S("avatar")));
                dynamic view = current.View = Activator.CreateInstance(previewSdk.GetType("Microsoft.Web.WebView2.Wpf.WebView2CompositionControl",true));
                dynamic props = Activator.CreateInstance(previewSdk.GetType("Microsoft.Web.WebView2.Wpf.CoreWebView2CreationProperties",true));
                props.UserDataFolder = Path.Combine(dir,"preview-cache");
                props.IsInPrivateModeEnabled = true;
                props.AreBrowserExtensionsEnabled = false;
                props.AdditionalBrowserArguments = "--disable-background-networking --no-first-run --no-default-browser-check";
                view.CreationProperties = props;
                view.DefaultBackgroundColor = System.Drawing.Color.Transparent;
                view.Focusable = false;
                view.AllowExternalDrop = false;
                uiCenterStage.Children.Add((UIElement)view);
                current.Ready = view.EnsureCoreWebView2Async(null);
            }
            catch (FileNotFoundException) { StagePlaceholder(mark,"未安装本机预览组件"); }
            catch (DirectoryNotFoundException) { StagePlaceholder(mark,"未安装本机预览组件"); }
            catch (InvalidDataException) { StagePlaceholder(mark,"预览组件校验失败，请重新安装"); }
            catch { StagePlaceholder(mark,"暂时无法显示动态形象"); }
        }
        void OnPreviewEvent(object core, string name, string method)
        {
            var ev = core.GetType().GetEvent(name);
            var handler = GetType().GetMethod(method,BindingFlags.Instance|BindingFlags.NonPublic);
            ev.AddEventHandler(core,Delegate.CreateDelegate(ev.EventHandlerType,this,handler));
        }
        void DenyPermission(object sender, EventArgs e)
        {
            var stateProperty = e.GetType().GetProperty("State");
            stateProperty.SetValue(e,Enum.Parse(stateProperty.PropertyType,"Deny"),null);
        }
        void DenyPopup(object sender, EventArgs e) { ((dynamic)e).Handled = true; }
        void DenyDownload(object sender, EventArgs e) { ((dynamic)e).Cancel = true; }
        void GuardNavigation(object sender, EventArgs e)
        {
            if (preview == null || sender != (object)preview.View.CoreWebView2 || preview.Url == "" || (string)((dynamic)e).Uri != preview.Url)
                ((dynamic)e).Cancel = true;
        }
        void UpdatePreview()
        {
            if (!window.IsVisible || window.WindowState == WindowState.Minimized || tab != "Live" || quitting || LiveBusy)
            {
                StopPreview();
                return;
            }
            var p = preview;
            if (p != null && Now < p.Next) return;
            var entry = Entry();
            if (entry == null) { StopPreview(); return; }
            string catalog = Path.Combine(localRoot,@"avatar\characters\characters.json");
            string mark = activeId+"/"+entry.S("avatar")+"/"+File.GetLastWriteTimeUtc(catalog).Ticks;
            if (p == null || p.Mark != mark) { StartPreview(mark,entry); return; }
            if (In(p.Phase,"static","ready")) { p.Next = Now.AddSeconds(1); return; }
            try
            {
                if (Now >= p.Until) throw new TimeoutException();
                if (p.Phase == "starting")
                {
                    if (!p.Helper.Read.IsCompleted) return;
                    var result = Obj.Parse(p.Helper.Read.Result);
                    if (result.S("error") == "missing")
                    {
                        StagePlaceholder(mark,entry.S("avatar") == "whale" ? "在「安装环境」选 11 安装蓝鲸女仆" : "在「形象设置」中添加模型");
                        return;
                    }
                    if (!ValidStudioUrl(result.S("url"))) throw new InvalidDataException();
                    if (!p.Ready.IsCompleted) return;
                    p.Ready.GetAwaiter().GetResult();
                    dynamic core = p.View.CoreWebView2;
                    core.Settings.AreDevToolsEnabled = false;
                    core.Settings.AreDefaultContextMenusEnabled = false;
                    core.Settings.AreHostObjectsAllowed = false;
                    core.Settings.IsWebMessageEnabled = true;
                    core.Settings.IsZoomControlEnabled = false;
                    core.Settings.IsStatusBarEnabled = false;
                    core.IsMuted = true;
                    OnPreviewEvent((object)core,"PermissionRequested","DenyPermission");
                    OnPreviewEvent((object)core,"NewWindowRequested","DenyPopup");
                    OnPreviewEvent((object)core,"DownloadStarting","DenyDownload");
                    OnPreviewEvent((object)core,"NavigationStarting","GuardNavigation");
                    p.Url = result.S("url");
                    p.Phase = "loading";
                    core.Navigate(p.Url);
                    return;
                }
                string title = p.View.CoreWebView2.DocumentTitle;
                if (title == "failed") throw new InvalidOperationException();
                if (In(title,"LangCore","Cubism"))
                {
                    p.CloseHelper();
                    p.Url = "";
                    p.Phase = "ready";
                    Show(uiLivePicture,false);
                    uiCenterStage.Opacity = 1;
                    uiStageEngine.Text = title;
                    uiStageLight.Fill = ColorBrush("#319F88");
                    WriteState(state);
                }
            }
            catch { StagePlaceholder(mark,"预览未加载，可在形象设置中检查"); }
        }
    }
}
