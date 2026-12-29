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
        static readonly string[] StatNames = {
            "handled","bubbles","multiReply","webMode","searches","searchEngine","exaCalls","webCalls",
            "calls","tokens","notes","turns","contextTurns","contextChars","contextWindow","contextTrigger",
            "estimatedHistory","summaryTurns","compressions","lastInput","lastCached","lastWritten","lastTurns","lastMode",
            "allInput","allCached","allWritten","temporary","summaryFailed","retrieval","hits","proactive",
            "waiting","pushed","pushLimit","browsed","browseLimit","browseEnabled","result","code",
            "browsePreference","voiceChoice","callMode","cameraMode","autoRecord","hasSilver","hasFrost","hasSugar",
            "biliEnabled","biliSharing","biliReplies","biliComments","biliCount","qqState","chatModel","callAvailable",
            "callMinutes","inviteMinutes","sightActive","sightIdle","topicsEnabled","topicIdeas","topicQuiet","topicInterval",
            "topicCooldown","callSound","captionModel","ttsZh","ttsJa","rvcModel","rvcIndex","rvcIndexRate",
            "rvcPitch","rvcReady","chatSource","callSource","auxSource","localAsr","asrModel","asrPauseMs",
            "senseLanguage","qqVoice","qqVoiceReady","qqVoiceCaption","qqVoiceIssue","qqVoicePhase","qqVoiceLanguage","qqVoiceId",
            "qqTtsJa","qqTtsZh",
        };
        static readonly string[] RvcStats = { "rvcModel","rvcIndex","rvcIndexRate","rvcPitch","rvcReady" };

        void Display(string title, string detail)
        {
            connected = !NeedsConnection(state);
            title = title.Replace("Astra 正在",uiWordmark.Text+" 正在");
            Show(uiBindChoices,state == "chooseBot");
            if (state != "chooseBot") uiBindBot.Items.Clear();
            uiDetail.Text = uiConnectHint.Text = detail;
            Show(uiConnectGlyph,state != "qr");
            uiConnectTitle.Text = title;
            Show(uiSetupCompanion,In(state,"noKey","invalidProfile","paused"));
            uiSetupCompanion.Content = state == "paused" ? "管理伙伴" : "设置模型与密钥";
            Show(uiRepair,In(state,"badVault","badLogin","badScan","blocked","duplicateBot"));
            string qq = stats.S("qqState");
            bool pairing = In(state,"qr","refresh","pair","chooseBot");
            bool connecting = In(state,"loading","connecting","retry");
            uiHead.Text = !connected ? pairing ? "待绑定" : connecting ? "连接中" : "需处理" :
                qq == "online" ? "QQ 在线" : qq == "paused" ? "QQ 已暂停" : qq == "unbound" ? "已就绪" :
                qq == "retry" ? "QQ 重连中" : qq == "connecting" ? "QQ 连接中" : "QQ 离线";
            uiDot.Fill = ColorBrush(connected ? "#16AD7B" : pairing || connecting ? "#C6832B" : "#D04A5A");
            switch (state)
            {
                case "local": uiGreeting.Text = Greeting(Entry()); break;
                case "online": uiGreeting.Text = stats.B("waiting") ? "还等着你接话呢。" : Greeting(Entry()); break;
                case "answered": uiGreeting.Text = stats.B("temporary") ? "这回只带了近期对话。" : "回好啦。还有什么新鲜事？"; break;
                case "typing": uiGreeting.Text = detail.Split('。')[0]+"…"; break;
                case "thinking": uiGreeting.Text = "等一下，让我想想。"; break;
                case "searching": uiGreeting.Text = "我去翻翻最近的消息。"; break;
                case "viewing": uiGreeting.Text = "让我看看，这次又是什么图？"; break;
                case "biliReading": uiGreeting.Text = "我去翻翻 B 站。"; break;
                case "reading": uiGreeting.Text = "正读着呢，别催。"; break;
                case "retry": uiGreeting.Text = "网络开了个小差，正在重新连接。"; break;
                case "badLogin": uiGreeting.Text = "我还没连回 QQ。"; break;
                case "apiError": uiGreeting.Text = "先看一眼模型连接吧。"; break;
                case "speaking": uiGreeting.Text = "等一下，正在给你准备语音。"; break;
                case "considering": uiGreeting.Text = "在想今天跟你聊点什么。"; break;
                case "compressing": uiGreeting.Text = "旧星图有点多，我整理一下。"; break;
                case "sent": uiGreeting.Text = "刚给你发了消息，等你回我。"; break;
                case "qr": uiGreeting.Text = "用手机 QQ 扫一下，来找我。"; break;
                default: uiGreeting.Text = title; break;
            }
            if (tray != null)
            {
                var tip = "DragonBot · "+uiWordmark.Text+" · "+title;
                tray.Text = tip.Substring(0,Math.Min(63,tip.Length));
                trayStatus.Text = title;
            }
            if (!connected)
            {
                ResetPreferences();
                if (!In(state,"connecting","loading")) SourceLinks();
            }
            FitWorkArea();
            bool jump = In(state,"qr","pair","chooseBot","badScan","badLogin","badVault","failed","noKey","noNode","noDeps","memoryError","blocked");
            if ((jump && tab != "Companions") || (tab == "Usage" && !connected)) View("Home");
            else View(tab,false);
            if (Now >= feedbackUntil) ClearFeedback();
            SetAvailable();
        }

        void ReceiveState(Obj item)
        {
            string phase = item.S("type");
            switch (phase)
            {
                case "memoryResult": ReceiveMemory(item); return;
                case "phoneTunnel": ReceivePhone(item); return;
                case "avatarStudio": ReceiveStudio(item); return;
                case "rvcMenu":
                    if (pendingName != "refreshRvc" || !connected) return;
                    ResetPreferences();
                    stats.Merge(item.Pick(RvcStats));
                    updatingPickers = true;
                    try { SetRvcChoices(item.O("rvc")); } finally { updatingPickers = false; }
                    SyncCallOptions(true);
                    SetAvailable();
                    Feedback("已刷新，找到 "+uiRvcModel.Items.Count+" 个模型和 "+Math.Max(0,uiRvcIndex.Items.Count-1)+" 个索引");
                    WriteState(state);
                    return;
                case "qqSpeech":
                    stats["qqVoicePhase"] = item.S("phase");
                    UpdateQQVoiceHint();
                    WriteState(state);
                    return;
                case "callMenu": SetCallChoices(item); return;
                case "biliState": ReceiveBili(item); WriteState(state); return;
                case "desktopDeclined":
                    if (pendingDesktop != "") { pendingDesktop = ""; UpdateLiveButtons(); uiLiveFoot.Text = "请稍后再试"; }
                    return;
                case "liveStatus": ReceiveLive(item); WriteState(state); return;
                case "liveDelivery":
                    if (In(item.S("delivery"),"sent","unconfirmed","rejected","unavailable")) callDelivery = item.S("delivery");
                    if (!callDesktop && callPhase == "ready") uiLiveFoot.Text = item.S("delivery") == "sent" ?
                        "QQ 已接受邀请 · 也可以直接扫码" : "QQ 外链未确认 · 请直接扫码";
                    WriteState(state);
                    return;
                case "sources": SourceLinks(item.Rows("items")); return;
                case "preferenceError": RejectUpdate(item.S("reason")); return;
            }
            if (In(phase,"disconnected","failed","badLogin","memoryError") && (pendingDesktop != "" || LiveBusy))
                LiveView("failed",null,callDesktop || pendingDesktop != "");
            if (item.Has("calls"))
            {
                stats = item.Pick(StatNames);
                hasReport = true;
                SyncStats();
            }
            if (phase == "preferences") { PreferencesSaved(); return; }
            Show(uiQr,false);
            uiQr.Source = null;
            state = phase;
            switch (phase)
            {
                case "chooseBot": BotChoices(item.A("apps")); break;
                case "qr":
                    PaintQR(item.Strings("matrix"),uiQr);
                    Display("用手机 QQ 扫码","在手机上确认绑定 QQ 机器人。页面可能显示「第三方机器人」。二维码过期后会自动更新。");
                    break;
                case "pair": Display("确认你的 QQ 账号","用你的 QQ 私聊机器人，发送「绑定 "+item.S("pin")+"」。不要把这条口令发到群里。"); break;
                case "pushError": Display("主动发送未获确认","已暂停主动聊天，私聊回复仍可用。请核对 QQ 权限后发 /主动 开。代码 "+item.S("code")); break;
                case "typing": Display("Astra 正在打字","已发送 "+item.S("done")+" / "+item.S("total")+" 条。你现在接话，她会停下来听你说。"); break;
                case "searching": Display("Astra 正在联网搜索","正在用 "+stats.S("searchEngine")+" 查公开资料。发 /搜索引擎 查看或切换。"); break;
                case "webError": Display("联网查询未完成","检查网络或 API 权限。状态码 "+item.S("http")+"（0 表示未取得响应）。"); break;
                case "answered":
                    if (item.B("temporary")) Display("已回复 · 临时缩短上下文","这次只带了近期对话，旧原文仍保存在本机。发 /上下文 查看详情。");
                    else Display("已回复 · 在线","发 /上下文 查看用量，发 /摘要 查看整理过的旧对话。");
                    break;
                case "apiError":
                    if (item.S("subscription") == "quota") Display("订阅额度暂时用完","请稍后再试，或在「伙伴管理」里切换聊天接口。");
                    else if (item.S("subscription") == "model") Display("订阅模型暂不可用","到「伙伴管理 → 模型与密钥」刷新模型，换一个或选「跟随 Codex」。");
                    else if (item.B("subscription")) Display("订阅请求未完成","请在「伙伴管理 → 模型与密钥」检查 Codex 登录状态和网络。");
                    else Display("模型请求未完成","请检查网络或 API 账单。状态码 "+item.S("http")+"（0 表示未取得响应）。");
                    break;
                case "invalidProfile":
                    if (bookFault) Display("无法读取伙伴配置","请切回原来的 Windows 账户。为了保留原数据，已暂停所有连接和保存。");
                    else Display("伙伴配置有误","请在「伙伴管理」检查模型、地址和人格设置。");
                    break;
                case "refresh": Display("正在刷新二维码","请稍等片刻。"); break;
                case "connecting": Display("正在连接 QQ","正在建立机器人长连接。"); break;
                case "retry": Display("正在重新连接","QQ 连接中断，程序会自动重试。"); break;
                case "online": Display("已连接 QQ","重启后会恢复最近的对话。发 /回忆 加主题搜索记忆，/记忆 查看全部。"); break;
                case "local": Display("伙伴已就绪","打开通话中心即可拨号。想在 QQ 私聊，可随时绑定机器人。"); break;
                case "memoryError": Display("无法读写加密记忆","已暂停聊天。请检查磁盘空间、Windows 账户和本机记忆文件后重新连接。"); break;
                case "considering": Display("Astra 正在想话题","她有时会选择保持安静。"); break;
                case "sent": Display("主动私聊已发出","QQ 已接受消息。收到你下一条普通私聊前，她不会再次主动发送。"); break;
                case "testSent": Display("主动私聊测试已发出","QQ 已接受测试消息。试发不计入每日额度，等你回一句再继续。"); break;
                case "browseBlocked": Display("QQ 拒收了网址","已暂停主动联网，其他消息照常。发 /主动联网 开 可恢复。"); break;
                case "biliReading": Display("正在看 B 站","正在查看视频简介、公开分镜和可用字幕。"); break;
                case "viewing": Display("Astra 正在看图","只处理你私聊发来的附件，图片不会存入长期记忆。"); break;
                case "pictureError": Display("图片没能打开","可以换成 JPG、PNG 或 GIF，从相册重新发送。"); break;
                case "speaking": Display("Astra 正在准备语音","正在本机为这条 QQ 回复合成语音。"); break;
                case "reading": Display("Astra 正在读资料","正在核对 Exa 返回的内容和原文。"); break;
                case "noSources": Display("暂时没有可核对的来源","未能取得有出处的结果。可以换个关键词再试。"); break;
                case "compressing": Display("Astra 正在整理旧对话","保留近期原话，整理更早的内容。摘要确认后才会替换旧记录。"); break;
                case "thinking": Display("Astra 正在思考","已收到你的私聊，正在等待模型返回。"); break;
                case "sendError": Display("QQ 回复失败","请尝试发送 /状态 检查连接。若仍然失败，请重新连接。"); break;
                case "noKey": Display("选择连接方式","可使用 ChatGPT 订阅或 API。打电话无需绑定 QQ，聊天也可以选本地模型。"); break;
                case "paused": Display("已暂停","在「伙伴管理」中开启这位伙伴，就能继续聊天。"); break;
                case "duplicateBot": Display("这个 QQ 机器人已有伙伴在用","原绑定没有变动。请重新扫码，选择另一个独立的 QQ 机器人。"); break;
                case "badLogin": Display("QQ 登录失败","检查网络后重新连接。若原凭据已失效，请重新扫码。"); break;
                case "badScan": Display("暂时无法取得二维码","请确认能连接 q.qq.com，稍后点击重新扫码。"); break;
                case "blocked": Display("QQ 拒绝连接","请在 QQ 开放平台检查机器人是否已上线或处于沙箱模式。"); break;
                case "badVault": Display("无法读取原绑定","请用原来的 Windows 账户打开，或点击重新扫码绑定。"); break;
                case "noDeps": Display("尚未安装依赖","请运行「安装环境.cmd」，完成后再打开 DragonBot.exe。"); break;
                case "noNode": Display("未找到 Node.js","请运行「安装环境.cmd」配置 Node.js 22 或更新版本，再打开 DragonBot.exe。"); break;
                default: Display("连接已停止","点击重新连接即可重试。"); break;
            }
            if (allowAutoOpen && !probe && !window.IsVisible && In(phase,"qr","pair","chooseBot","noKey","badLogin","badScan","badVault",
                "blocked","failed","memoryError","noNode","noDeps","disconnected")) ShowPanel();
            WriteState(phase);
            if (replaying || !In(phase,"online","local")) return;
            if (biliOnce && activeId == "astra")
            {
                biliOnce = false;
                View("Bili");
                ShowPanel();
                SendBili("login");
            }
            var match = Regex.Match(voiceOnce,@"\AttsZh:([a-z][a-z0-9_-]{0,30})\z");
            if (initialCompanion == activeId && match.Success)
            {
                string choice = match.Groups[1].Value;
                voiceOnce = "";
                if (Voices("zh").Any(v => v.S("id") == choice)) Preference("ttsZh",choice);
            }
            else if (voiceOnce != "" && activeId == "astra")
            {
                string choice = voiceOnce;
                voiceOnce = "";
                if (Regex.IsMatch(choice,@"\A[a-z]+\z") && nativeChoices.Any(v => v.S("id") == choice))
                    Preference("voiceChoice",choice);
            }
        }

        void ClearBridgeDisplay()
        {
            StopPreview();
            if (importPanel != null) CloseImport(true);
            if (tab == "Memory") { ClearMemory(); View("Home"); }
            speechEngines = new Obj();
            phoneAction = "";
            phoneMenu = null;
            phoneLoading = true;
            try
            {
                uiPhoneToken.Clear();
                SetField(uiPhoneHost,"");
                uiPhoneQuick.IsChecked = true;
                uiPhonePort.Text = "5201";
                uiPhoneExternal.IsChecked = false;
                PhoneNotice("");
            }
            finally { phoneLoading = false; }
            ReceiveBili(J("phase","idle","signed",false));
            StopSample();
            ClearNative();
            updatingPickers = true;
            try
            {
                SetVoiceCatalog(new Obj[0]);
                uiCaptionModel.Items.Clear();
                uiAsrModel.Items.Clear();
                uiSenseLanguage.SelectedIndex = -1;
                uiQQVoicePicker.Items.Clear();
                Show(uiQQVoiceEmpty,true);
            }
            finally { updatingPickers = false; }
            LiveView("idle");
            SourceLinks();
            pendingDesktop = "";
            avatarRequestUntil = DateTime.MinValue;
        }

        void InitializeBridgeDisplay()
        {
            ClearBridgeDisplay();
            Show(uiWarning,false);
            ResetPreferences();
            hasReport = false;
            timeRanges = new Obj();
            foreach (var box in numberInputs) box.Text = "";
            SetRvcChoices(new Obj());
            UpdateRvcHint();
            feedbackUntil = DateTime.MinValue;
            syncSwitches = true;
            try
            {
                foreach (var toggle in preferences) toggle.IsChecked = false;
                uiQQVoice.IsChecked = false;
                uiQQVoiceCaption.IsChecked = true;
                uiQQVoiceJa.IsChecked = true;
            }
            finally { syncSwitches = false; }
            uiQQVoiceHint.Text = "连接后可设置 QQ 语音回复";
            uiQQVoiceCaptionHint.Text = "语音后另发一条中文消息";
            uiQQVoiceHint.Foreground = Resource("Muted");
            uiBrowseHint.Text = uiEngineHint.Text = "连接后可用";
            Show(uiQr,false);
            stats = EmptyStats();
            WriteState("loading");
            Display("正在启动","正在准备通话和记忆…");
        }

        static bool PublicSource(Uri uri)
        {
            return uri != null && uri.IsAbsoluteUri && In(uri.Scheme,"http","https") && !uri.IsLoopback &&
                uri.IsDefaultPort && uri.UserInfo == "" && uri.HostNameType == UriHostNameType.Dns &&
                uri.Host.Contains(".") && !Regex.IsMatch(uri.Host,@"(?i)(^|\.)(localhost|local|lan|internal|home|onion|intranet|invalid)\.?$");
        }

        void SourceLinks(params Obj[] links)
        {
            uiSources.Children.Clear();
            int count = 0;
            foreach (var entry in links)
            {
                if (count >= 3) break;
                Uri uri;
                if (!Uri.TryCreate(entry.S("url"),UriKind.Absolute,out uri) || !PublicSource(uri)) continue;
                if (++count == 1) uiSources.Children.Add(new TextBlock { Text = "最近的搜索来源  ·  点击打开原文", FontSize = 13,
                    Foreground = ColorBrush("#536481"), Margin = new Thickness(0,0,0,4) });
                var button = new Button {
                    Style = (Style)window.FindResource("Tool"), HorizontalContentAlignment = HorizontalAlignment.Stretch,
                    Background = ColorBrush("#F0F5FF"), BorderThickness = new Thickness(0), Padding = new Thickness(10,8,10,8),
                    Margin = new Thickness(0,3,0,0), Cursor = Cursors.Hand, ToolTip = uri.AbsoluteUri,
                    Content = new TextBlock { Text = uri.IdnHost + "  ·  " + entry.S("title"), TextTrimming = TextTrimming.CharacterEllipsis,
                        FontSize = 13, Foreground = ColorBrush("#3859BA") }
                };
                button.Click += delegate
                {
                    if (!PublicSource(uri)) return;
                    try { host.OpenBrowser(uri.AbsoluteUri); }
                    catch { uiWarning.Text = "未能用默认浏览器打开来源。"; Show(uiWarning,true); }
                };
                uiSources.Children.Add(button);
            }
            Show(uiSourceCard,count > 0);
            Show(uiGoLinks,count > 0);
        }
    }
}
