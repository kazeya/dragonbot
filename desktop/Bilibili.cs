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
        string biliPhase = "idle";
        bool biliSigned;
        void WireBili()
        {
            uiBiliSign.Click += delegate { SendBili("login"); };
            uiBiliCancel.Click += delegate { SendBili("cancel"); };
            uiBiliExit.Click += delegate { SendBili("logout"); };
            uiBiliResume.Click += delegate { SendBili("resume"); };
        }
        void SendBili(string action)
        {
            if (!Connected || !connected || !In(action,"login","cancel","logout","resume")) return;
            try { Send(J("type","bili","action",action)); }
            catch { Feedback("B 站连接中断，请在面板中点「重新连接」。",true); }
        }
        void UpdateBiliButtons()
        {
            bool ok = connected && hasReport && !pendingUpdate.HasValue;
            uiBiliSign.IsEnabled = ok && biliPhase != "storage";
            uiBiliCancel.IsEnabled = uiBiliExit.IsEnabled = uiBiliResume.IsEnabled = ok;
            bool browse = stats.B("biliEnabled") && stats.S("webMode") == "auto";
            bool online = stats.S("qqState") == "online";
            uiBiliShareHint.Text = !online ? "连接 QQ 后才能私聊分享" : !browse ? "自动联网或 B 站暂停中" :
                !stats.B("browseEnabled") ? "随主动聊天和主动联网暂停" : "发给你的 QQ，没回复不追发";
            uiBiliReplyHint.Text = !browse ? "自动联网或 B 站暂停中" : !biliSigned ?
                "小号登录后生效，仅回复新的互动" : "只回新 @ 和直接回复，会标注 AI";
            uiBiliPostHint.Text = !browse ? "自动联网或 B 站暂停中" : !stats.B("biliComments") ?
                "不在视频下主动发言" : "仅发有内容的评论，每天最多一条";
            if (!biliSigned && !stats.B("biliComments")) uiBiliPost.IsEnabled = false;
            uiBiliEnableHint.Text = !stats.B("biliEnabled") ? "已暂停浏览、分享和公开互动" : stats.S("webMode") == "off" ?
                "随联网设置暂停" : !online ? "通过 QQ 选片和接收分享需要先连接 QQ" : stats.S("webMode") == "manual" ?
                "手动模式，发 /B站 加分区或链接" : "发 /B站 选片，或直接发视频给她";
            uiBiliSummary.Text = online ? "AI 科技、数学科普、二次元、游戏、搞笑鬼畜轮着看。发 /B站 最近 查看本地片单。" :
                "B 站可以单独登录。公开互动由下方开关控制，暂停 QQ 不会暂停 B 站。";
        }
        void ReceiveBili(Obj item)
        {
            biliPhase = item.S("phase");
            biliSigned = item.B("signed");
            var scanning = In(biliPhase,"starting","qr","scanned","checking");
            Show(uiBiliWelcome,!scanning);
            Show(uiBiliScan,scanning);
            Show(uiBiliSign,!biliSigned);
            Show(uiBiliExit,biliSigned);
            Show(uiBiliResume,biliSigned && item.B("paused"));
            if (biliPhase == "qr" && item.Has("matrix")) PaintQR(item.Strings("matrix"),uiBiliQr);
            else if (biliPhase != "qr") uiBiliQr.Source = null;
            uiBiliScanHint.Text = biliPhase == "starting" ? "正在申请 B 站登录码…" : biliPhase == "scanned" ?
                "已扫码，请核对小号并在手机上确认" : biliPhase == "checking" ? "正在确认登录状态…" : "用哔哩哔哩 App 扫码，请先切到专用小号";
            uiBiliName.Text = biliSigned ? "已登录 · "+item.S("name") : uiWordmark.Text+" 的 B 站小号";
            switch (biliPhase)
            {
                case "signed": uiBiliStatus.Text = "登录信息已在本机加密。QQ 私聊不会带到评论区。"; break;
                case "listening": uiBiliStatus.Text = "已检查新 @ 和直接回复。登录前的留言不会补回。"; break;
                case "partial": uiBiliStatus.Text = "有一类通知暂时读不到，稍后会再检查。"; break;
                case "replied": uiBiliStatus.Text = "刚刚回复了一条公开留言。"; break;
                case "posted": uiBiliStatus.Text = "刚刚发了一条视频评论。"; break;
                case "expiredLogin": uiBiliStatus.Text = "小号登录已过期，扫码后继续。"; break;
                case "expired": uiBiliStatus.Text = "二维码已过期，请重新申请。"; break;
                case "limited": uiBiliStatus.Text = "B 站暂时限制访问，休息 30 分钟再看。"; break;
                case "paused": uiBiliStatus.Text = "公开发言未获确认，已暂停。请核对 B 站消息后再恢复。"; break;
                case "error": uiBiliStatus.Text = "暂时没能检查 B 站消息，稍后再试。"; break;
                case "storage": uiBiliStatus.Text = "小号存储异常，已停止公开互动。"; break;
                case "loginError": uiBiliStatus.Text = "这次登录没成功。请核对手机提示，稍后再扫码。"; break;
                default: uiBiliStatus.Text = "游客也能看公开视频。登录后，她可以用专用小号回复别人。"; break;
            }
            uiBiliCounts.Text = biliSigned ? "今日已回复 "+item.I("replyCount")+" 条 · 主动评论 "+item.I("commentCount")+" 条" :
                "不会读取浏览器的登录信息";
            UpdateBiliButtons();
            if (connected) SetAvailable();
        }
    }
}
