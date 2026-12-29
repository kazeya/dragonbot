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
using System.Security.Cryptography;
using System.Windows.Shell;

namespace DragonBot
{
    internal sealed partial class Panel : IDisposable
    {
        internal static readonly Encoding Utf8 = new UTF8Encoding(false);
        static Obj J(params object[] pairs) { return Obj.Create(pairs); }
        static string NewId() { return Guid.NewGuid().ToString("N"); }
        static bool In(string value, params string[] options) { return Array.IndexOf(options,value) >= 0; }
        static DateTime Now { get { return DateTime.UtcNow; } }
        static long EpochMs { get { return (long)(Now - new DateTime(1970,1,1,0,0,0,DateTimeKind.Utc)).TotalMilliseconds; } }
        static string Hex(byte[] bytes) { return BitConverter.ToString(bytes).Replace("-","").ToLowerInvariant(); }
        internal static string Hash(byte[] data)
        {
            using (var hash = SHA256.Create()) return Hex(hash.ComputeHash(data));
        }
        static string FileHash(string path)
        {
            using (var hash = SHA256.Create())
            using (var file = File.OpenRead(path)) return Hex(hash.ComputeHash(file));
        }
        static string Once(string name)
        {
            var value = Environment.GetEnvironmentVariable(name);
            Environment.SetEnvironmentVariable(name,null);
            return value ?? "";
        }

        readonly string repo, localRoot, launchRoot, dir, iconPath;
        readonly bool portable, background, probe;
        readonly Window window;
        readonly DispatcherFrame frame = new DispatcherFrame();
        readonly DispatcherTimer timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(180) };
        readonly WindowChrome chrome = new WindowChrome { GlassFrameThickness = new Thickness(0),
            ResizeBorderThickness = new Thickness(0), UseAeroCaptionButtons = false, CornerRadius = new CornerRadius(0) };
        readonly Forms.NotifyIcon tray;
        readonly Forms.ContextMenu trayMenu;
        readonly Forms.MenuItem trayStatus;
        readonly System.Drawing.Icon icon;
        readonly ImageSource primaryArt;
        bool quitting, disposed, allowAutoOpen, connected, hasReport, replaying;
        bool liveOnce, testOnce, biliOnce, launchFailed;
        string voiceOnce = "", state = "loading", tab = "Home", back = "Home";
        Obj stats = EmptyStats();
        DateTime feedbackUntil;
        System.Threading.EventWaitHandle showRequest;

        static Obj EmptyStats() { return J("handled",0,"bubbles",0,"calls",0,"tokens",0); }
        static bool NeedsConnection(string phase)
        {
            return In(phase,"invalidProfile","paused","duplicateBot","loading","qr","refresh","pair","chooseBot","noKey",
                "badLogin","badScan","badVault","blocked","failed","noNode","noDeps","disconnected","memoryError","retry","connecting");
        }
        static bool Working(string phase)
        {
            return In(phase,"thinking","searching","reading","compressing","viewing","typing","speaking","considering","biliReading");
        }
        static bool ErrorState(string phase)
        {
            return In(phase,"pictureError","pushError","browseBlocked","webError","apiError","sendError","noSources");
        }

