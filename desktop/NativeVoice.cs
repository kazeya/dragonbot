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
        Obj[] nativeChoices = new Obj[0];
        Obj nativeSaved, nativeRequest;
        DateTime nativeUntil;
        bool nativeSync, nativeChanged;
        string nativePlaying = "", nativeLastMode = "", nativeLastChoice = "", nativeTrialHint = "";
        const string ChineseExample = "你好呀，今天过得怎么样？想听你讲讲。";
        string NativeName(string key)
        {
            var choice = nativeChoices.FirstOrDefault(c => c.S("id") == key);
            return choice == null ? "未选择" : choice.S("title");
        }
        Obj NativeDraft()
        {
            string timing = On(uiNativeHigh) ? "high" : On(uiNativeLow) ? "low" : "medium";
            return J("gain",(int)uiNativeGain.Value,"eagerness",timing,"pace",(int)uiNativePace.Value,
                "pitch",(int)uiNativePitch.Value,"tone",Convert.ToString(uiNativeTone.SelectedValue),"style",uiNativeStyle.Text.Trim());
        }
        void SetNativeDraft(Obj preset)
        {
            bool old = nativeSync;
            nativeSync = true;
            try
            {
                uiNativeGain.Value = preset.I("gain");
                uiNativePitch.Value = preset.I("pitch");
                uiNativePace.Value = preset.I("pace");
                uiNativeTone.SelectedValue = preset.S("tone");
                uiNativeHigh.IsChecked = preset.S("eagerness") == "high";
                uiNativeMedium.IsChecked = preset.S("eagerness") == "medium";
                uiNativeLow.IsChecked = preset.S("eagerness") == "low";
                uiNativeStyle.Text = preset.S("style");
            }
            finally { nativeSync = old; }
            UpdateNativeValues();
        }
        void UpdateNativeValues()
        {
            if (nativeSync) return;
            var prefs = NativeDraft();
            uiNativeGainValue.Text = prefs.I("gain").ToString("+0;-0;0",CultureInfo.InvariantCulture)+" dB";
            uiNativePaceValue.Text = new[] {"舒缓","稍慢","自然","稍快","轻快"}[prefs.I("pace")+2];
            uiNativePitchValue.Text = new[] {"低沉","稍低","自然","稍高","明亮"}[prefs.I("pitch")+2];
            Show(uiNativeStyleHint,!prefs.B("style"));
            nativeChanged = nativeSaved != null && prefs.Keys.Any(k => prefs.S(k).Replace("\r","") != nativeSaved.S(k).Trim().Replace("\r",""));
            uiNativeApplied.Text = nativeChanged ? "参数待应用。可先试听，再决定是否保存。" : "选声线即保存。语气、语速和声调由提示词引导。";
            uiNativeApplied.Foreground = ColorBrush(nativeChanged ? "#7354B8" : "#686B83");
            UpdateNativeControls();
        }
        void SyncNativePicker()
        {
            if (nativeSync) return;
            nativeSync = true;
            try
            {
                string q = uiNativeSearch.Text.Trim(), choice = EditorText("voiceChoice");
                var items = nativeChoices.Where(c => (c.S("name")+" "+c.S("id")).IndexOf(q,StringComparison.OrdinalIgnoreCase) >= 0).ToArray();
                if (choice != nativeLastChoice)
                {
                    nativeLastChoice = choice;
                    nativeLastMode = nativeTrialHint = "";
                    if (uiNativeRemove.Tag != null && (string)uiNativeRemove.Tag != choice) CloseNativeDesign();
                }
                CenterChoices(uiNativePicker,items,choice);
                Show(uiNativePickerHint,uiNativePicker.SelectedIndex < 0);
                uiNativePickerHint.Text = q == "" ? "连接后选择声线" : items.Length == 0 ? "没有匹配项，当前音色不变" :
                    "展开选择，或按回车选用 "+items[0].S("title");
                uiNativeCount.Text = q != "" ? "找到 "+items.Length+" 条" : items.Length > 0 ? "共 "+items.Length+" 条" : "连接后载入";
                Show(uiNativeSearchHint,uiNativeSearch.Text == "");
                Show(uiNativeSearchClear,uiNativeSearch.Text != "");
                Show(uiNativeDetails,Regex.IsMatch(choice,@"\Av[a-f0-9]{16}\z"));
            }
            finally { nativeSync = false; }
        }
        void SetNativeMenu(Obj menu)
        {
            nativeChoices = menu.Rows("choices")
                .Where(v => Regex.IsMatch(v.S("key"),@"\A[a-z][a-z0-9_]{0,30}\z") && v.B("name") && v.B("group"))
                .Select(v => J("id",v.S("key"),"title",v.S("name"),"name",v.S("name")+"   ·   "+v.S("group"))).ToArray();
            bool load = !nativeChanged || (nativeRequest != null && nativeRequest.S("action") == "save") || nativeSaved == null;
            nativeSaved = menu.Get("tuning");
            if (load && nativeSaved != null) SetNativeDraft(nativeSaved);
            SyncNativePicker();
        }
        void ClearNative()
        {
            nativeRequest = nativeSaved = null;
            nativeChoices = new Obj[0];
            nativeChanged = false;
            nativeSync = true;
            try
            {
                uiNativePicker.Items.Clear();
                uiNativeSearch.Text = "";
                uiNativeLine.Text = ChineseExample;
                SetField(uiNativeStyle,"");
                Show(uiNativeDesignPanel,false);
                uiNativeRemove.Tag = null;
                Show(uiNativeDetails,false);
                ClearNativeFields();
                uiNativeCount.Text = "连接后载入";
                nativeTrialHint = nativePlaying = nativeLastChoice = nativeLastMode = "";
            }
            finally { nativeSync = false; }
        }
        void UpdateNativeTrial()
        {
            bool ours = sampleKind == "voiceChoice", playing = ours && trialStream != null, loading = ours && audition != null;
            bool active = playing || loading, vc = sampleLanguage == "vc";
            string label = loading ? "取消试听" : "停止播放";
            uiPreviewGlyph.Data = PlaybackIcon(active && !vc);
            uiPreviewText.Text = active && !vc ? label : "试听原生";
            uiNativeConvertGlyph.Data = PlaybackIcon(active && vc);
            uiNativeConvertText.Text = active && vc ? label : "试听变声";
            string info = loading ? audition.S("message") : playing ? nativePlaying :
                LiveBusy ? "结束通话或取消邀请后可试听。" : !stats.B("callAvailable",true) ? "请先在「伙伴管理」中设置 OpenAI 密钥。" :
                uiNativeLine.Text.Trim() == "" ? "先输入一句试听台词。" : nativeTrialHint != "" ? nativeTrialHint : "点击才生成，Live 按时长计费。可复用原声。";
            uiNativeTrialInfo.Text = info;
            Show(uiNativeFresh,!active && nativeLastMode != "");
            uiNativeFresh.IsEnabled = nativeLastMode == "vc" ? uiNativeConvert.IsEnabled : uiVoiceSample.IsEnabled;
            if ((string)uiCenterVoice.Tag == "voiceChoice")
            {
                uiCenterListenText.Text = SampleLabel();
                uiCenterGlyph.Data = PlaybackIcon(active);
                uiCenterTrialInfo.Text = info;
            }
        }
        void UpdateNativeControls()
        {
            bool online = connected && hasReport && nativeSaved != null && !subscriptionCall && !localAsrCall;
            bool free = online && !pendingUpdate.HasValue && nativeRequest == null && !Working(state);
            bool allow = free && !LiveBusy && stats.B("callAvailable") && uiNativeLine.Text.Trim() != "";
            bool held = sampleKind == "voiceChoice" && (audition != null || trialStream != null);
            uiNativePicker.IsEnabled = free;
            uiNativeControls.IsEnabled = online && nativeRequest == null;
            uiNativeSearch.IsEnabled = online;
            uiNativeDesignOpen.IsEnabled = uiNativeDetails.IsEnabled = uiNativeDesignPanel.IsEnabled = free;
            uiNativeDesignSubmit.IsEnabled = !LiveBusy && (On(uiNativeExisting) || stats.B("callAvailable"));
            uiNativeSave.IsEnabled = free && nativeChanged;
            uiVoiceSample.IsEnabled = allow || (held && sampleLanguage == "native");
            uiNativeConvert.IsEnabled = (allow && stats.B("rvcReady")) || (held && sampleLanguage == "vc");
            uiVoiceSample.ToolTip = "点击生成一段 GPT-Live 原声。新片段按时长计费，不开麦克风。";
            uiNativeConvert.ToolTip = stats.B("rvcReady") ? "原声经当前 RVC 模型转换 · 音高 "+stats.S("rvcPitch")+" 半音 · 索引 "+
                stats.S("rvcIndexRate")+"%" : "请先在「调节变声」中选择可用模型。";
            if ((string)uiCenterVoice.Tag == "voiceChoice")
                uiCenterListen.IsEnabled = On(uiSoundVc) ? uiNativeConvert.IsEnabled : uiVoiceSample.IsEnabled;
            UpdateNativeTrial();
        }
        void StopNativeIfPlaying()
        {
            if (nativeSync) return;
            nativeTrialHint = nativeLastMode = "";
            if (sampleKind == "voiceChoice" && (audition != null || trialStream != null)) StopSample();
        }
        void SetNativeChoice(string key)
        {
            if (key == "" || nativeSync || !uiNativePicker.IsEnabled) return;
            StopSample();
            nativeTrialHint = "";
            CloseNativeDesign();
            uiNativeSearch.Clear();
            Preference("voiceChoice",key);
            SyncNativePicker();
        }
        void SendNativeEdit(Obj request)
        {
            if (!connected || !Connected || nativeRequest != null || pendingUpdate.HasValue) return;
            StopSample();
            request["type"] = "nativeVoice";
            request["request"] = ++auditionSerial;
            nativeRequest = J("action",request.S("action"),"request",auditionSerial,"id",activeId,"worker",Active.Worker);
            nativeUntil = Now.AddSeconds(85);
            UpdateNativeControls();
            WriteState(state);
            try
            {
                Send(request);
                if (request.S("action") == "create") Feedback("正在创建项目声线，请稍候…");
            }
            catch
            {
                nativeRequest = null;
                UpdateNativeControls();
                WriteState(state);
                Feedback("无法连接到当前伙伴。",true);
            }
        }
        void WatchNative()
        {
            if (nativeRequest == null || Now <= nativeUntil) return;
            nativeRequest = null;
            WriteState(state);
            UpdateNativeControls();
            Feedback("操作超时。创建声线时请先检查项目中的记录，再决定是否重试。",true);
        }
        static string NativeProblem(string code)
        {
            string why;
            switch (code)
            {
                case "noKey": why = "请先为当前伙伴配置 OpenAI 密钥。"; break;
                case "invalid": why = "请检查文本、参数和长度，避免粘贴密钥或敏感信息。"; break;
                case "offline": why = "伙伴尚未连接。"; break;
                case "changed": why = "声音设置已变化，请重新选择后试听。"; break;
                case "rvcMissing": why = "请先在「调节变声」中选好可用的 RVC 模型。"; break;
                case "conversion": why = "本机变声失败，原声已暂存。请检查模型和显存。"; break;
                case "busy": why = "伙伴正在忙，请稍后重试。"; break;
                case "storage": why = "本机保存失败，请检查存储空间。"; break;
                case "silent": why = "Live 未返回清晰的声音，请试试更短的台词。"; break;
                case "cancelled": why = "试听已取消。"; break;
                case "auth": why = "OpenAI 密钥无效，请检查伙伴设置。"; break;
                case "denied": why = "OpenAI 拒绝了请求，请检查模型和声线权限。"; break;
                case "voice": why = "当前项目无法使用这条声线，请检查声线 ID 或更换音色。"; break;
                case "limit": why = "请检查 OpenAI 余额、项目额度和请求频率。"; break;
                case "network": why = "与 OpenAI 的连接中断或超时。"; break;
                case "design": why = "创建失败，请检查描述、示例台词和项目声线数量。"; break;
                case "duplicate": why = "名称或声线 ID 已存在，或当前伙伴已保存 100 条声线。"; break;
                default: why = "操作失败，请检查连接和配置。"; break;
            }
            return why;
        }

        void StartNativeTrial(string mode, bool fresh = false)
        {
            if (!In(mode,"native","vc") || !In(tab,"Live","LiveOptions")) return;
            if (sample != null || audition != null)
            {
                bool same = sampleKind == "voiceChoice" && mode == sampleLanguage;
                StopSample();
                if (same) return;
            }
            var button = mode == "vc" ? uiNativeConvert : uiVoiceSample;
            if (!button.IsEnabled || !connected || !Connected || !stats.B("voiceChoice") || pendingUpdate.HasValue ||
                nativeRequest != null || LiveBusy) return;
            sampleKind = "voiceChoice";
            sampleLanguage = mode;
            sampleChoice = stats.S("voiceChoice");
            nativeTrialHint = "";
            var payload = J("type","nativeVoice","request",++auditionSerial,"action","preview","mode",mode,
                "choice",sampleChoice,"tuning",NativeDraft(),"text",uiNativeLine.Text.Trim(),"confirmed",false);
            if (fresh) payload["fresh"] = true;
            if (mode == "vc") payload["rvc"] = stats.Pick("rvcModel","rvcIndex","rvcIndexRate","rvcPitch");
            audition = J("native",true,"request",auditionSerial,"id",activeId,"worker",Active.Worker,"tab",tab,
                "payload",payload,"message","正在检查本次试听…");
            auditionUntil = Now.AddSeconds(105);
            UpdateNativeTrial();
            WriteState(state);
            try { Send(payload); }
            catch { StopSample(); Feedback("试听未能启动，请检查连接。",true); }
        }
        void ReceiveNativeProgress(Obj item)
        {
            var job = audition;
            if (!MatchesJob(job,item) || !job.B("native")) return;
            switch (item.S("stage"))
            {
                case "connecting": job["message"] = "正在连接 GPT-Live…"; break;
                case "speaking": job["message"] = "正在生成原声…"; break;
                case "converting": job["message"] = "正在本机变声，首次加载可能稍慢…"; break;
                default: job["message"] = "正在准备试听…"; break;
            }
            UpdateNativeTrial();
        }
        bool ConfirmGeneration(Obj request)
        {
            string label = request.S("mode") == "vc" ? "将使用本机模型变声。" : "";
            return Ask("用 "+NativeName(request.S("choice"))+" 生成一段新试听？"+label+"\n\n「"+request.S("text")+
                "」\n\n将试听台词和声音设置发送给 OpenAI。GPT-Live 按时长计费，最多生成约 12 秒。不开麦克风，不发送聊天记录。"+
                "\n\n相同设置和台词可在本次连接中复用，命中缓存时不再计费。","生成试听");
        }
        void ReceiveNativeTrial(Obj item, Obj job)
        {
            if (tab != job.S("tab") || !connected || LiveBusy) { StopSample(); return; }
            var payload = job.O("payload");
            if (item.S("result") == "confirm" && !payload.B("confirmed"))
            {
                bool approved = ConfirmGeneration(payload);
                // A modal dialog pumps WPF messages. Re-check ownership and call state on return.
                if (job != audition) return;
                if (!approved || tab != job.S("tab") || !connected || !MatchesJob(job,item) || LiveBusy)
                {
                    StopSample();
                    return;
                }
                payload["confirmed"] = true;
                auditionUntil = Now.AddSeconds(105);
                try { Send(payload); }
                catch { StopSample(); Feedback("无法连接到当前伙伴。",true); }
                return;
            }
            if (item.S("result") != "ok")
            {
                // A terminal reply already closed the job. Do not send an
                // unscoped cancel that could affect the following request.
                audition = null;
                WriteState(state);
                nativeTrialHint = NativeProblem(item.S("result"));
                StopSample();
                Feedback(nativeTrialHint,item.S("result") != "cancelled");
                return;
            }
            nativeLastMode = payload.S("mode");
            nativePlaying = "正在播放"+(nativeLastMode == "vc" ? "变声" : "原声")+
                (item.B("cached") ? " · 复用原声，未调用 Live" : " · 已生成新原声");
            nativeTrialHint = "原声已暂存。重播不再计费。";
            ReceiveAudition(item);
        }

        void SyncNativeDesign()
        {
            bool link = On(uiNativeExisting), manage = uiNativeRemove.Tag != null;
            Show(uiNativePromptBox,!link);
            Show(uiNativeIdBox,link);
            Show(uiNativeRemove,manage);
            uiNativeName.IsReadOnly = manage && link;
            uiNativeId.IsReadOnly = manage;
            Show(uiNativeDesignSubmit,!manage || !link);
            uiNativeDesignSubmit.Content = link ? "添加并选用" : "创建并选用";
            uiNativeDesignNote.Text = manage && link ? "可复制 ID。移除只影响当前伙伴，OpenAI 项目中仍保留声线。" :
                link ? "仅保存到当前伙伴。请使用同一 OpenAI 项目的 ID，首次试听时验证。" :
                manage ? "修改名称和描述后可创建一条新声线，原声线保留。" : "创建时将名称、描述与示例发送给 OpenAI，保存为项目声线。不会自动试听。";
            UpdateNativeControls();
        }
        void ShowNativeDesign(Obj record)
        {
            uiNativeRemove.Tag = record.V("key");
            SetField(uiNativeName,record.S("name"));
            SetField(uiNativePrompt,record.S("prompt"));
            SetField(uiNativeScriptHint,record.S("script"));
            SetField(uiNativeId,record.S("id"));
            uiNativeExisting.IsChecked = record.B("id");
            uiNativeNew.IsChecked = !record.B("id");
            Show(uiNativeDesignPanel,true);
            SyncNativeDesign();
            if (tab == "LiveOptions" && uiViewport.ActualHeight > 0) CallSection(uiNativeDesignPanel);
        }
        void ClearNativeFields()
        {
            foreach (var box in new[] {uiNativeName,uiNativePrompt,uiNativeScriptHint,uiNativeId}) SetField(box,"");
        }
        void CloseNativeDesign()
        {
            bool opened = uiNativeDesignPanel.Visibility == Visibility.Visible;
            Show(uiNativeDesignPanel,false);
            uiNativeRemove.Tag = null;
            ClearNativeFields();
            if (opened && tab == "LiveOptions" && uiViewport.ActualHeight > 0) CallSection(uiNativeSettings);
        }
        void ReceiveNativeResult(Obj item)
        {
            var job = audition;
            if (MatchesJob(job,item) && job.B("native")) { ReceiveNativeTrial(item,job); return; }
            var op = nativeRequest;
            if (!MatchesJob(op,item)) return;
            nativeRequest = null;
            WriteState(state);
            UpdateLiveButtons();
            string action = op.S("action");
            if (item.S("result") != "ok")
            {
                string why = NativeProblem(item.S("result"));
                if (item.B("recovery"))
                {
                    ShowNativeDesign(J("name",uiNativeName.Text,"id",item.S("recovery")));
                    uiNativeDesignNote.Text = "项目声线已创建，本机保存失败。请复制 ID，稍后重新添加。";
                }
                else if (action == "create" && item.S("result") == "network") why += " 请先检查项目中的记录，避免重复创建。";
                Feedback(why,true);
                return;
            }
            if (action == "detail") { ShowNativeDesign(item.O("record")); return; }
            if (action == "save") { Feedback("原声参数已应用，下次通话生效。"); return; }
            CloseNativeDesign();
            uiNativeSearch.Clear();
            nativeTrialHint = "";
            SyncNativePicker();
            Feedback(action == "create" ? "项目声线已创建并选用。" : action == "link" ? "已选用此声线，可点击试听验证。" :
                "已从当前伙伴移除，项目中的声线仍保留。");
        }
        void SubmitNativeDesign()
        {
            var req = J("name",uiNativeName.Text.Trim(),"confirmed",true);
            if (!req.B("name")) { Feedback("请为声线取个名字。",true); return; }
            if (On(uiNativeExisting))
            {
                req["action"] = "link";
                req["voiceId"] = uiNativeId.Text.Trim();
                if (!Regex.IsMatch(req.S("voiceId"),@"\Avoice[_-][a-zA-Z0-9_-]{8,160}\z"))
                { Feedback("请填写完整的 OpenAI 声线 ID。",true); return; }
            }
            else
            {
                req["action"] = "create";
                req["prompt"] = uiNativePrompt.Text.Trim();
                req["script"] = uiNativeScriptHint.Text.Trim();
                if (!req.B("prompt")) { Feedback("请描述想要的声音。",true); return; }
                var owner = Active.Worker;
                if (!Ask("将声线名称、描述和示例台词发给 OpenAI 并创建「"+req.S("name")+"」？声线保存在项目中，占用一条名额。不会自动生成试听。",
                    "创建项目声线") || owner != Active.Worker) return;
            }
            SendNativeEdit(req);
        }
        void UpdateNativeDraft()
        {
            if (nativeSync) return;
            StopNativeIfPlaying();
            UpdateNativeValues();
        }
        void WireNative()
        {
            uiNativePicker.SelectionChanged += delegate { if (uiNativePicker.SelectedItem != null) SetNativeChoice(Tag(uiNativePicker)); };
            uiNativeSearch.TextChanged += delegate { SyncNativePicker(); };
            uiNativeSearchClear.Click += delegate { uiNativeSearch.Clear(); };
            uiNativeSearch.KeyDown += delegate(object sender, KeyEventArgs e)
            {
                if (e.Key != Key.Return || uiNativePicker.Items.Count == 0) return;
                e.Handled = true;
                SetNativeChoice((string)((ComboBoxItem)uiNativePicker.Items[0]).Tag);
            };
            foreach (var dial in new[] {uiNativeGain,uiNativePitch,uiNativePace}) dial.ValueChanged += delegate { UpdateNativeDraft(); };
            foreach (var opt in uiNativeTiming.Children.OfType<RadioButton>()) opt.Click += delegate { UpdateNativeDraft(); };
            uiNativeTone.SelectionChanged += delegate { UpdateNativeDraft(); };
            uiNativeStyle.TextChanged += delegate { UpdateNativeDraft(); };
            uiNativeReset.Click += delegate
            {
                StopNativeIfPlaying();
                SetNativeDraft(J("gain",0,"eagerness","medium","pace",0,"pitch",0,"tone","auto","style",""));
            };
            uiNativeSave.Click += delegate { SendNativeEdit(J("action","save","tuning",NativeDraft())); };
            uiNativeZh.Click += delegate { uiNativeLine.Text = ChineseExample; };
            uiNativeJa.Click += delegate { uiNativeLine.Text = "おかえり。今日はどんな一日だった？ゆっくり聞かせてね。"; };
            uiNativeEn.Click += delegate { uiNativeLine.Text = "Hey, welcome back. How was your day? Tell me all about it."; };
            uiNativeLine.TextChanged += delegate { if (!nativeSync) { StopNativeIfPlaying(); UpdateNativeControls(); } };
            uiVoiceSample.Click += delegate { StartNativeTrial("native"); };
            uiNativeConvert.Click += delegate { StartNativeTrial("vc"); };
            uiNativeFresh.Click += delegate { StartNativeTrial(nativeLastMode,true); };
            uiNativeRvcLink.Click += delegate { CallSection(uiRvcSection); };
            uiNativeDesignOpen.Click += delegate { ShowNativeDesign(new Obj()); };
            uiNativeDetails.Click += delegate { SendNativeEdit(J("action","detail","choice",stats.S("voiceChoice"))); };
            uiNativeNew.Click += delegate { SyncNativeDesign(); };
            uiNativeExisting.Click += delegate { SyncNativeDesign(); };
            uiNativeDesignClose.Click += delegate { CloseNativeDesign(); };
            uiNativeDesignSubmit.Click += delegate { SubmitNativeDesign(); };
            uiNativeRemove.Click += delegate
            {
                var chosen = uiNativeRemove.Tag;
                var owner = Active.Worker;
                if (chosen == null || !Ask("从当前伙伴移除这条声线？已选中的声线会切回 Marin。项目中的声线仍保留，可通过 ID 重新添加。","移除声线")
                    || owner != Active.Worker) return;
                SendNativeEdit(J("action","remove","choice",chosen));
            };
        }
    }
}
