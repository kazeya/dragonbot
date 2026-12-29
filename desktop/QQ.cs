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
        void WireQQ()
        {
            uiBindBot.SelectionChanged += delegate
            {
                var choice = uiBindBot.SelectedItem as ComboBoxItem;
                uiBindConfirm.IsEnabled = state == "chooseBot" && choice != null && choice.IsEnabled;
            };
            uiBindConfirm.Click += delegate
            {
                if (state != "chooseBot" || !uiBindConfirm.IsEnabled) return;
                uiBindConfirm.IsEnabled = false;
                try { Send(J("type","selectBot","appId",Tag(uiBindBot))); }
                catch { Feedback("选择失败，请重新扫码。",true); }
            };
            uiRebind.Click += delegate { Rebind(); };
            uiRepair.Click += delegate { Rebind(); };
            uiQQConnection.Click += delegate { SwitchQQ(); };
            uiLocalQQ.Click += delegate { SwitchQQ(); };
            uiCancelBinding.Click += delegate { if (Active.Scanning) Restart(); };
        }

        void Rebind()
        {
            if (pendingDesktop != "" || phoneAction != "" || Busy(Active))
            {
                Feedback("请先结束通话或等待当前任务完成，再扫码绑定。",true);
                return;
            }
            if (File.Exists(LoginPath(activeId)) && !Ask("重新扫码会暂时断开 QQ。换机器人或私聊账号会使用独立记忆，取消扫码会恢复原绑定。要继续吗？","重新扫码")) return;
            View("Home");
            if (tab == "Home") Restart(true);
        }
        void SwitchQQ()
        {
            if (!Connected || !connected || !hasReport) return;
            if (stats.S("qqState") == "unbound") { Rebind(); return; }
            bool enable = In(stats.S("qqState"),"paused","disconnected","badLogin","blocked");
            try
            {
                var file = LoginPath(activeId);
                var login = ReadLogin(file);
                if (login == null || !login.B("userOpenid") || login.S("appId") != Active.AppId) throw new InvalidDataException();
                login["paused"] = !enable;
                SaveLogin(login,file);
                Send(J("type","qqConnection","enabled",enable));
            }
            catch { Feedback("未能切换 QQ 连接，请核对账号后重试。",true); }
        }

        void BotChoices(object[] apps)
        {
            uiBindBot.Items.Clear();
            bool choice = false;
            foreach (var app in apps)
            {
                string id = Convert.ToString(app,CultureInfo.InvariantCulture);
                bool used;
                try { used = ReservedBinding(activeId,id); } catch { used = true; }
                AddChoice(uiBindBot,id,"AppID  " + id + (used ? "  ·  已占用" : "")).IsEnabled = !used;
                if (!used) choice = true;
            }
            uiBindConfirm.IsEnabled = false;
            Display("选择 QQ 机器人",choice ? "QQ 返回了多个机器人。请核对 AppID，选定要绑定的机器人。" : "这些机器人已有伙伴在用，请用其他机器人重新扫码。");
            if (!choice) Show(uiRepair,true);
        }

        void UpdateQQControls(bool canEdit)
        {
            string qq = stats.S("qqState");
            bool online = qq == "online", bound = qq != "" && qq != "unbound", scanning = Active.Scanning;
            Show(uiQQHome,online);
            Show(uiLocalHome,!online);
            Show(uiQQVoiceCard,online);
            uiPrivacyBadge.Text = online ? "仅本人私聊" : "记忆本机加密";
            Show(uiCancelBinding,scanning);
            Show(uiRebind,bound && connected);
            uiRebind.IsEnabled = canEdit && !pendingUpdate.HasValue;
            uiLocalCallHint.Text = stats.B("callAvailable") ? "在电脑上拨号，或用手机扫码接听" : "在「伙伴管理」配置通话模型";
            uiLocalCalls.Content = stats.B("callAvailable") ? "打开通话中心" : "设置密钥";
            string hint;
            switch (qq)
            {
                case "online": hint = "已连接。暂停只停止 QQ 收发，保留绑定、记忆和通话。"; break;
                case "unbound": hint = "可选。绑定后就能在 QQ 上接着聊。"; break;
                case "paused": hint = "QQ 已暂停，原来的绑定和记忆都保留着。"; break;
                case "connecting": hint = "正在连接 QQ，可以先打电话。"; break;
                case "retry": hint = "QQ 正在重连，通话不受影响。"; break;
                case "blocked": hint = "QQ 拒绝连接。请检查机器人的上线或沙箱状态。"; break;
                case "badLogin": hint = "QQ 登录失败。请检查网络，或在偏好设置里重新扫码。"; break;
                case "disconnected": hint = "QQ 已离线，仍可使用记忆和通话。"; break;
                default: hint = "伙伴启动后可以选择绑定 QQ。"; break;
            }
            uiLocalQQHint.Text = uiQQConnectionHint.Text = hint;
            uiLocalQQ.Content = uiQQConnection.Content = !bound ? "绑定 QQ" : qq == "paused" ? "启用 QQ" :
                In(qq,"disconnected","badLogin","blocked") ? "重连 QQ" : "暂停 QQ";
            uiLocalQQ.IsEnabled = uiQQConnection.IsEnabled = canEdit && !pendingUpdate.HasValue && !scanning;
            if (!online)
            {
                uiBrowseHint.Text = "QQ 未连接，暂停主动分享，保留原设置";
                uiBrowse.IsEnabled = uiBiliShare.IsEnabled = false;
            }
        }

        void PaintQR(string[] rows, Image image)
        {
            int side = rows.Length, size = side + 8;
            if (side < 21 || side > 177 || rows.Any(r => r.Length != side)) throw new InvalidDataException("QR");
            var pixels = Enumerable.Repeat((byte)255,size*size).ToArray();
            for (int y = 0; y < side; y++) for (int x = 0; x < side; x++)
                if (rows[y][x] == '1') pixels[(y+4)*size+x+4] = 0;
            var bitmap = BitmapSource.Create(size,size,96,96,PixelFormats.Gray8,null,pixels,size);
            bitmap.Freeze();
            image.Source = bitmap;
            double max = image == uiBiliQr ? 206 : image == uiLiveQr ? 212 : Math.Min(260,Math.Max(182,window.Height-433));
            image.Width = image.Height = size * Math.Max(1,Math.Floor(max/size));
            Show(image,true);
        }
    }
}
