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
        void AddVoiceOption(ComboBox picker, string id, string name)
        {
            var option = AddChoice(picker,id,name,name);
            option.ContentTemplate = (DataTemplate)window.FindResource("RvcChoiceName");
            System.Windows.Automation.AutomationProperties.SetName(option,name);
        }
        void SetRvcChoices(Obj catalog)
        {
            uiRvcModel.Items.Clear();
            uiRvcIndex.Items.Clear();
            AddVoiceOption(uiRvcIndex,"none","关闭");
            foreach (var group in new[] {"models","indices"})
                foreach (var entry in catalog.Rows(group))
                    if (Regex.IsMatch(entry.S("id"), group == "models" ? @"\Am[0-9a-f]{16}\z" : @"\Ai[0-9a-f]{16}\z")
                        && !string.IsNullOrWhiteSpace(entry.V("name") as string))
                        AddVoiceOption(group == "models" ? uiRvcModel : uiRvcIndex,entry.S("id"),entry.S("name"));
        }
        void RefreshRvc()
        {
            if (!uiRefreshRvc.IsEnabled || pendingUpdate.HasValue || !Connected) return;
            try
            {
                pendingName = "refreshRvc";
                pendingUpdate = Now.AddSeconds(12);
                SetAvailable();
                Send(J("type","refreshRvc"));
            }
            catch { RejectUpdate("unavailable"); }
        }
        void SetCallChoices(Obj menu)
        {
            speechEngines = menu.O("engines");
            updatingPickers = true;
            try
            {
                SetRvcChoices(menu.O("rvc"));
                timeRanges.Clear();
                foreach (var box in timeInputs)
                {
                    string key = (string)box.Tag;
                    var range = menu.O("ranges").O(key);
                    if (range.V("min") == null || range.V("max") == null) continue;
                    timeRanges[key] = range;
                    string help = range.S("min")+"–"+range.S("max");
                    if (key.StartsWith("sight",StringComparison.Ordinal)) help = uiSightScope.Text+" "+help+" 秒";
                    System.Windows.Automation.AutomationProperties.SetHelpText(box,help);
                }
                uiCaptionModel.Items.Clear();
                foreach (var entry in menu.Rows("captionModels"))
                    AddChoice(uiCaptionModel,entry.S("id"),entry.S("name"),entry.S("hint"));
                SetAsrChoices();
                SetVoiceCatalog(menu.Rows("voices"));
            }
            finally { updatingPickers = false; }
            if (hasReport) SyncCallOptions();
            SetAvailable();
        }
        void UpdateRvcHint()
        {
            var model = uiRvcModel.SelectedItem as ComboBoxItem;
            bool any = uiRvcModel.Items.Count > 0, ready = stats.B("rvcReady");
            if (model == null) { uiRvcIndexRate.Clear(); uiRvcPitch.Clear(); }
            Show(uiRvcModelPlaceholder,model == null);
            uiRvcModelPlaceholder.Text = any ? "请选择变声模型" : "尚无可用模型";
            uiRvcSummary.Text = model == null ? "" : (string)model.Content;
            uiRvcStatus.Text = !any ? "未配置" : model == null ? "待选择" : ready ? "可用" : "暂不可用";
            uiRvcHint.Text = !any ? "在本机添加 RVC 模型后，点「刷新列表」即可选择。" :
                model != null && !ready ? "请检查变声组件和模型。若索引不兼容，可更换或关闭索引。" : "沿用上方的原生声线和人格，只改变音色。";
            uiRvcRateHint.Text = uiRvcIndex.SelectedIndex <= 0 ? "选定索引后即可调整强度。" : stats.I("rvcIndexRate") == 0 ?
                "已保留索引。填入大于 0 的数值即可启用。" : "数值越高，越多地参考索引音色。填 0 关闭检索。";
        }
        void UpdateQQVoiceHint()
        {
            string id = stats.S("qqVoiceId"), code = stats.S("qqVoiceLanguage"), lang = code == "zh" ? "中文" : "日语";
            string engine = VoiceModelName(SelectedModel(id,code));
            bool ready = stats.B("qqVoiceReady"), active = stats.B("qqVoice") && ready;
            string issue = active ? stats.S("qqVoiceIssue") : "", phase = active ? stats.S("qqVoicePhase") : "";
            uiQQVoiceHint.Text = phase == "paused" ? (audition != null ? "正在合成试听，QQ 语音回复会优先处理。" : "通话期间先用文字回复，挂断后自动恢复。") :
                phase == "loading" ? "正在加载"+lang+"声线，首次准备会稍久一点。" : phase == "failed" ? "本机声线加载失败，下次回复时会重试。" :
                issue == "speech" ? "语音合成失败，已改用文字。" : In(issue,"upload","rejected") ? "QQ 未接收语音，已改用文字。" :
                phase == "ready" ? engine+" 已就绪，简短私聊用"+lang+"语音回复。" : ready ? "用"+lang+"语音回复短消息，开启后 "+engine+" 常驻显存。" :
                !HasModel(id,code) ? "本机尚未配置 "+engine+"，暂用文字回复。" : "请选择或导入可用的"+lang+"声线，暂用文字回复。";
            uiQQVoiceCaptionHint.Text = lang == "中文" ? "语音后另发一条中文原文" : "语音后另发一条中文译文";
            bool warn = phase == "failed" || (!In(phase,"paused","loading") && In(issue,"speech","upload","rejected"));
            uiQQVoiceHint.Foreground = warn ? ColorBrush("#975814") : Resource("Muted");
        }
        static string CallSeconds(int seconds)
        {
            return seconds == 0 ? "不额外等待" : seconds >= 60 && seconds%60 == 0 ? seconds/60+" 分钟" : seconds+" 秒";
        }
        void SyncCallOptions(bool rvcOnly = false)
        {
            updatingPickers = true;
            try
            {
                if (!rvcOnly) uiTopicsEnabled.IsChecked = stats.B("topicsEnabled",true);
                foreach (var box in numberInputs)
                {
                    if (rvcOnly && box != uiRvcIndexRate && box != uiRvcPitch) continue;
                    if (!box.IsKeyboardFocused) box.Text = EditorText((string)box.Tag);
                }
                foreach (var picker in callPickers)
                {
                    if (rvcOnly && picker != uiRvcModel && picker != uiRvcIndex) continue;
                    var value = EditorText((string)picker.Tag);
                    if (picker.SelectedItem != null && Tag(picker) == value) continue;
                    if (!SelectTag(picker,value) && picker == uiRvcIndex && picker.Items.Count != 0) picker.SelectedIndex = 0;
                }
                UpdateRvcHint();
            }
            finally { updatingPickers = false; }
            if (rvcOnly) return;
            string camera = On(uiCameraOn) ? "手机默认开前摄" : On(uiCameraInvite) ? "仅视频邀请开前摄" : "手机默认关镜头";
            string record = On(uiRecordVideo) ? "自动录视频" : On(uiRecordAudio) ? "自动录音" : "不自动录制";
            uiLiveDefaults.Text = camera+"   ·   "+record;
            string native = subscriptionCall ? "GPT-Live 订阅" : NativeName(stats.S("voiceChoice"));
            SyncNativePicker();
            string zh = VoiceName("ttsZh"), ja = VoiceName("ttsJa");
            if (zh == "") zh = "未配置";
            if (ja == "") ja = "未配置";
            SyncQQVoicePicker();
            UpdateQQVoiceHint();
            var pair = "中文  "+zh+"   ·   日语  "+ja;
            uiLiveVoices.Text = localAsrCall ? "本地识别 + "+localAsrLabel+"   ·   "+pair : pair+"   ·   原生  "+native;
            uiTopicHint.Text = On(uiTopicsEnabled) ? "不开镜头也能接着聊，你没接话时她会慢下来。" : "默认关闭。通话中可随时打开。";
            string gap = stats.B("topicCooldown") ? "说完冷却 "+CallSeconds(stats.I("topicCooldown")) : "说完不额外等待";
            uiLivePacing.Text = !On(uiTopicsEnabled) ? "默认关闭，通话中可随时打开" :
                "安静 "+CallSeconds(stats.I("topicQuiet"))+" 后，判断至少间隔 "+CallSeconds(stats.I("topicInterval"))+"，"+gap;
        }
    }
}