        readonly DesktopServices host;
        internal Panel(string app, string data, bool isPortable, bool startHidden, DesktopServices services = null)
        {
            host = services ?? new DesktopServices();
            repo = Path.GetFullPath(app).TrimEnd(Path.DirectorySeparatorChar);
            portable = isPortable;
            background = startHidden;
            probe = data == null;
            dir = data;
            launchRoot = portable ? Directory.GetParent(repo).FullName : repo;
            localRoot = Path.Combine(repo,"local");
            iconPath = Path.Combine(repo,"assets","astra.ico");
            allowAutoOpen = !background;
            var markup = File.ReadAllText(Path.Combine(repo,"desktop","panel.xaml"));
            window = (Window)System.Windows.Markup.XamlReader.Parse(markup);
            BindControls();
            WindowChrome.SetWindowChrome(window,chrome);
            WindowChrome.SetIsHitTestVisibleInChrome(uiCaps,true);
            WindowChrome.SetIsHitTestVisibleInChrome(uiCompanionHub,true);
            if (!probe)
            {
                var art = Path.Combine(localRoot,"assets","astra-ns.jpg");
                if (File.Exists(art)) try { uiArt.Source = LoadBitmap(art); } catch {}
                if (File.Exists(iconPath))
                {
                    using (var file = File.OpenRead(iconPath))
                        window.Icon = BitmapFrame.Create(file,BitmapCreateOptions.None,BitmapCacheOption.OnLoad);
                    icon = new System.Drawing.Icon(iconPath,Forms.SystemInformation.SmallIconSize);
                }
                else icon = (System.Drawing.Icon)System.Drawing.SystemIcons.Application.Clone();
                tray = new Forms.NotifyIcon { Icon = icon, Text = "DragonBot · 正在连接" };
                trayMenu = new Forms.ContextMenu();
                trayStatus = trayMenu.MenuItems.Add("正在连接");
                trayStatus.Enabled = false;
                trayMenu.MenuItems.Add("-");
                trayMenu.MenuItems.Add("打开 DragonBot",delegate { ShowPanel(); }).DefaultItem = true;
                trayMenu.MenuItems.Add("通话中心",delegate { View("Live"); ShowPanel(); });
                trayMenu.MenuItems.Add("B 站",delegate { View("Bili"); ShowPanel(); });
                trayMenu.MenuItems.Add("偏好设置",delegate { View("Settings"); ShowPanel(); });
                trayMenu.MenuItems.Add("-");
                trayMenu.MenuItems.Add("停止并退出",delegate { RequestQuit(); });
                tray.ContextMenu = trayMenu;
                tray.MouseClick += (sender,e) => { if (e.Button == Forms.MouseButtons.Left) ShowPanel(); };
            }
            primaryArt = uiArt.Source;
            window.Closing += (sender,e) => { if (!quitting) { e.Cancel = true; HidePanel(); } };
            window.StateChanged += delegate
            {
                if (window.WindowState == WindowState.Minimized) { allowAutoOpen = false; StopPreview(); }
            };
            window.Closed += delegate { Quit(); };
            WirePreferences();
            WireCalls();
            WireNative();
            WireMemory();
            WireImports();
            WireProfiles();
            WireNavigation();
            timer.Tick += delegate { Tick(); };
        }

        static ImageSource LoadBitmap(string path)
        {
            var picture = new BitmapImage();
            picture.BeginInit();
            picture.CacheOption = BitmapCacheOption.OnLoad;
            picture.UriSource = new Uri(path);
            picture.EndInit();
            picture.Freeze();
            return picture;
        }

        internal void Check()
        {
            book.Add(NewProfile("astra","Astra"));
            ActivateProfile("astra");
            FitWorkArea();
            View("Home");
            SetAvailable();
        }

        internal void Run(System.Threading.EventWaitHandle open)
        {
            showRequest = open;
            biliOnce = Once("ASTRA_BILI_LOGIN_ONCE") == "yes";
            liveOnce = Once("ASTRA_LIVE_INVITE_ONCE") == "yes";
            testOnce = Once("ASTRA_QQ_TEST_ONCE") == "yes";
            voiceOnce = Once("ASTRA_VOICE_ONCE");
            string initial = Once("ASTRA_CALL_CENTER_ONCE");
            ReadBook();
            SelectInitial(initial);
            FitWorkArea();
            View("Home");
            SetAvailable();
            tray.Visible = true;
            if (initial != "")
            {
                View("Live");
                window.ShowActivated = false;
                window.Show();
                window.ShowActivated = true;
            }
            else if (!background) ShowPanel();
            Restart();
            foreach (var peer in book) if (peer.S("id") != activeId) StartWorker(peer);
            timer.Start();
            Dispatcher.PushFrame(frame);
        }

        bool ticking;
        void Tick()
        {
            if (ticking || quitting) return;
            ticking = true;
            try
            {
                UpdateInviteClock();
                WatchNative();
                if (sample != null && Now >= sampleUntil) StopSample();
                if (audition != null && Now > auditionUntil)
                {
                    StopSample();
                    Feedback("试听超时，已停止。",true);
                }
                if (showRequest != null && showRequest.WaitOne(0)) ShowPanel();
                if (memoryFlight != null && Now > memoryUntil)
                    ReceiveMemory(J("request",memoryFlight.S("request"),"result","timeout"));
                if (pendingUpdate.HasValue && Now > pendingUpdate.Value) RejectUpdate("timeout");
                if (feedbackUntil != DateTime.MinValue && Now > feedbackUntil) ClearFeedback();
                if (importPanel != null && importPanel.B("request") && Now >= importUntil)
                    ReceiveFileImport(J("request",importPanel.S("request"),"result","timeout"));
                ReadWorkers();
                CompleteLookup();
                UpdatePreview();
            }
            catch { Feedback("面板暂时无法更新，请重试。",true); }
            finally { ticking = false; }
        }

