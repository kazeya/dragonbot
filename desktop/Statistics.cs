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
        static string Count(Obj data, string key)
        {
            return data.Has(key) ? data.L(key).ToString("N0",CultureInfo.InvariantCulture) : "—";
        }
        void UpdateMeter()
        {
            double fraction = stats.L("contextWindow") > 0 ? stats.D("estimatedHistory")/stats.D("contextWindow") : 0;
            uiFill.Width = Math.Round(uiMeter.ActualWidth*Math.Min(1,Math.Max(0,fraction)),1);
            uiHistoryPercent.Text = fraction > 0 && fraction < 0.001 ? "< 0.1%" : (fraction*100).ToString("0.#",CultureInfo.InvariantCulture)+"%";
        }
        void SyncStats()
        {
            var s = stats;
            Func<string,string> count = key => Count(s,key);
            string mode = s.S("webMode"), engine = s.S("searchEngine");
            bool online = s.S("qqState") == "online";
            uiTurns.Text = count("turns");
            uiNotes.Text = count("notes");
            uiMetricLabel.Text = online ? "今日主动" : "最长通话";
            uiPushed.Text = count(online ? "pushed" : "callMinutes");
            uiLimit.Text = online ? "/ "+s.S("pushLimit") : "";
            uiMetricUnit.Text = online ? "次" : "分钟";
            uiThirdMetric.ToolTip = online ? "本地时间今天已主动发出的次数与上限。" : "可以在通话设置中调整单次通话时间。";
            uiBiliEnable.IsChecked = s.B("biliEnabled");
            uiBiliShare.IsChecked = s.B("biliSharing");
            uiBiliReply.IsChecked = s.B("biliReplies");
            uiBiliPost.IsChecked = s.B("biliComments");
            uiProactive.IsChecked = s.B("proactive");
            uiMulti.IsChecked = s.B("multiReply");
            syncSwitches = true;
            try
            {
                uiQQVoice.IsChecked = s.B("qqVoice");
                uiQQVoiceCaption.IsChecked = s.B("qqVoiceCaption",true);
                uiTopicIdeas.IsChecked = Equals(s.V("topicIdeas"),true);
            }
            finally { syncSwitches = false; }
            uiBrowse.IsChecked = s.B("browsePreference",s.B("browseEnabled"));
            uiWebAuto.IsChecked = mode == "auto";
            uiWebManual.IsChecked = mode == "manual";
            uiWebOff.IsChecked = mode == "off";
            uiEngineExa.IsChecked = engine == "Exa";
            uiEngineOpen.IsChecked = engine == "OpenAI";
            if ((sample != null || audition != null) && (sampleChoice != s.S(sampleKind) ||
                (sampleKind == "qqVoiceId" && sampleLanguage != s.S("qqVoiceLanguage")))) StopSample();
            uiCameraOn.IsChecked = s.S("cameraMode","on") == "on";
            uiCameraInvite.IsChecked = s.S("cameraMode") == "invite";
            uiCameraOff.IsChecked = !On(uiCameraOn) && !On(uiCameraInvite);
            uiRecordOff.IsChecked = !In(s.S("autoRecord"),"audio","video");
            uiRecordAudio.IsChecked = s.S("autoRecord") == "audio";
            uiRecordVideo.IsChecked = s.S("autoRecord") == "video";
            SyncCallOptions();
            uiProactiveHint.Text = !s.B("proactive") ? "已暂停，只在你发消息时回复" : s.B("waiting") ?
                "正在等你回话，收到回复前不会追发" : "每天 09:00–23:00，没收到回复就不追发";
            uiMultiHint.Text = s.B("multiReply") ? "闲聊时可以分成 1–3 条发，你接话她就停" : "尽量合成一条回复，内容太长时才分条";
            uiWebHint.Text = mode == "off" ? "聊天搜索和主动联网都已暂停" : mode == "manual" ?
                "发 /搜索 加问题时才会使用 "+engine : "需要查新消息时，用 "+engine+" 搜索公开资料";
            uiEngineHint.Text = engine == "Exa" ? "只发送公开检索词和日期，想看链接可以问她" : "用 OpenAI 内置搜索，回复附原文链接，可能额外计费";
            uiTodayBrowse.Text = s.S("browsed")+" / "+s.S("browseLimit")+" 次";
            uiBrowseHint.Text = !s.B("proactive") ? "已随主动聊天暂停，保留当前选择" : mode != "auto" ?
                "切换到按需搜索后生效，保留当前选择" : !On(uiBrowse) ? "已关闭，主动聊天时不查网页" : "偶尔逛逛公开话题，今天已查 "+uiTodayBrowse.Text;
            uiHistorySize.Text = "历史约 "+count("estimatedHistory")+"  /  "+count("contextWindow")+" tokens";
            uiHistoryHint.Text = s.B("summaryFailed") ? "上次整理未成功，下次聊天时再试。早期原文仍保留在本机。" :
                "原话 "+count("contextChars")+" 字符   ·   输入约 "+count("contextTrigger")+" tokens 时整理旧对话   ·   已整理 "+s.S("compressions")+" 次";
            uiReplyCount.Text = count("handled")+" 轮  /  "+count("bubbles")+" 条";
            uiRequests.Text = count("calls")+" 次";
            uiTokenTotal.Text = count("tokens")+" tokens";
            uiTokenTotal.ToolTip = "本次连接累计输入 "+count("allInput")+" tokens，含字幕翻译。\n其中缓存命中 "+count("allCached")+
                "，缓存写入 "+count("allWritten")+"。\n实时通话按时长另外计费。";
            uiSearchCount.Text = count("searches")+" / "+count("webCalls")+" 次";
            uiExaCount.Text = count("exaCalls")+" 次";
            uiInput.Text = s.B("lastInput") ? count("lastInput")+" tokens" : "—";
            uiCached.Text = s.B("lastInput") ? count("lastCached")+" tokens" : "—";
            uiWritten.Text = s.B("lastInput") ? count("lastWritten")+" tokens" : "—";
            uiSummary.Text = count("summaryTurns")+" 轮";
            uiRetrieval.Text = s.S("retrieval");
            uiHits.Text = count("hits")+" 条";
            UpdateMeter();
        }
    }
}
