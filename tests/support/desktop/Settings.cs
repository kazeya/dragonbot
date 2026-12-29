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
        void Saved(string key,object value)
        {
            var command = ReadPacket();
            Check(command.S("name") == key && Obj.Encode(command.V("value")) == Obj.Encode(value),"wire value for "+key+" "+command);
            Acknowledge(command);
        }
        void CheckPreferences()
        {
            var menu = Active.Menu;
            stats["captionModel"] = "auto";
            SetCallChoices(menu);
            Pump();
            Check(uiCaptionModel.Items.Count == 4 && Tag(uiCaptionModel) == "auto" && uiCaptionModelHint.Text.Contains("Luna"),"caption defaults");
            NoCommands();
            uiCaptionModel.SelectedIndex = 2;
            Pump();
            var caption = ReadPacket();
            Check(caption.S("name") == "captionModel" && caption.S("value") == "gpt-6.1-terra","caption ID");
            Check(uiCaptionModelHint.Text == (string)((ComboBoxItem)uiCaptionModel.SelectedItem).ToolTip,"caption details");
            SetCallChoices(menu);
            Check(Tag(uiCaptionModel) == caption.S("value"),"pending choice preserved");
            Acknowledge(caption);
            stats["captionModel"] = "auto";
            menu["captionModels"] = menus.A("other");
            SetCallChoices(menu);
            Pump();
            Check(uiCaptionModel.SelectedIndex == 0 && uiCaptionModelHint.Text == menus.Rows("other")[0].S("hint") &&
                !uiCaptionModelHint.Text.Contains("Luna"),"no stale companion hint");
            localAsrCall = true;
            SetCallChoices(menu);
            var qwen = (ComboBoxItem)uiAsrModel.Items[1];
            Check(uiAsrModel.Items.Count == 2 && Tag(uiAsrModel) == "sensevoice" && !qwen.IsEnabled &&
                qwen.ToolTip.ToString().Contains("选 4 安装 Qwen3-ASR"),"missing Qwen prompt");
            uiAsrPauseMs.ApplyTemplate();
            Check(uiAsrPauseMs.Text == "600" && ((TextBlock)uiAsrPauseMs.Template.FindName("Unit",uiAsrPauseMs)).Text == "毫秒" &&
                Tag(uiSenseLanguage) == "zh","local ASR defaults");
            foreach (string invalid in new[] {"99","5001","500.5","300ms",""})
            {
                uiAsrPauseMs.Text = invalid;
                SaveNumber(uiAsrPauseMs);
                Check(uiAsrPauseMs.Text == "600","reject "+invalid);
            }
            NoCommands();
            foreach (int delay in new[] {100,5000,601})
            {
                uiAsrPauseMs.Text = delay.ToString();
                SaveNumber(uiAsrPauseMs);
                Saved("asrPauseMs",delay);
            }
            uiSenseLanguage.SelectedIndex = 1;
            Saved("senseLanguage","auto");
            menu.O("engines")["qwenAsr"] = true;
            SetCallChoices(menu);
            uiAsrModel.SelectedIndex = 1;
            Pump();
            Check(uiAsrModelHint.Text.Contains("CPU"),"ASR hint");
            var command = ReadPacket();
            const string model = "qwen3-asr-0.6b-int8";
            Check(command.S("name") == "asrModel" && command.S("value") == model,"Qwen selected");
            SetCallChoices(menu);
            Check(Tag(uiAsrModel) == model,"pending ASR selection");
            Acknowledge(command);
            menu.O("engines")["qwenAsr"] = false;
            SetCallChoices(menu);
            Pump();
            Check(Tag(uiAsrModel) == model && uiAsrModelHint.Text.Contains("选 4 安装 Qwen3-ASR") &&
                ((ComboBoxItem)uiAsrModel.Items[0]).IsEnabled,"no silent substitution");
            NoCommands();
            uiAsrModel.SelectedIndex = 0;
            Saved("asrModel","sensevoice");
            Check(Tag(uiSenseLanguage) == "auto" && uiAsrPauseMs.Text == "601","language and pause restored");
            uiSightActive.Text = "３．３";
            SaveNumber(uiSightActive);
            uiSightIdle.Text = "9.1";
            SaveNumber(uiSightIdle);
            uiSightIdle.Text = "9.2";
            SaveNumber(uiSightIdle);
            Check(queued.Count == 1 && EditorText("sightIdle") == "9.2","coalesce adjacent number saves");
            Saved("sightActive",3.3);
            Saved("sightIdle",9.2);
            uiRvcPitch.Text = "−１２";
            SaveNumber(uiRvcPitch);
            Check(ReadPacket().I("value") == -12,"Unicode signs");
            RejectUpdate("storage");
            Check(uiRvcPitch.Text == "-2" && uiRvcPitch.IsEnabled && !pendingUpdate.HasValue,"storage rollback");
            Click(uiCameraInvite);
            Saved("cameraMode","invite");
            Click(uiRecordVideo);
            Saved("autoRecord","video");
            Click(uiWebManual);
            Saved("webMode","manual");
            stats = J("captionModel","auto","topicsEnabled",false);
            SyncCallOptions();
            Check(Tag(uiSenseLanguage) == "zh" && uiAsrPauseMs.Text == "600","fallback for a different companion");
            NoCommands();
        }
    }
}
