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
        Obj phoneMenu;
        string phoneAction = "";
        bool phoneLoading;

        void WirePhone()
        {
            uiPhoneQuick.Checked += delegate { if (!phoneLoading) { uiPhoneToken.Clear(); EditPhone(); } };
            uiPhoneFixed.Checked += delegate
            {
                if (phoneLoading) return;
                EditPhone();
                if (tab == "LiveOptions") CallSection(uiPhoneCard);
            };
            uiPhoneExternal.Checked += delegate { if (!phoneLoading) { uiPhoneToken.Clear(); EditPhone(); } };
            uiPhoneExternal.Unchecked += delegate { EditPhone(); };
            uiPhoneHost.TextChanged += delegate { EditPhone(); };
            uiPhonePort.TextChanged += delegate { EditPhone(); };
            uiPhoneToken.PasswordChanged += delegate { EditPhone(); };
            uiPhoneSave.Click += delegate { SendPhone("save"); };
            uiPhoneTest.Click += delegate { SendPhone(phoneAction == "test" ? "cancel" : "test"); };
            uiPhoneClear.Click += delegate
            {
                if (Ask("清除本机保存的域名、端口和令牌，并切回临时隧道？Cloudflare 中的隧道会保留。","清除固定配置")) SendPhone("clear");
            };
        }
        void PhoneNotice(string text, bool problem = false)
        {
            uiPhoneMessage.Text = text;
            uiPhoneMessage.Foreground = ColorBrush(problem ? "#A23C55" : "#62539E");
            Show(uiPhoneMessage,text != "");
        }
        int PhonePort()
        {
            string text = uiPhonePort.Text.Trim();
            int port;
            return Regex.IsMatch(text,@"^[1-9][0-9]{3,4}$") && int.TryParse(text,out port) &&
                port >= 1024 && port <= 65535 && port != 5200 ? port : 0;
        }
        int TokenLength() { using (var token = uiPhoneToken.SecurePassword) return token.Length; }
        void UpdatePhone()
        {
            if (phoneLoading) return;
            Obj menu = phoneMenu ?? new Obj();
            bool fixedMode = On(uiPhoneFixed), external = On(uiPhoneExternal);
            int port = PhonePort();
            bool input = TokenLength() > 0, locked = menu.S("mode") == "unavailable";
            bool checking = In(phoneAction,"test","cancel");
            bool enabled = connected && phoneMenu != null && phoneAction == "";
            bool saved = menu.S("mode") == "fixed";
            bool dirty = fixedMode != saved || (fixedMode && (port != menu.I("port") || external != menu.B("external") ||
                uiPhoneHost.Text.Trim() != menu.S("hostname") || (!external && input)));
            uiPhoneCurrent.Text = locked ? "配置不可用" : phoneMenu == null ? "Cloudflare" : saved ? "当前使用固定隧道" : "当前使用临时隧道";
            uiPhoneIntro.Text = locked ? "无法读取已保存的配置。清除后可以重新设置。" :
                fixedMode ? "每次使用同一域名，接听仍需要新的邀请。请为 Astra 单独设置一个子域名。" :
                saved ? "切回临时隧道会保留固定配置，之后可以随时换回来。" : "每次邀请由 Cloudflare 分配临时网址，挂断或超时后关闭。";
            uiPhoneChoices.IsEnabled = uiPhoneFields.IsEnabled = enabled && !locked;
            Show(uiPhoneFields,fixedMode && !locked);
            Show(uiPhoneActions,fixedMode || saved || locked || menu.B("hostname"));
            Show(uiPhoneHostHint,uiPhoneHost.Text == "");
            uiPhoneService.Text = port != 0 ? "http://127.0.0.1:"+port : "请填写有效的端口";
            Show(uiPhoneCredential,!external);
            Show(uiPhoneTokenHint,!input);
            uiPhoneTokenHint.Text = menu.B("hasToken") ? "已加密保存，留空沿用原令牌" : "只粘贴隧道令牌，无需安装命令";
            uiPhoneExplain.Text = external ? "请将已有连接器指向上方服务地址，并为 Astra 保留该端口。挂断后连接器仍由你管理。" :
                "令牌在本机加密保存。Astra 会在检测或邀请时启动 cloudflared，结束后关闭。";
            Show(uiPhoneClear,menu.B("hostname") || locked);
            uiPhoneClear.IsEnabled = enabled;
            Show(uiPhoneSave,!locked && (saved || fixedMode));
            uiPhoneSave.Content = fixedMode ? "保存并启用" : "切回临时隧道";
            uiPhoneSave.IsEnabled = enabled && dirty && !locked;
            Show(uiPhoneTest,fixedMode && !locked);
            uiPhoneTest.Content = checking ? "取消检测" : "检测连接";
            uiPhoneTest.IsEnabled = phoneAction == "test" || (enabled && saved && !dirty && !LiveBusy);
            uiPhoneTest.ToolTip = checking ? "停止本次检测" : dirty ? "请先保存固定隧道" : LiveBusy ?
                "请先结束当前通话或邀请" : "只检查连接，不发邀请，不启动通话";
        }
        void EditPhone()
        {
            if (phoneLoading) return;
            PhoneNotice("");
            UpdatePhone();
        }
        void SendPhone(string action)
        {
            if (!Connected || (phoneAction != "" && action != "cancel")) return;
            var req = J("type","phoneTunnel","action",action);
            if (action == "save")
            {
                req["mode"] = On(uiPhoneFixed) ? "fixed" : "quick";
                if (On(uiPhoneFixed))
                {
                    string hostname = uiPhoneHost.Text.Trim();
                    if (hostname.Length == 0 || hostname.Length > 270 || Regex.IsMatch(hostname,@"[^\x21-\x7E]"))
                    { PhoneNotice("请填写通话域名，例如 call.example.com。",true); return; }
                    int port = PhonePort();
                    if (port == 0) { PhoneNotice("请输入 1024 到 65535 之间的端口，5200 已留给电脑通话。",true); return; }
                    req.Merge(J("hostname",hostname,"port",port,"external",On(uiPhoneExternal),"token",""));
                    if (!On(uiPhoneExternal))
                    {
                        if (TokenLength() > 4096) { PhoneNotice("请只粘贴隧道令牌。",true); return; }
                        var token = uiPhoneToken.Password.Trim();
                        if ((token == "" && (phoneMenu == null || !phoneMenu.B("hasToken"))) || Regex.IsMatch(token,@"[^a-zA-Z0-9+/=]"))
                        { PhoneNotice("请只粘贴 Cloudflare 隧道令牌，已有连接器可勾选自行管理。",true); return; }
                        req["token"] = token;
                    }
                }
            }
            try
            {
                phoneAction = action;
                UpdateLiveButtons();
                Send(req);
                WriteState(state);
            }
            catch
            {
                phoneAction = "";
                UpdateLiveButtons();
                PhoneNotice("暂时无法连接伙伴，请稍后重试。",true);
            }
            finally { req.Remove("token"); }
        }
        void ReceivePhone(Obj item)
        {
            string result = item.S("result");
            if (!In(result,"connecting","verifying")) phoneAction = "";
            if (In(result,"ready","saved","cleared") || item.S("mode") == "unavailable")
            {
                phoneLoading = true;
                try
                {
                    phoneMenu = item;
                    uiPhoneFixed.IsChecked = item.S("mode") == "fixed";
                    uiPhoneQuick.IsChecked = !On(uiPhoneFixed);
                    SetField(uiPhoneHost,item.S("hostname"));
                    SetField(uiPhonePort,item.S("port"));
                    uiPhoneExternal.IsChecked = item.B("external");
                    uiPhoneToken.Clear();
                }
                finally { phoneLoading = false; }
            }
            string notice;
            switch (result)
            {
                case "ready": notice = ""; break;
                case "cleared": notice = "固定配置已清除，现在使用临时隧道。"; break;
                case "connecting": notice = "正在启动连接器…"; break;
                case "verifying": notice = "正在确认固定域名能否连回这台电脑…"; break;
                case "verified": notice = "连接正常，手机通话可以使用此域名。"; break;
                case "cancelled": notice = "已取消检测。"; break;
                case "busy": notice = "请在本次通话或邀请结束后检测。"; break;
                case "hostname": notice = "请填写固定域名，例如 call.example.com，不要包含路径、端口或临时域名。"; break;
                case "port": notice = "请检查端口。5200 已留给电脑通话。"; break;
                case "token": notice = "令牌格式不正确。请粘贴隧道安装命令中单独的令牌。"; break;
                case "occupied": notice = "本机端口不可用。请释放端口或同时修改这里和 Cloudflare 的服务地址。"; break;
                case "connector": notice = "连接器未能启动或连接中断。请检查 cloudflared 版本、隧道令牌和网络。"; break;
                case "route": notice = "未收到本机响应。请检查域名、服务地址、连接器和访问规则。"; break;
                case "storage": notice = "无法读取或保存本机隧道设置，请检查 Windows 账户和磁盘。"; break;
                case "saved": notice = item.S("mode") == "fixed" ? "已保存，下次手机邀请使用固定域名。可以先检测连接。" : "已切换到临时隧道。"; break;
                default: notice = "未能应用设置，请稍后重试。"; break;
            }
            PhoneNotice(notice,!In(result,"ready","saved","cleared","verified","cancelled","connecting","verifying"));
            UpdateLiveButtons();
            WriteState(state);
        }
    }
}
