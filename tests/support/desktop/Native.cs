namespace DragonBot
{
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

    internal sealed partial class Panel
    {
        void Acknowledge(Obj change)
        {
            Check(change.S("type") == "preference" && change.S("name") == pendingName,"pending preference "+change.S("name"));
            var report = stats.Clone();
            report["type"] = "preferences";
            report[change.S("name")] = change.V("value");
            WorkerEvent(Active,report);
        }
        void NoCommands()
        {
            Check(!Active.Read.Wait(60),"unexpected request");
        }
        void CheckNative()
        {
            View("LiveOptions");
            var menu = menus.O("native").Clone();
            Check(nativeChoices.Length == 48 && uiNativePicker.Items.Count == 48,"built-in catalog");
            menu["choices"] = menu.Rows("choices").Concat(new[] {J("key","silver","name","银月","group","本机预设")}).ToArray();
            SetNativeMenu(menu);
            UpdateLiveButtons();
            Check(uiNativePicker.Items.Count == 49 && uiCenterVoice.Items.Count == 49 && Tag(uiNativePicker) == "bailin" && !uiNativeSave.IsEnabled,"catalog merge");
            uiNativeSearch.Text = "普通话";
            Check(uiNativePicker.Items.Count == 2,"language search");
            uiNativeSearch.Text = "nothing";
            Check(uiNativePicker.Items.Count == 0 && stats.S("voiceChoice") == "bailin","no matches");
            uiNativeSearch.Text = "Vesper";
            uiNativePicker.SelectedIndex = 0;
            var change = ReadPacket();
            Check(change.S("value") == "vesper","select by search");
            Acknowledge(change);
            Check(uiNativeSearch.Text == "" && stats.S("voiceChoice") == "vesper" && Tag(uiCenterVoice) == "vesper","picker synchronization");
            uiNativeGain.Value = -5;
            uiNativePace.Value = 1;
            uiNativeTone.SelectedValue = "calm";
            uiNativePitch.Value = -1;
            uiNativeStyle.Text = "微笑";
            uiNativeHigh.IsChecked = true;
            Click(uiNativeHigh);
            Click(uiNativeJa);
            SetNativeMenu(menu);
            Check(uiNativeSave.IsEnabled && uiNativeLine.Text.Contains("おかえり") && uiNativeStyle.Text == "微笑","unsaved tuning");
            NoCommands();
            Fit(1366,768);
            var layout = (FrameworkElement)window.Content;
            layout.Measure(new Size(window.Width,window.Height));
            layout.Arrange(new Rect(0,0,window.Width,window.Height));
            layout.UpdateLayout();
            Check(uiNativeSettings.ActualHeight+12 <= uiViewport.ViewportHeight && uiNativeSettings.ActualWidth > 0,"native controls fit");
            Click(uiVoiceSample);
            var p = ReadPacket();
            var tune = p.O("tuning");
            Check(p.S("action") == "preview" && p.S("mode") == "native" && !p.B("confirmed",true) &&
                p.S("choice") == "vesper" && tune.S("style") == "微笑" && tune.I("gain") == -5 && tune.S("eagerness") == "high" &&
                tune.I("pace") == 1 && tune.I("pitch") == -1 && tune.S("tone") == "calm" && p.S("text") == uiNativeLine.Text,"preview request");
            OS.Answer = false;
            ReceiveNativeResult(J("request",p.I("request"),"result","confirm"));
            Check(ReadPacket().S("action") == "cancel" && audition == null && OS.LastMessage.Contains("按时长计费"),"declined preview");
            Click(uiNativeConvert);
            var a = ReadPacket();
            Check(a.S("mode") == "vc" && a.O("rvc").I("rvcPitch") == -2 && !a.B("confirmed"),"RVC draft");
            OS.Answer = true;
            ReceiveNativeResult(J("request",a.I("request"),"result","confirm"));
            var b = ReadPacket();
            Check(b.B("confirmed") && b.I("request") == a.I("request") && b.S("mode") == "vc","confirmation");
            ReceiveNativeProgress(J("request",a.I("request"),"stage","converting"));
            Check(uiNativeTrialInfo.Text.Contains("本机变声"),"progress");
            uiNativePitch.Value = 1;
            Check(ReadPacket().S("action") == "cancel" && audition == null,"edit cancels generation");
            ReceiveNativeResult(J("request",a.I("request"),"result","ok","sound","stale"));
            Check(OS.Plays == 0,"late clip discarded");
            Click(uiNativeSave);
            var save = ReadPacket();
            Check(save.S("action") == "save" && save.O("tuning").I("pitch") == 1,"save tuning");
            menu["tuning"] = save.O("tuning");
            SetNativeMenu(menu);
            ReceiveNativeResult(J("request",save.I("request"),"result","ok"));
            Check(!nativeChanged && !uiNativeSave.IsEnabled,"applied draft");
            Click(uiNativeReset);
            Check(nativeChanged && uiNativeGain.Value == 0 && Tag(uiNativeTone) == "auto","reset");
            Click(uiNativeDesignOpen);
            Check(uiNativeDesignPanel.Visibility == Visibility.Visible,"design panel");
            uiNativeExisting.IsChecked = true;
            Click(uiNativeExisting);
            uiNativeId.Text = "voice_fixture1234";
            uiNativeName.Text = "测试声音";
            Click(uiNativeDesignSubmit);
            var link = ReadPacket();
            Check(link.S("action") == "link" && link.S("voiceId") == "voice_fixture1234" && link.B("confirmed"),"link");
            ReceiveNativeResult(J("request",link.I("request"),"result","ok"));
            Check(uiNativeId.Text == "" && uiNativeDesignPanel.Visibility == Visibility.Collapsed,"clear linked fields");
            Click(uiNativeDesignOpen);
            uiNativeName.Text = "另一个";
            uiNativePrompt.Text = "轻快而温柔";
            Click(uiNativeDesignSubmit);
            var create = ReadPacket();
            Check(create.S("action") == "create" && create.B("confirmed"),"confirmed creation only");
            ReceiveNativeResult(J("request",create.I("request"),"result","storage","recovery","voice_fixture5678"));
            Check(uiNativeId.Text == "voice_fixture5678" && uiNativeDesignNote.Text.Contains("复制 ID"),"recover remote id");
            Click(uiNativeDesignClose);
            View("Live");
            stats["callSound"] = "vc";
            UpdateLiveButtons();
            Click(uiCenterListen);
            var clip = ReadPacket();
            Check(clip.S("mode") == "vc" && !clip.B("confirmed"),"center conversion");
            var sound = File.ReadAllBytes(Path.Combine(repo,"demo.wav"));
            Check(Envelope(sound).Length == 25 && Envelope(sound).All(v => v == 0),"40 ms mouth levels");
            ReceiveNativeResult(J("request",clip.I("request"),"result","ok","cached",true,
                "duration",1000,"sound",Convert.ToBase64String(sound)));
            Check(OS.Plays == 1 && trialStream != null && uiNativeTrialInfo.Text.Contains("未调用 Live"),"cached audio");
            NoCommands();
            Click(uiCenterListen);
            Check(trialStream == null && uiNativeFresh.Visibility == Visibility.Visible,"stop playback");
            NoCommands();
            Click(uiNativeFresh);
            var fresh = ReadPacket();
            Check(fresh.B("fresh") && !fresh.B("confirmed") && fresh.S("mode") == "vc","fresh still needs approval");
            StopSample();
            Check(ReadPacket().S("action") == "cancel","cancel fresh");
            stats["callSound"] = "native";
            UpdateLiveButtons();
            Click(uiCenterListen);
            var next = ReadPacket();
            Check(next.S("mode") == "native" && !next.B("confirmed"),"center native");
            ReceiveNativeResult(J("request",next.I("request"),"result","silent"));
            Check(uiNativeTrialInfo.Text.Contains("Live") && audition == null,"silent preview");
            NoCommands();
            Click(uiCenterListen);
            var stale = ReadPacket();
            OS.DuringPrompt = () => View("Home");
            ReceiveNativeResult(J("request",stale.I("request"),"result","confirm"));
            OS.DuringPrompt = null;
            Check(ReadPacket().S("action") == "cancel" && audition == null,"navigation during confirmation");
            NoCommands();
            View("LiveOptions");
            stats["rvcReady"] = false;
            UpdateLiveButtons();
            Check(!uiNativeConvert.IsEnabled && uiVoiceSample.IsEnabled,"missing local RVC");
            LiveView("active");
            Check(!uiVoiceSample.IsEnabled && !uiNativeConvert.IsEnabled && !uiCenterListen.IsEnabled,"during call");
            LiveView("idle");
            stats["callAvailable"] = false;
            UpdateLiveButtons();
            Check(!uiVoiceSample.IsEnabled && !uiNativeConvert.IsEnabled && !uiCenterListen.IsEnabled,"missing key");
            ClearNative();
            Check(uiNativeStyle.Text == "" && uiNativePicker.Items.Count == 0 && nativeSaved == null,"profile cleared");
            NoCommands();
        }
    }
}