        void ShowPanel()
        {
            if (quitting) return;
            window.WindowState = WindowState.Normal;
            FitWorkArea();
            if (tab == "Settings") ReadAutoStart();
            if (!window.IsVisible) window.Show();
            window.Activate();
            WriteState(state);
        }
        void HidePanel()
        {
            if (quitting || (importPanel != null && !CloseImport())) return;
            if (In(tab,"Memory","Companions"))
            {
                View("Home");
                if (In(tab,"Memory","Companions")) return;
            }
            allowAutoOpen = false;
            StopSample();
            StopPreview();
            window.Hide();
            WriteState(state);
        }
        void RequestQuit()
        {
            if (ConfirmInterrupt() && ConfirmMemoryDiscard() && ConfirmProfileDiscard() && ConfirmOtherWork()) Quit();
        }
        void Quit() { quitting = true; frame.Continue = false; }
        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            Quit();
            timer.Stop();
            if (tray != null) tray.Visible = false;
            StopLookup();
            StopSample();
            StopPreview();
            foreach (string id in slots.Keys.ToArray()) StopWorker(id);
            window.Close();
            if (!probe) WriteState("stopped");
            if (tray != null) tray.Dispose();
            if (trayMenu != null) trayMenu.Dispose();
            if (icon != null) icon.Dispose();
        }

        void WriteState(string phase)
        {
            state = phase;
            if (probe) return;
            try
            {
                bool busy = pendingUpdate.HasValue || phoneAction != "" || memoryDirty || memoryFlight != null ||
                    profileDirty || importPanel != null || audition != null || nativeRequest != null || PeerBusy();
                var status = J("phase",phase,"pid",Process.GetCurrentProcess().Id,"bridgePid",Connected ? Active.Worker.Id : 0,
                    "busy",busy,"updated",Now.ToString("o"),"counts",stats,"callPhase",callPhase,"callDesktop",callDesktop,
                    "callDelivery",callDelivery,"biliPhase",biliPhase,"biliSigned",biliSigned,
                    "panel",window.IsVisible,"tray",tray != null && tray.Visible);
                if (preview != null) status["avatarPreview"] = preview.Phase;
                File.WriteAllText(Path.Combine(dir,"status.json"),Obj.Encode(status),Utf8);
            }
            catch (IOException) {} catch (UnauthorizedAccessException) {}
        }

        void Feedback(string text, bool problem = false)
        {
            uiFooterText.Text = text;
            uiFooterText.Foreground = ColorBrush(problem ? "#A73E34" : "#16715E");
            feedbackUntil = Now.AddSeconds(5);
        }
        void ClearFeedback()
        {
            feedbackUntil = DateTime.MinValue;
            uiFooterText.Foreground = ColorBrush("#61718A");
            uiFooterText.Text = connected ? "记忆已在本机加密保存" : "关闭窗口后继续在托盘运行";
        }

        T Control<T>(string name) where T : class
        {
            var element = window.FindName(name) as T;
            if (element == null) throw new InvalidDataException("面板控件不匹配 " + name);
            return element;
        }
        static void Show(UIElement element, bool visible)
        {
            element.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        }
        static bool On(ToggleButton button) { return button.IsChecked == true; }
        static Brush ColorBrush(string color)
        {
            var brush = (Brush)new BrushConverter().ConvertFromString(color);
            brush.Freeze();
            return brush;
        }
        Brush Resource(string key) { return (Brush)window.FindResource(key); }
        static string Tag(Selector picker)
        {
            var item = picker.SelectedItem as FrameworkElement;
            return item == null ? "" : Convert.ToString(item.Tag,CultureInfo.InvariantCulture);
        }
        static bool SelectTag(Selector picker, string tag)
        {
            foreach (var item in picker.Items.OfType<FrameworkElement>())
                if (Convert.ToString(item.Tag,CultureInfo.InvariantCulture) == tag) { picker.SelectedItem = item; return true; }
            picker.SelectedIndex = -1;
            return false;
        }
        static ComboBoxItem AddChoice(ComboBox picker, object key, string text, string hint = "")
        {
            var item = new ComboBoxItem { Tag = key, Content = text };
            if (!string.IsNullOrEmpty(hint)) item.ToolTip = hint;
            picker.Items.Add(item);
            return item;
        }
        bool Ask(string message, string title = "DragonBot")
        {
            return host.Ask(window,message,title);
        }
    }
}
