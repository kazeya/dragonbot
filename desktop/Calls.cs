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
        string callPhase = "idle", pendingDesktop = "", callDelivery = "";
        bool callDesktop;
        long inviteUntil;
        int activeLimit;
        DateTime avatarRequestUntil;
        bool LiveBusy { get { return In(callPhase,"opening","ready","connecting","active"); } }

        void WireCalls()
        {
            WirePhone();
            WireBili();
            WireCenter();
            uiDesktopVoice.Click += delegate { SendLive("desktop-voice"); };
            uiDesktopVideo.Click += delegate { SendLive("desktop-video"); };
            uiLiveStart.Click += delegate { SendLive("new"); };
            uiLiveEnd.Click += delegate { SendLive("end"); };
            uiRefreshRvc.Click += delegate { RefreshRvc(); };
            uiOpenAvatarStudio.Click += delegate
            {
                if (!Connected || !connected || Now < avatarRequestUntil) return;
                try
                {
                    avatarRequestUntil = Now.AddSeconds(12);
                    Send(J("type","avatarStudio"));
                }
                catch
                {
                    avatarRequestUntil = DateTime.MinValue;
                    Feedback("请等这位伙伴上线后再打开形象设置",true);
                }
            };
        }
        void UpdateLiveButtons()
        {
            UpdatePhone();
            bool canPreview = hasReport && !pendingUpdate.HasValue && !In(callPhase,"connecting","active");
            if ((sample != null || audition != null) && !canPreview) StopSample();
            bool busy = LiveBusy;
            uiQQVoiceTrial.IsEnabled = canPreview && !busy && connected && stats.B("qqVoiceReady") && stats.B("qqVoiceId");
            uiQQVoiceTrial.ToolTip = busy ? "通话结束后可试听" : !stats.B("qqVoiceReady") ? "请先配置本机合成器并选择声线" :
                "用所选声线在本机合成一句问候，不会发到 QQ。首次加载可能较慢。";
            uiLiveOverviewTitle.Text = busy ? "下次通话声音" : "通话声音";
            if (!busy && stats.B("callMinutes")) uiLiveLimit.Text = "最长 "+stats.S("callMinutes")+" 分钟";
            uiCallSettingsHint.Text = busy ? "新设置从下次通话生效" : "调音和隧道需单独保存";
            foreach (var button in new[] {uiDesktopVoice,uiDesktopVideo,uiLiveStart})
            {
                Show(button,!busy);
                button.IsEnabled = connected && !busy && hasReport && pendingDesktop == "" &&
                    !pendingUpdate.HasValue && stats.B("callAvailable",true);
            }
            if (!busy && hasReport && !stats.B("callAvailable",true))
                uiLiveHint.Text = "在「伙伴管理 → 模型与密钥」设置通话模型后即可拨号。";
            if (phoneAction != "") uiLiveStart.IsEnabled = false;
            uiLiveStart.ToolTip = In(phoneAction,"test","cancel") ? "正在检测固定隧道" : phoneMenu != null && phoneMenu.S("mode") == "fixed" ?
                "用固定域名生成一次性通话码" : "生成一次性通话码，用手机相机扫码接听";
            Show(uiLiveEnd,busy);
            uiLiveEnd.Content = In(callPhase,"connecting","active") ? "挂断电话" : callDesktop ? "取消通话" : "取消邀请";
            UpdateNativeControls();
            SyncCenter(busy,canPreview);
        }
        void UpdateInviteClock()
        {
            if (callPhase != "ready" || inviteUntil == 0) return;
            long seconds = Math.Max(0,inviteUntil-EpochMs+999)/1000;
            uiLiveLimit.Text = "邀请剩余 "+(seconds >= 3600 ? (seconds/3600).ToString("00")+":" : "")+
                ((seconds/60)%60).ToString("00")+":"+(seconds%60).ToString("00");
        }
        void LiveView(string phase, string[] rows = null, bool desktop = false, bool video = false, long expiresAt = 0)
        {
            if (!In(phase,"idle","opening","ready","connecting","active","expired","ended","failed")) return;
            if (phase == "opening") activeLimit = stats.I("callMinutes");
            callPhase = phase;
            inviteUntil = phase == "ready" ? expiresAt : 0;
            if (activeLimit > 0) uiLiveLimit.Text = "最长 "+activeLimit+" 分钟";
            UpdateInviteClock();
            callDesktop = desktop && LiveBusy;
            if (LiveBusy) { StopPreview(); StopSample(); } else pendingDesktop = "";
            if (In(phase,"opening","idle")) { callDelivery = ""; launchFailed = false; }
            uiLiveQr.Source = null;
            Show(uiLiveQr,false);
            if (preview == null) { Show(uiLivePicture,true); uiLiveArtHint.Text = "通话形象"; }
            uiLiveFoot.Text = "请保持电脑唤醒";
            uiLiveBadge.Text = !LiveBusy ? "电脑与手机" : !desktop ? "手机通话" : video ? "电脑视频" : "电脑语音";
            switch (phase)
            {
                case "opening":
                    uiLiveTitle.Text = desktop ? "正在打开通话页…" : "正在准备通话链接…";
                    uiLiveHint.Text = desktop ? "正在这台电脑上准备通话。" : "正在检查临时网址能否打开，通常需要一分钟。邀请会从准备好时开始计时。";
                    if (!desktop) uiLiveArtHint.Text = "正在确认公网连接";
                    break;
                case "ready":
                    uiLiveTitle.Text = desktop ? "在浏览器中开始通话" : "用手机相机扫码";
                    uiLiveHint.Text = !desktop ? "用 Safari 或 Chrome 选好声音，再点接听。通话码仅用一次，请勿转发。" : video ?
                        "选好通话模式，点「开始视频通话」。请允许浏览器使用麦克风和摄像头。" :
                        "选好通话模式，点「开始语音通话」。请允许浏览器使用麦克风，接通后也能打开镜头。";
                    if (!desktop && rows != null && rows.Length > 0) { PaintQR(rows,uiLiveQr); Show(uiLivePicture,false); }
                    if (desktop) uiLiveArtHint.Text = "请在倒计时结束前开始";
                    break;
                case "connecting":
                    uiLiveTitle.Text = "正在接通…";
                    uiLiveHint.Text = localAsrCall ? "正在准备本地识别和配音。接通后就可以说话了。" : "正在建立实时语音连接。接通后就可以说话了。";
                    break;
                case "active":
                    uiLiveTitle.Text = "正在和 "+uiWordmark.Text+" 通话";
                    uiLiveHint.Text = desktop ? "切到后台仍在通话。可在浏览器中关闭镜头、停止共享或挂断。" :
                        "可在手机上开关镜头、静音、看字幕或挂断。\n切到后台仍在通话，手机系统可能暂停镜头或录制。";
                    uiLiveArtHint.Text = "通话中";
                    break;
                case "expired":
                    uiLiveTitle.Text = desktop ? "通话页已过期" : "邀请已过期";
                    uiLiveHint.Text = desktop ? "通话页已过期，请重新选择语音或视频通话。" : "这次的链接和二维码已过期，可以重新生成。";
                    break;
                case "ended":
                    uiLiveTitle.Text = desktop && launchFailed ? "无法打开通话页" : "通话已结束";
                    uiLiveHint.Text = desktop && launchFailed ? "请检查 Windows 的默认浏览器设置，然后重新拨打。" :
                        "想再聊一会儿，选语音或视频通话就好。手机也可以扫码接听。";
                    break;
                case "failed":
                    uiLiveTitle.Text = "这次没能接通";
                    uiLiveHint.Text = desktop ? "请检查浏览器权限、网络和 API 额度，再试一次。" : "手机临时网址可能暂时无法访问。也可以在这台电脑上直接通话。";
                    break;
                default:
                    uiLiveTitle.Text = uiWordmark.Text;
                    uiLiveHint.Text = "语音和视频会在电脑浏览器中打开。\n想用手机，点「手机通话码」扫码接听。";
                    break;
            }
            UpdateLiveButtons();
        }

        void SendLive(string action)
        {
            if (!Connected || !In(action,"new","end","desktop-voice","desktop-video")) return;
            if (action.StartsWith("desktop-"))
            {
                if (!connected || !hasReport || pendingDesktop != "" || LiveBusy) return;
                pendingDesktop = action;
                UpdateLiveButtons();
            }
            if (action == "end") pendingDesktop = "";
            try { Send(J("type","call","action",action)); }
            catch { LiveView("failed",null,callDesktop || action.StartsWith("desktop-")); }
        }
        static bool ValidCallUrl(string url) { return Regex.IsMatch(url,@"\Ahttp://127\.0\.0\.1:5200/#[0-9a-f]{48}\z"); }
        static bool ValidStudioUrl(string url)
        {
            var match = Regex.Match(url,@"\Ahttp://127\.0\.0\.1:([1-9][0-9]{3,4})/#[0-9a-f]{48}\z");
            return match.Success && int.Parse(match.Groups[1].Value,CultureInfo.InvariantCulture) <= 65535;
        }
        void ReceiveStudio(Obj item)
        {
            if (Now > avatarRequestUntil) return;
            avatarRequestUntil = DateTime.MinValue;
            try
            {
                string target = item.S("localUrl");
                if (!ValidStudioUrl(target)) throw new InvalidDataException();
                host.OpenBrowser(target);
                ClearFeedback();
            }
            catch { Feedback("形象设置没有打开，请稍后再试",true); }
        }
        void ReceiveLive(Obj item)
        {
            bool desktop = item.B("desktop"), video = item.B("video");
            string phase = item.S("phase");
            LiveView(phase,item.Strings("matrix"),desktop,video,item.L("expiresAt"));
            if (!desktop && item.B("fixed"))
            {
                uiLiveBadge.Text = "手机通话 · 固定隧道";
                if (phase == "opening") uiLiveHint.Text = "正在确认固定域名可以接听。邀请会从准备好时开始计时。";
                if (phase == "failed") switch (item.S("phoneIssue"))
                {
                    case "testing": uiLiveHint.Text = "固定隧道正在检测中。请在「通话设置」里取消检测或等待完成。"; break;
                    case "settings": uiLiveHint.Text = "固定配置不可用。请在「通话设置」里重新设置手机通话隧道。"; break;
                    case "occupied": uiLiveHint.Text = "固定隧道的本机端口不可用。请检查端口占用，或在通话设置里更换。"; break;
                    case "connector": uiLiveHint.Text = "连接器未能启动或连接中断。请在「通话设置」里检查隧道令牌和连接。"; break;
                    case "route": uiLiveHint.Text = "固定域名未能连回本机。请在「通话设置」里检测连接，检查域名和服务地址。"; break;
                    default: uiLiveHint.Text = "请检查手机浏览器权限、网络和 API 额度，再试一次。"; break;
                }
            }
            if (desktop && phase == "failed" && item.B("portUnavailable"))
            {
                uiLiveTitle.Text = "电脑通话端口暂不可用";
                uiLiveHint.Text = "请检查本机端口 5200 是否被其他程序占用，释放后再拨打。";
            }
            // Only a matching, explicit request may consume one loopback URL.
            if (replaying || !desktop || phase != "ready" || pendingDesktop == "") return;
            string requested = pendingDesktop;
            pendingDesktop = "";
            try
            {
                string link = item.S("localUrl");
                if (requested != (video ? "desktop-video" : "desktop-voice") || !ValidCallUrl(link)) throw new InvalidDataException();
                host.OpenBrowser(link);
            }
            catch { launchFailed = true; SendLive("end"); }
        }
    }
}
