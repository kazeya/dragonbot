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
        readonly Obj rvcRanges = J("rvcIndexRate",J("min",0,"max",100,"unit","%"),"rvcPitch",J("min",-24,"max",24,"unit","半音"));
        Obj timeRanges = new Obj();
        TextBox[] timeInputs, numberInputs;
        ComboBox[] callPickers;
        ToggleButton[] preferences;
        bool syncSwitches, updatingPickers;
        DateTime? pendingUpdate;
        string pendingName = "";
        object pendingValue;
        readonly System.Collections.Specialized.OrderedDictionary queued = new System.Collections.Specialized.OrderedDictionary();

        void WirePreferences()
        {
            timeInputs = new[] {uiCallMinutes,uiInviteMinutes,uiAsrPauseMs,uiSightActive,uiSightIdle,uiTopicQuiet,uiTopicInterval,uiTopicCooldown};
            numberInputs = timeInputs.Concat(new[] {uiRvcIndexRate,uiRvcPitch}).ToArray();
            callPickers = new[] {uiCaptionModel,uiAsrModel,uiSenseLanguage,uiRvcModel,uiRvcIndex};
            preferences = new ToggleButton[] {uiProactive,uiMulti,uiWebAuto,uiWebManual,uiWebOff,uiEngineExa,uiEngineOpen,uiBrowse,
                uiCameraOn,uiCameraInvite,uiCameraOff,uiRecordOff,uiRecordAudio,uiRecordVideo,uiBiliEnable,uiBiliShare,uiBiliReply,uiBiliPost};
            uiMeter.SizeChanged += delegate { UpdateMeter(); };
            uiProactive.Click += delegate { Preference("proactive",On(uiProactive)); };
            uiBrowse.Click += delegate { Preference("browsePreference",On(uiBrowse)); };
            uiMulti.Click += delegate { Preference("multiReply",On(uiMulti)); };
            uiBiliEnable.Click += delegate { Preference("biliEnabled",On(uiBiliEnable)); };
            uiBiliShare.Click += delegate { Preference("biliSharing",On(uiBiliShare)); };
            uiBiliReply.Click += delegate { Preference("biliReplies",On(uiBiliReply)); };
            uiBiliPost.Click += delegate { Preference("biliComments",On(uiBiliPost)); };
            uiTopicsEnabled.Click += delegate { Preference("topicsEnabled",On(uiTopicsEnabled)); };
            // Automation peers can toggle IsChecked without generating a Click.
            foreach (var field in new[] {uiQQVoice,uiQQVoiceCaption,uiTopicIdeas})
            {
                var name = field == uiQQVoice ? "qqVoice" : field == uiQQVoiceCaption ? "qqVoiceCaption" : "topicIdeas";
                RoutedEventHandler handler = delegate
                {
                    if (!syncSwitches && hasReport && field.IsEnabled) Preference(name,On(field));
                };
                field.Checked += handler;
                field.Unchecked += handler;
            }
            uiWebAuto.Click += delegate { Preference("webMode","auto"); };
            uiWebManual.Click += delegate { Preference("webMode","manual"); };
            uiWebOff.Click += delegate { Preference("webMode","off"); };
            uiEngineExa.Click += delegate { Preference("searchEngine","Exa"); };
            uiEngineOpen.Click += delegate { Preference("searchEngine","OpenAI"); };
            uiCameraOn.Click += delegate { Preference("cameraMode","on"); };
            uiCameraInvite.Click += delegate { Preference("cameraMode","invite"); };
            uiCameraOff.Click += delegate { Preference("cameraMode","off"); };
            uiRecordOff.Click += delegate { Preference("autoRecord","off"); };
            uiRecordAudio.Click += delegate { Preference("autoRecord","audio"); };
            uiRecordVideo.Click += delegate { Preference("autoRecord","video"); };
            window.PreviewMouseDown += delegate
            {
                var current = Keyboard.FocusedElement as TextBox;
                if (current != null && numberInputs.Contains(current) && !current.IsMouseOver) Keyboard.ClearFocus();
            };
            foreach (var box in numberInputs)
            {
                box.PreviewMouseLeftButtonDown += (sender,e) => { if (!box.IsKeyboardFocused) { e.Handled = true; box.Focus(); } };
                box.GotKeyboardFocus += delegate { box.SelectAll(); };
                box.LostKeyboardFocus += delegate { SaveNumber(box); };
                box.PreviewKeyDown += (sender,e) =>
                {
                    if (e.Key == Key.Escape) { e.Handled = true; box.Text = EditorText((string)box.Tag); box.SelectAll(); }
                    if (e.Key == Key.Return) { e.Handled = true; SaveNumber(box); box.SelectAll(); }
                };
            }
            Func<bool> scroll = () => importPanel == null && tab == "LiveOptions" && !callPickers.Any(p => p.IsDropDownOpen)
                && !uiNativePicker.IsDropDownOpen && !uiNativeTone.IsDropDownOpen;
            window.PreviewMouseWheel += (sender,e) =>
            {
                if (!scroll()) return;
                e.Handled = true;
                uiViewport.ScrollToVerticalOffset(uiViewport.VerticalOffset-e.Delta*0.6);
            };
            window.PreviewKeyDown += (sender,e) =>
            {
                if (!scroll()) return;
                if (e.Key == Key.PageDown) { e.Handled = true; uiViewport.PageDown(); }
                if (e.Key == Key.PageUp) { e.Handled = true; uiViewport.PageUp(); }
            };
            foreach (var picker in callPickers) picker.SelectionChanged += delegate
            {
                if (updatingPickers || !hasReport || !picker.IsEnabled || picker.SelectedItem == null) return;
                if (picker == uiRvcModel || picker == uiRvcIndex) StopSample();
                Preference((string)picker.Tag,((FrameworkElement)picker.SelectedItem).Tag);
                if (queued.Contains(picker.Tag)) SetAvailable();
            };
        }

        void SetAvailable()
        {
            bool pending = pendingUpdate.HasValue;
            bool savingNumber = pending && (timeRanges.Has(pendingName) || rvcRanges.Has(pendingName));
            bool edit = connected && hasReport && (!pending || savingNumber) && !Working(state);
            foreach (var control in preferences) control.IsEnabled = edit;
            uiTopicsEnabled.IsEnabled = uiTopicIdeas.IsEnabled = edit;
            uiMemoryTab.IsEnabled = connected && hasReport;
            uiMemoryImport.IsEnabled = uiMemoryExport.IsEnabled = edit;
            uiEngineOpen.IsEnabled = edit && Entry().S("chatSource") == "api";
            uiOpenAvatarStudio.IsEnabled = connected;
            uiCaptionModel.IsEnabled = edit && !fixedCaption && uiCaptionModel.Items.Count > 0;
            uiAsrModel.IsEnabled = edit && localAsrCall && uiAsrModel.Items.Count > 0;
            uiSenseLanguage.IsEnabled = edit && localAsrCall && EditorText("asrModel") == "sensevoice";
            bool tune = edit && uiRvcModel.Items.Count > 0 && !queued.Contains("rvcModel") && !queued.Contains("rvcIndex");
            uiRvcModel.IsEnabled = tune;
            uiRvcPitch.IsEnabled = tune && uiRvcModel.SelectedIndex >= 0;
            uiRvcIndex.IsEnabled = uiRvcPitch.IsEnabled && uiRvcIndex.Items.Count > 1;
            uiRvcIndexRate.IsEnabled = uiRvcIndex.IsEnabled && uiRvcIndex.SelectedIndex > 0;
            uiRefreshRvc.IsEnabled = edit && !pending;
            uiRefreshRvcText.Text = pending && pendingName == "refreshRvc" ? "刷新中…" : "刷新列表";
            foreach (var box in timeInputs)
            {
                string key = (string)box.Tag;
                box.IsEnabled = edit && timeRanges.Has(key) && (key != "asrPauseMs" || localAsrCall) &&
                    (!key.StartsWith("sight") || subscriptionCall || localAsrCall) && (!key.StartsWith("topic") || On(uiTopicsEnabled));
            }
            uiBrowse.IsEnabled = edit && stats.B("proactive") && stats.S("webMode") == "auto";
            uiQQVoice.IsEnabled = edit && (stats.B("qqVoiceReady") || stats.B("qqVoice"));
            uiQQVoiceCaption.IsEnabled = edit && stats.B("qqVoice");
            uiQQVoiceLanguages.IsEnabled = edit && !pending;
            uiQQVoicePicker.IsEnabled = uiQQVoiceLanguages.IsEnabled && (uiQQVoicePicker.Items.Count > 1 ||
                (uiQQVoicePicker.Items.Count > 0 && uiQQVoicePicker.SelectedIndex < 0));
            uiQQVoiceImport.IsEnabled = connected && hasReport && !pending;
            uiUsageTab.IsEnabled = uiGoLinks.IsEnabled = connected;
            uiReconnect.IsEnabled = !In(state,"loading","connecting") && !pending;
            UpdateQQControls(edit);
            UpdateLiveButtons();
            UpdateBiliButtons();
        }

        object EditorValue(string key)
        {
            if (key == "captionModel" && fixedCaption) return "auto";
            if (queued.Contains(key)) return queued[key];
            if (pendingUpdate.HasValue && pendingName == key) return pendingValue;
            if (key == "asrModel") return stats.Or(key,"sensevoice");
            if (key == "senseLanguage") return stats.Or(key,"zh");
            if (key == "asrPauseMs") return stats.V(key,600);
            return stats.V(key);
        }
        string EditorText(string key) { return Convert.ToString(EditorValue(key),CultureInfo.InvariantCulture); }

        void SaveNumber(TextBox box)
        {
            string key = (string)box.Tag;
            var range = rvcRanges.Get(key) ?? timeRanges.Get(key);
            if (range == null || !hasReport) return;
            string old = EditorText(key);
            if (!box.IsEnabled || !connected) { box.Text = old; return; }
            string text = box.Text.Trim();
            bool pitch = key == "rvcPitch", decimalPoint = range.I("decimals") == 1;
            if (pitch) text = text.Replace('−','-').Replace('－','-').Replace('＋','+');
            if (decimalPoint || Regex.IsMatch(text,@"^[+-]?[0-9０-９]+$")) text = text.Normalize(NormalizationForm.FormKC);
            string rule = decimalPoint ? @"^[0-9]+(?:\.[0-9])?$" : pitch ? @"^[+-]?[0-9]+$" : @"^[0-9]+$";
            double value;
            if (!Regex.IsMatch(text,rule) || !double.TryParse(text,NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingSign,
                CultureInfo.InvariantCulture,out value) || value < range.D("min") || value > range.D("max"))
            {
                box.Text = old;
                var unit = range.Or("unit",In(key,"callMinutes","inviteMinutes") ? "分钟" : "秒");
                var label = System.Windows.Automation.AutomationProperties.GetName(box);
                Feedback("「"+label+"」请填 "+range.S("min")+" 到 "+range.S("max")+
                    (decimalPoint ? "，最多一位小数" : " 的整数")+"，已保留 "+old+" "+unit,true);
                return;
            }
            box.Text = value.ToString(CultureInfo.InvariantCulture);
            if (box.Text != old) Preference(key,decimalPoint ? (object)value : (int)value);
        }

        void Preference(string name, object value)
        {
            if (!connected || !Connected)
            {
                if (hasReport) SyncStats();
                return;
            }
            if (pendingUpdate.HasValue) { queued[name] = value; return; }
            if (Equals(stats.V(name),value) || (In(name,"sightActive","sightIdle") && stats.D(name) == Convert.ToDouble(value,CultureInfo.InvariantCulture))) return;
            try
            {
                pendingName = name;
                pendingValue = value;
                pendingUpdate = Now.AddSeconds(12);
                SetAvailable();
                Feedback("正在保存设置…");
                Send(J("type","preference","name",name,"value",value));
            }
            catch { RejectUpdate("unavailable"); }
        }

        void ResetPreferences()
        {
            pendingUpdate = null;
            pendingName = "";
            pendingValue = null;
            queued.Clear();
        }
        void RejectUpdate(string why)
        {
            var rejected = pendingName;
            ResetPreferences();
            foreach (var box in numberInputs) if ((string)box.Tag == rejected) box.Text = stats.S(rejected);
            if (hasReport) SyncStats();
            SetAvailable();
            Feedback(why == "busy" ? "她还在忙，等这条聊完再改吧。" : why == "storage" ? "本机未能保存设置，请检查磁盘。" :
                why == "timeout" ? "尚未确认保存，请重新连接后核对。" : "暂时改不了设置，请重新连接。",true);
        }
        void PreferencesSaved()
        {
            pendingUpdate = null;
            SetAvailable();
            if (pendingName == "voiceChoice") Feedback("声线已保存，下次原生通话生效");
            else if (pendingName == "cameraMode") Feedback("镜头设置已保存，下次打开通话邀请时生效");
            else if (pendingName == "autoRecord") Feedback("录制设置已保存，下次打开通话邀请时生效");
            else if (RvcStats.Contains(pendingName)) Feedback("变声设置已保存，下次新建通话时生效");
            else if (In(pendingName,"callMinutes","inviteMinutes","sightActive","sightIdle","topicsEnabled","topicIdeas",
                "topicQuiet","topicInterval","topicCooldown","callSound","captionModel","asrModel","asrPauseMs","senseLanguage","ttsZh","ttsJa"))
                Feedback("通话设置已保存，下次拨打时生效");
            else Feedback("设置已保存，下一条消息生效");
            pendingName = "";
            pendingValue = null;
            while (queued.Count > 0 && !pendingUpdate.HasValue)
            {
                string key = queued.Keys.Cast<string>().First();
                object value = queued[key];
                queued.RemoveAt(0);
                Preference(key,value);
            }
            WriteState(state);
        }
    }
}
