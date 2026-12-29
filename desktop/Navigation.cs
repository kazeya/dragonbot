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
        static readonly string[] Pages = { "Home","Memory","Usage","Settings","Live","LiveOptions","Bili","Help","Connect","Companions" };
        static readonly string[] Tabs = { "Home","Memory","Usage","Settings","Live","Bili" };

        void FitWorkArea()
        {
            Rect area = SystemParameters.WorkArea;
            Fit(area.Width,area.Height);
        }

        void Fit(double width, double height)
        {
            double scale = Math.Min(1,Math.Max(0.4,(width-16)/752));
            window.Width = Math.Round(752*scale);
            window.Height = Math.Min(Math.Round(716*scale),Math.Max(310,height-24));
            uiCanvasRoot.LayoutTransform = new ScaleTransform(scale,scale);
            double units = window.Height / scale;
            double hero = Math.Min(238,Math.Max(140,Math.Floor(units-478)));
            if (In(state,"qr","refresh")) hero = Math.Min(165,hero);
            bool dense = In(tab,"Live","LiveOptions","Settings","Memory","Companions");
            if (dense) hero = Math.Min(140,hero);
            if (tab == "Companions") uiCompanionsView.Height = Math.Max(236,Math.Min(432,Math.Floor(units-hero-138)));
            if (tab == "Memory")
            {
                uiMemoryView.Height = Math.Max(344,Math.Min(428,Math.Floor(units-hero-138)));
                uiMemoryReplyBox.Height = Math.Floor((uiMemoryView.Height-246)/2);
            }
            uiHeroRow.Height = new GridLength(hero);
            chrome.CaptionHeight = hero*scale;
            bool compact = units < 620;
            uiMetricsRow.Height = compact ? 76 : 90;
            foreach (var row in new[] {uiQuickRow1,uiQuickRow2,uiQuickRow3}) row.MinHeight = compact ? 62 : 69;
            uiViewPadding.Margin = dense ? new Thickness(24,10,24,10) :
                compact ? new Thickness(22,12,22,12) : new Thickness(24,18,24,18);
            Show(uiMeta,hero >= 183);
            uiWordmark.MaxWidth = hero >= 208 && uiArt.Source != null ? 148 : 235;
            uiWordmark.FontSize = hero < 184 ? 35 : 46;
            uiCapBase.Background = hero < 234 ? ColorBrush("#E8F8F7FB") : Brushes.Transparent;
            uiArt.Height = hero;
            uiArt.Width = hero * (1179.0/491);
            uiIntro.Margin = hero < 184 ? new Thickness(25,36,0,0) : new Thickness(26,21,0,0);
            uiGreeting.MaxWidth = uiArt.Source == null ? 365 : Math.Max(202,700-uiArt.Width*0.88);
        }

        bool navigating;
        void SyncTabs()
        {
            navigating = true;
            try
            {
                foreach (var key in Tabs)
                    Control<RadioButton>(key+"Tab").IsChecked = key == tab || (key == "Live" && tab == "LiveOptions");
            }
            finally { navigating = false; }
        }
        void View(string name, bool reset = true)
        {
            if (importPanel != null && name != tab && !CloseImport()) { SyncTabs(); return; }
            if (name == "Memory" && !connected) name = "Home";
            bool changed = name != tab;
            if (tab == "Companions" && changed)
            {
                if (!ConfirmProfileDiscard()) { SyncTabs(); return; }
                ClearProfileEditor();
            }
            if (tab == "Memory" && changed)
            {
                if (!ConfirmMemoryDiscard()) { SyncTabs(); return; }
                ClearMemory();
                WriteState(state);
            }
            if (name == "Help" && changed) back = tab;
            if (changed && (sample != null || audition != null)) StopSample();
            tab = name;
            if (name != "Live") StopPreview();
            if (changed) FitWorkArea();
            SyncTabs();
            uiHelp.Foreground = ColorBrush(name == "Help" ? "#6756BC" : "#536584");
            string page = In(name,"Home","Usage") && !connected ? "Connect" : name;
            foreach (var key in Pages) Show(Control<UIElement>(key+"View"),key == page);
            uiCallSettingsBar.Visibility = uiLiveOptionsView.Visibility;
            Show(uiNotice,name != "Companions" && (ErrorState(state) || (state == "answered" && stats.B("temporary")) ||
                (page != "Connect" && !connected && name != "Help")));
            if (reset) uiViewport.ScrollToTop();
            if (name == "Companions" && changed) OpenProfile(activeId);
            if (name == "Memory" && changed) { ClearFeedback(); OpenMemory("notes"); }
            if (name == "Settings" && reset) ReadAutoStart();
        }
        void CallSection(FrameworkElement section)
        {
            if (tab != "LiveOptions") View("LiveOptions",false);
            uiViewport.UpdateLayout();
            uiViewport.ScrollToVerticalOffset(section.TranslatePoint(new Point(0,0),uiViewPadding).Y);
        }

        void OpenDocument(string file)
        {
            if (!In(file,"人格设定.md","语音人格.md","使用说明.md")) return;
            try
            {
                string path;
                if (file == "使用说明.md") path = Path.Combine(repo,"docs",file);
                else
                {
                    var folder = Directory.CreateDirectory(Path.Combine(localRoot,"prompts"));
                    path = Path.Combine(folder.FullName,file);
                    if (!File.Exists(path)) File.Copy(Path.Combine(repo,"prompts",file),path,false);
                }
                if (!File.Exists(path)) throw new FileNotFoundException();
                Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory,"notepad.exe"),"\""+path+"\"")
                    { UseShellExecute = false });
            }
            catch { Feedback("未找到文件或无法打开记事本。",true); }
        }

        void WireNavigation()
        {
            foreach (string name in Tabs)
            {
                string destination = name;
                Control<RadioButton>(name+"Tab").Checked += delegate
                {
                    if (!navigating && tab != destination && !(destination == "Live" && tab == "LiveOptions")) View(destination);
                };
            }
            uiLiveTab.Click += delegate { if (tab == "LiveOptions") View("Live"); };
            uiOpenCallSettings.Click += delegate { View("LiveOptions"); };
            uiBackToCall.Click += delegate { View("Live"); };
            uiJumpToRvc.Click += delegate { CallSection(uiRvcSection); };
            uiHelp.Click += delegate { View(tab == "Help" ? back : "Help"); };
            uiBack.Click += delegate { View(back); };
            uiGoLinks.Click += delegate
            {
                View("Usage"); uiViewport.UpdateLayout(); uiSourceCard.BringIntoView(); uiViewport.ScrollToBottom();
            };
            uiClose.Click += delegate { HidePanel(); };
            uiMinimize.Click += delegate { window.WindowState = WindowState.Minimized; };
            uiHide.Click += delegate { HidePanel(); };
            window.KeyDown += (sender,e) =>
            {
                if (e.Key != Key.Escape) return;
                e.Handled = true;
                if (importPanel != null) CloseImport();
                else if (tab == "Help") View(back);
                else HidePanel();
            };
            uiManual.Click += delegate { OpenDocument("使用说明.md"); };
            uiPersona.Click += delegate { OpenPersona(false); };
            uiVoicePersona.Click += delegate { OpenPersona(true); };
            uiStartup.Click += delegate { ChangeAutoStart(); };
            uiQuit.Click += delegate { RequestQuit(); };
            uiReconnect.Click += delegate { if (ConfirmInterrupt()) { View("Home"); if (tab == "Home") Restart(); } };
            uiLocalCalls.Click += delegate
            {
                if (stats.B("callAvailable")) View("Live");
                else { View("Companions"); ProfileSection(true); }
            };
            WireQQ();
        }

        bool ConfirmInterrupt()
        {
            if (nativeRequest != null) { Feedback("正在保存声线设置，请稍候。",true); return false; }
            if (In(callPhase,"opening","ready","connecting","active")) return Ask("继续会结束当前通话或使邀请失效。要继续吗？");
            return !Working(state) || Ask("当前伙伴正在处理消息，继续会打断这次回复。");
        }
    }
}
