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
        Obj[] voiceClips = new Obj[0];
        Obj speechEngines = new Obj();
        bool centerSync, syncQQPicker;

        void SetVoiceCatalog(IEnumerable<Obj> clips)
        {
            voiceClips = clips.Where(v => Regex.IsMatch(v.S("id"),@"\A[a-z][a-z0-9_-]{0,30}\z")
                && Regex.IsMatch(v.S("sha256"),@"\A[a-fA-F0-9]{64}\z") && In(v.S("language"),"","zh","ja")).ToArray();
        }
        IEnumerable<Obj> Voices(string language)
        {
            return voiceClips.Where(v => !v.B("language") || v.S("language") == language);
        }
        string VoiceName(string key)
        {
            var match = Voices(key == "ttsZh" ? "zh" : "ja").FirstOrDefault(v => v.S("id") == EditorText(key));
            return match == null ? "" : match.S("name");
        }
        void CenterChoices(ComboBox box, IEnumerable<Obj> source, string selected)
        {
            // Unrelated status messages must leave an open dropdown and its focus intact.
            var items = source.ToArray();
            if (box.Items.Count != items.Length || box.Items.Cast<ComboBoxItem>()
                .Where((opt,i) => (string)opt.Tag != items[i].S("id") || (string)opt.Content != items[i].S("name")).Any())
            {
                box.Items.Clear();
                foreach (var item in items) AddVoiceOption(box,item.S("id"),item.S("name"));
            }
            if (box.Items.Count == 0) box.SelectedValue = null;
            else if (Tag(box) != selected) SelectTag(box,selected);
            box.ToolTip = box.SelectedIndex < 0 ? "" : ((ComboBoxItem)box.SelectedItem).Content;
        }
        static string VoiceModel(Obj clip, string language)
        {
            return (clip ?? new Obj()).O("ttsModels").Or(language, language == "ja" ? "irodori" : "voxcpm");
        }
        static string VoiceModelName(string model)
        {
            return model == "irodori" ? "Irodori" : model == "voxcpm" ? "VoxCPM 2" : model == "breeze" ? "Breeze TTS 2" : "本机配音";
        }
        string SelectedModel(string voiceId, string language)
        {
            return VoiceModel(voiceClips.FirstOrDefault(v => v.S("id") == voiceId),language);
        }
        bool HasModel(string voiceId, string language)
        {
            return speechEngines.Get("models") == null ? speechEngines.B(language) :
                speechEngines.O("models").B(SelectedModel(voiceId,language));
        }
        static readonly Obj[] asrChoices = {
            J("id","sensevoice","engine","asr","name","SenseVoice","label","SenseVoice · CPU","install",10,"hint","识别速度快，适合日常通话。"),
            J("id","qwen3-asr-0.6b-int8","engine","qwenAsr","name","Qwen3-ASR","label","Qwen3-ASR 0.6B INT8 · CPU","install",4,
                "hint","只用 CPU，不占显存。开口前可能要多等一会儿。")
        };
        void SetAsrChoices()
        {
            uiAsrModel.Items.Clear();
            foreach (var choice in asrChoices)
            {
                if (speechEngines.B(choice.S("engine")))
                    AddChoice(uiAsrModel,choice.S("id"),choice.S("label"),choice.S("hint"));
                else
                {
                    string number = choice.S("install"), name = choice.S("name");
                    var item = AddChoice(uiAsrModel,choice.S("id"),name+" · 未安装（选 "+number+"）",
                        "在「安装环境.cmd」选 "+number+" 安装 "+name+"，完成后重启 DragonBot。");
                    item.IsEnabled = false;
                    item.Foreground = Resource("Muted");
                    ToolTipService.SetShowOnDisabled(item,true);
                }
            }
        }
        void SyncQQVoicePicker()
        {
            bool zh = stats.S("qqVoiceLanguage") == "zh";
            string key = zh ? "qqTtsZh" : "qqTtsJa", name = VoiceName(zh ? "ttsZh" : "ttsJa");
            var options = new[] { J("id","@call","name","跟随通话 · "+(name == "" ? "未配置" : name)) }.Concat(Voices(zh ? "zh" : "ja"));
            syncQQPicker = true;
            try
            {
                uiQQVoiceZh.IsChecked = zh;
                uiQQVoiceJa.IsChecked = !zh;
                uiQQVoicePicker.Tag = key;
                CenterChoices(uiQQVoicePicker,options,stats.S(key,"@call"));
                Show(uiQQVoiceEmpty,uiQQVoicePicker.SelectedIndex < 0);
                uiQQVoiceEmpty.Text = "原声线不可用，请重新选择";
            }
            finally { syncQQPicker = false; }
        }

        void SyncCenter(bool busy, bool canPreview)
        {
            if (centerSync) return;
            centerSync = true;
            try
            {
                string sound = EditorText("callSound");
                if (subscriptionCall && sound == "vc") sound = "native";
                string asrId = EditorText("asrModel");
                var asr = asrChoices.FirstOrDefault(v => v.S("id") == asrId) ?? asrChoices[0];
                Show(uiAsrSettings,localAsrCall);
                Show(uiSenseLanguageRow,localAsrCall && asrId == "sensevoice");
                Show(uiSoundNative,!localAsrCall);
                if (localAsrCall && !In(sound,"zh","ja"))
                    sound = VoiceName("ttsZh") != "" && HasModel(EditorText("ttsZh"),"zh") ? "zh" : "ja";
                bool api = !subscriptionCall && !localAsrCall;
                Show(uiSubscriptionSightOptions,!api);
                Show(uiSoundVc,api);
                Show(uiRvcSection,api);
                Show(uiJumpToRvc,api);
                Show(uiNativeSettings,api);
                Show(uiCaptionMethod,!localAsrCall && !fixedCaption);
                uiSoundNative.Content = subscriptionCall ? "订阅原声" : "原生";
                if (!In(sound,"ja","zh","native","vc")) sound = "ja";
                bool tts = In(sound,"ja","zh"), vc = sound == "vc";
                bool canChoose = connected && hasReport && !pendingUpdate.HasValue;
                uiCenterSounds.IsEnabled = canChoose;
                foreach (var option in uiCenterSounds.Children.OfType<RadioButton>()) option.IsChecked = sound == (string)option.Tag;
                Show(uiCenterRvcGroup,vc);
                Show(uiCenterImport,tts);
                uiCenterImport.IsEnabled = canChoose;
                Show(uiCenterTune,!tts && !subscriptionCall);
                Show(uiCenterListen,tts || !subscriptionCall);
                uiCenterTune.IsEnabled = connected && hasReport;
                uiCenterVoiceLabel.Text = sound == "ja" ? "日语声线" : sound == "zh" ? "中文声线" : vc ? "原声" : "原生声线";
                if (tts)
                {
                    string key = sound == "ja" ? "ttsJa" : "ttsZh";
                    uiCenterVoice.Tag = key;
                    CenterChoices(uiCenterVoice,Voices(sound),EditorText(key));
                    uiCenterVoice.IsEnabled = canChoose && !Working(state) && uiCenterVoice.Items.Count > 0;
                    uiCenterListen.IsEnabled = canPreview && uiCenterVoice.SelectedItem != null;
                    uiCenterListen.ToolTip = "播放本机参考音，合成时语气可能略有不同";
                }
                else if (subscriptionCall)
                {
                    uiCenterVoice.Tag = "subscription";
                    CenterChoices(uiCenterVoice,new[] {J("id","subscription","name","Codex 默认声线")},"subscription");
                    uiCenterVoice.IsEnabled = uiCenterListen.IsEnabled = false;
                }
                else
                {
                    uiCenterVoice.Tag = "voiceChoice";
                    CenterChoices(uiCenterVoice,nativeChoices,EditorText("voiceChoice"));
                    uiCenterVoice.IsEnabled = uiNativePicker.IsEnabled;
                    uiCenterListen.IsEnabled = vc ? uiNativeConvert.IsEnabled : uiVoiceSample.IsEnabled;
                    uiCenterListen.ToolTip = vc ? uiNativeConvert.ToolTip : uiVoiceSample.ToolTip;
                }
                if (sample == null || trialStream != null) uiCenterListenText.Text = SampleLabel();
                Show(uiCenterVoiceEmpty,uiCenterVoice.SelectedIndex < 0);
                CenterChoices(uiCenterRvc,uiRvcModel.Items.OfType<ComboBoxItem>().Select(v => J("id",v.Tag,"name",v.Content)),EditorText("rvcModel"));
                uiCenterRvc.IsEnabled = uiRvcModel.IsEnabled;
                Show(uiCenterRvcEmpty,uiCenterRvc.SelectedIndex < 0);
                uiCenterRvcEmpty.Text = uiRvcModelPlaceholder.Text;
                Show(uiLiveBadge,busy);
                bool notice = busy || In(callPhase,"expired","failed") || launchFailed || (hasReport && !stats.B("callAvailable",true));
                Show(uiCenterTrialBar,!busy && (tts || !subscriptionCall));
                Show(uiCenterTrial,tts);
                uiCenterTrialInfo.Margin = new Thickness(tts ? 10 : 0,0,0,0);
                bool hasEngine = tts && HasModel(Tag(uiCenterVoice),sound);
                string engineName = tts ? VoiceModelName(SelectedModel(Tag(uiCenterVoice),sound)) : "";
                uiCenterTrial.IsEnabled = trialStream != null || audition != null ||
                    (tts && !busy && uiCenterVoice.IsEnabled && uiCenterVoice.SelectedItem != null && hasEngine);
                UpdateTrialLabel();
                Show(uiLiveHint,notice);
                Show(uiCenterHint,!notice);
                uiCenterDescription.Text = notice ? (busy ? "当前通话" : callPhase == "expired" ? "邀请已过期" : "通话提示") :
                    localAsrCall ? asr.S("name")+" + "+localAsrLabel+"  ·  "+engineName :
                    subscriptionCall ? (tts ? "GPT-Live 订阅  ·  "+engineName : "GPT-Live 订阅") :
                    sound == "ja" ? "日语配音  ·  "+engineName : sound == "zh" ? "中文配音  ·  "+engineName : vc ? "实时变声  ·  RVC" : "原生对话  ·  GPT-Live";
                uiCenterHint.Text = localAsrCall && !speechEngines.B(asr.S("engine")) ?
                    "在「安装环境.cmd」选 "+asr.S("install")+" 安装 "+asr.S("name")+"，或到「通话设置」更换语音识别模型。" :
                    localAsrCall && uiCenterVoice.SelectedIndex < 0 ? "请选择已安装的本机配音，并为该语言选好声线。" :
                    tts && uiCenterVoice.SelectedIndex < 0 ? "请先导入参考音并配置本机合成组件。不可用时可在接听页选原生。" :
                    tts && !hasEngine ? "未安装 "+engineName+"，请在编辑声线中改选可用模型，或安装后重启。" :
                    vc && !stats.B("rvcReady") ? "请先在「调节变声」里配置可用模型。准备好之前，接听时会用原声。" :
                    subscriptionCall && !tts ? "沿用伙伴的人格和记忆。开启镜头或共享后按变化抽帧，看图会稍慢一些。" :
                    sound == "ja" ? "你说中文，她说日语，配中文字幕。" : sound == "zh" ? "用所选声线说中文，同步显示字幕。" :
                    vc ? "保留原生对话，替换音色。接听后可随时切回原声。" : "GPT-Live 直接听和说，语言随对话切换。你也可以在通话中开启变声。";
                if (callPhase == "idle") uiLiveTitle.Text = uiWordmark.Text;
            }
            finally { centerSync = false; }
        }

        void WireCenter()
        {
            foreach (var option in uiQQVoiceLanguages.Children.OfType<RadioButton>())
                option.Click += delegate
                {
                    if (syncQQPicker || !hasReport || !option.IsEnabled) return;
                    StopSample();
                    Preference("qqVoiceLanguage",option.Tag);
                };
            uiQQVoicePicker.SelectionChanged += delegate
            {
                if (syncQQPicker || updatingPickers || !hasReport || !uiQQVoicePicker.IsEnabled || uiQQVoicePicker.SelectedItem == null) return;
                StopSample();
                Preference((string)uiQQVoicePicker.Tag,Tag(uiQQVoicePicker));
            };
            uiQQVoiceImport.Click += delegate { OpenVoiceEditor(stats.S("qqVoiceId")); };
            foreach (var option in uiCenterSounds.Children.OfType<RadioButton>())
                option.Click += delegate
                {
                    if (centerSync || !option.IsEnabled || !hasReport) return;
                    StopSample();
                    Preference("callSound",option.Tag);
                };
            foreach (var box in new[] {uiCenterVoice,uiCenterRvc})
                box.SelectionChanged += delegate
                {
                    if (centerSync || !hasReport || !box.IsEnabled || box.SelectedItem == null) return;
                    StopSample();
                    Preference((string)box.Tag,Tag(box));
                };
            uiCenterListen.Click += delegate
            {
                if ((string)uiCenterVoice.Tag == "voiceChoice") StartNativeTrial(On(uiSoundVc) ? "vc" : "native");
                else PlayReference((string)uiCenterVoice.Tag);
            };
            uiCenterTune.Click += delegate { CallSection(uiNativeSettings); };
            uiCenterImport.Click += delegate { OpenVoiceEditor(Tag(uiCenterVoice)); };
            uiCenterRvcSettings.Click += delegate { CallSection(uiRvcSection); };
            uiCenterTrial.Click += delegate { StartLocalTrial(); };
            uiQQVoiceTrial.Click += delegate { StartLocalTrial(); };
        }
    }
}
