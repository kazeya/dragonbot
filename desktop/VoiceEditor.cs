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
        sealed class VoiceForm
        {
            public ComboBox Language, Zh, Ja;
            public FrameworkElement ZhField, JaField, RefField;
            public TextBlock Warning;
            public TextBox Text;

            public Obj Draft()
            {
                string language = Tag(Language);
                var models = new Obj();
                if (In(language,"zh","both")) models["zh"] = Tag(Zh);
                if (In(language,"ja","both")) models["ja"] = Tag(Ja);
                var draft = J("ttsModels",models);
                if (models.S("zh") == "breeze") draft["refText"] = Text.Text.Trim();
                return draft;
            }
            public void Load(Obj clip, Obj installed)
            {
                foreach (string lang in new[] {"zh","ja"})
                {
                    var box = lang == "zh" ? Zh : Ja;
                    string chosen = VoiceModel(clip,lang);
                    foreach (var item in box.Items.OfType<ComboBoxItem>())
                    {
                        string id = (string)item.Tag;
                        item.Content = VoiceModelName(id)+(installed != null && !installed.B(id) ? "（未安装）" : "");
                    }
                    if (clip == null && installed != null && !installed.B(chosen))
                    {
                        var option = box.Items.OfType<ComboBoxItem>().FirstOrDefault(o => installed.B((string)o.Tag));
                        if (option != null) chosen = (string)option.Tag;
                    }
                    SelectTag(box,chosen);
                }
                SetField(Text,clip == null ? "" : clip.Or("refText",clip.S("suggestedText")));
            }
            public bool Validate(Obj installed)
            {
                var draft = Draft();
                var models = draft.O("ttsModels");
                Show(ZhField,models.B("zh"));
                Show(JaField,models.B("ja"));
                Show(RefField,models.S("zh") == "breeze");
                var missing = models.Values.OfType<string>().Where(id => installed != null && !installed.B(id))
                    .Select(VoiceModelName).Distinct().ToArray();
                Show(Warning,missing.Length != 0);
                Warning.Text = missing.Length == 0 ? "" : string.Join("、",missing)+" 尚未安装。可以先保存，安装后才能合成。";
                return models.Count > 0 && models.Keys.All(k => models.B(k)) && (models.S("zh") != "breeze" || draft.B("refText"));
            }
        }
        VoiceForm voiceImport, voiceEdit;
        void UpdateVoiceImportButtons()
        {
            var p = importPanel;
            if (p == null || p.S("kind") != "voice" || p.B("request") || p.B("sync")) return;
            bool valid = voiceImport.Validate(speechEngines.Get("models"));
            uiImportConfirm.IsEnabled = p.B("ready") && valid && uiImportName.Text.Trim() != "";
        }
        void VoiceEditStatus(string text, bool problem = false)
        {
            uiVoiceEditStatus.Text = text;
            uiVoiceEditStatus.Foreground = ColorBrush(problem ? "#A6403D" : "#357567");
            Show(uiVoiceEditStatus,text != "");
        }
        void UpdateVoiceEditButtons()
        {
            var edit = importPanel;
            if (edit == null || edit.S("kind") != "voiceEdit" || edit.B("sync")) return;
            var clip = edit.O("clip");
            bool ready = !edit.B("request"), canEdit = ready && edit.B("revision") && edit.Has("clip");
            uiVoiceEditFields.IsEnabled = uiVoiceEditClose.IsEnabled = uiVoiceEditHidden.IsEnabled = ready;
            uiVoiceEditAdd.IsEnabled = ready && edit.B("revision");
            uiVoiceEditRemove.IsEnabled = canEdit;
            string name = uiVoiceEditName.Text.Trim(), language = Tag(uiVoiceEditLanguages);
            bool valid = voiceEdit.Validate(speechEngines.Get("models"));
            var draft = voiceEdit.Draft();
            var models = draft.O("ttsModels");
            bool changed = name != clip.S("name") || language != edit.S("language") ||
                models.Keys.Any(k => models.S(k) != VoiceModel(clip,k)) ||
                (models.S("zh") == "breeze" && draft.S("refText") != clip.S("refText"));
            uiVoiceEditSave.IsEnabled = canEdit && (edit.S("operation") != "update" || (name != "" && language != "" && valid && changed));
            Show(uiVoiceEditReset,clip.B("originalName") && name != clip.S("originalName"));
        }
        void VoiceLanguageNotice()
        {
            var edit = importPanel;
            if (edit == null || edit.S("kind") != "voiceEdit" || edit.S("operation") != "update" ||
                !edit.Has("clip") || edit.B("sync") || !edit.B("revision")) return;
            string lang = Tag(uiVoiceEditLanguages);
            bool changed = lang != edit.S("language");
            string warning = changed && In(lang,"zh","ja") ? VoiceUsageNotice(edit.O("clip").S("id"),true,lang) : "";
            uiVoiceEditHint.Text = warning != "" ? warning : !changed ? edit.S("defaultHint") :
                lang == "both" ? "保存后，这条声线会同时出现在中文和日语列表里。" :
                lang == "zh" ? "保存后，这条声线只会出现在中文列表里。" : "保存后，这条声线只会出现在日语列表里。";
            uiVoiceEditSave.Content = warning != "" ? "确认修改" : "保存修改";
            uiVoiceEditNote.Background = ColorBrush(warning != "" ? "#FFF6E9" : "#F5F4FC");
            uiVoiceEditHint.Foreground = ColorBrush(warning != "" ? "#884B12" : "#554A88");
            uiVoiceEditScroll.ScrollToTop();
            VoiceEditStatus("");
            UpdateVoiceEditButtons();
        }
        void ShowVoiceSelection(bool confirm = false)
        {
            var edit = importPanel;
            if (edit == null || edit.S("kind") != "voiceEdit" || edit.B("request") || edit.B("sync")) return;
            edit["clip"] = edit.O("clips").Get(Tag(uiVoiceEditList));
            var clip = edit.O("clip");
            bool hasClip = edit.Has("clip"), hidden = clip.B("hidden"), imported = clip.B("imported");
            bool update = !confirm && !hidden;
            edit["operation"] = confirm ? "remove" : hidden ? "restore" : "update";
            edit["language"] = clip.Or("language","both");
            string usage = hasClip && !hidden ? VoiceUsageNotice(clip.S("id"),confirm) : "";
            uiVoiceEditList.ToolTip = clip.S("name");
            uiVoiceEditList.IsEnabled = !confirm;
            Show(uiVoiceEditAdd,!confirm);
            Show(uiVoiceEditHidden,!confirm && edit.B("hiddenCount"));
            uiVoiceEditHidden.Content = edit.B("archived") ? "返回声线库" : "已移出 ("+edit.S("hiddenCount")+")";
            Show(uiVoiceEditFields,hasClip);
            Show(uiVoiceEditOptions,update);
            uiVoiceEditRemove.Content = imported ? "删除声线" : "从列表删除";
            Show(uiVoiceEditRemove,hasClip && update);
            uiVoiceEditClose.Content = confirm ? "取消" : "关闭";
            Show(uiVoiceEditSave,hasClip);
            uiVoiceEditSave.Content = confirm ? "确认删除" : hidden ? "恢复声线" : "保存修改";
            uiVoiceEditSave.Background = uiVoiceEditSave.BorderBrush = ColorBrush(confirm ? "#B64054" : "#6957B7");
            uiVoiceEditNote.Background = ColorBrush(confirm ? "#FFF1F3" : "#F5F4FC");
            uiVoiceEditHint.Foreground = ColorBrush(confirm ? "#9C3548" : "#554A88");
            string language = clip.S("language") == "ja" ? "仅日语" : clip.S("language") == "zh" ? "仅中文" : "中文和日语";
            string origin = imported ? "本机导入" : clip.B("legacy") ? "旧版参考音" : "本机配置";
            uiVoiceEditDetail.Text = update ? origin : language+"  ·  "+origin;
            uiVoiceEditHint.Text = !edit.B("revision") ? "声线库暂时无法读取，请检查本机声线库文件。" :
                !hasClip && edit.B("hiddenCount") ? "当前列表为空。点「已移出」恢复声线，或导入新的 WAV 参考音。" :
                !hasClip ? "还没有本地声线。点「导入声线」，选择一段有权使用的 WAV 参考音。" :
                confirm && imported ? "从所有伙伴的声线库删除「"+clip.S("name")+"」？只删除库内副本，原始 WAV 会保留。" :
                confirm ? "将「"+clip.S("name")+"」从所有伙伴的列表移出？参考音和配置文件会保留，可在「已移出」中恢复。" :
                hidden ? "已从所有伙伴的列表移出。恢复后可重新选用，不会替换现有选择。" :
                usage != "" ? usage : "修改名称、语言或模型会保留参考音。已接通的电话沿用原来的声音。";
            if (confirm && usage != "") uiVoiceEditHint.Text += Environment.NewLine+usage;
            uiVoiceEditScroll.ScrollToTop();
            edit["defaultHint"] = uiVoiceEditHint.Text;
            edit["sync"] = true;
            try
            {
                SetField(uiVoiceEditName,clip.S("name"));
                SelectTag(uiVoiceEditLanguages,edit.S("language"));
                voiceEdit.Load(edit.Get("clip"),speechEngines.Get("models"));
            }
            finally { edit["sync"] = false; }
            VoiceEditStatus("");
            UpdateVoiceEditButtons();
            if (confirm) uiVoiceEditClose.Focus();
        }

        void OpenVoiceEditor(string chosen = "", bool archived = false)
        {
            if (!CanImport()) return;
            StopSample();
            var menu = Active.Menu ?? new Obj();
            int count = menu.Rows("hiddenVoices").Length;
            var clips = new Obj();
            var edit = importPanel = J("kind","voiceEdit","id",activeId,"worker",Active.Worker,"revision",menu.V("voiceRevision"),
                "ready",true,"sync",true,"clips",clips,"hiddenCount",count,"archived",archived && count > 0);
            var choices = new List<Obj>();
            foreach (var clip in menu.Rows(edit.B("archived") ? "hiddenVoices" : "voices"))
            {
                if (!clip.B("id")) continue;
                clips[clip.S("id")] = clip;
                string suffix = clip.B("hidden") ? "  ·  已移出" : clip.S("language") == "ja" ? "  ·  日语" : clip.S("language") == "zh" ? "  ·  中文" : "";
                choices.Add(J("id",clip.S("id"),"name",clip.S("name")+suffix));
            }
            if (!clips.Has(chosen) && choices.Count > 0) chosen = choices[0].S("id");
            CenterChoices(uiVoiceEditList,choices,chosen);
            edit["sync"] = false;
            Show(uiImportCard,false);
            Show(uiVoiceEditor,true);
            Show(uiImportShade,true);
            ShowVoiceSelection();
            if (choices.Count > 0) uiVoiceEditList.Focus(); else uiVoiceEditAdd.Focus();
            WriteState(state);
        }
        void ReceiveVoiceEdit(Obj pending, Obj item)
        {
            var clip = pending.O("clip");
            string op = pending.S("operation"), result = item.S("result");
            if (In(result,"ok","conflict"))
            {
                OpenVoiceEditor(op == "remove" && result == "ok" ? "" : clip.S("id"));
                if (result == "conflict") { VoiceEditStatus("声线列表有变化，已刷新，请核对后再操作。",true); return; }
                string verb = op == "remove" ? (clip.B("imported") ? "已删除" : "已移出") : op == "restore" ? "已恢复" : "已保存";
                VoiceEditStatus(verb+"「"+item.S("name")+"」。");
                return;
            }
            if (op == "update") UpdateVoiceEditButtons(); else ShowVoiceSelection();
            string message;
            switch (result)
            {
                case "name": message = "请以文字或数字开头，最多 40 个字，避免特殊符号。"; break;
                case "language": message = "请选择可用语言。"; break;
                case "model": message = "请选择该语言支持的 TTS 模型。"; break;
                case "transcript": message = "请按原声填写逐字稿，最多 1000 字，避免密钥或登录信息。"; break;
                case "sameName": message = "已有同名声线，请换一个名字。"; break;
                case "busy": message = "正在处理其他任务，请稍后重试。"; break;
                case "library": message = "声线库索引异常，已停止写入。"; break;
                case "timeout": message = "暂时没收到确认，请重新打开编辑窗口核对。"; break;
                default: message = "未能修改声线，请检查文件是否被占用。"; break;
            }
            VoiceEditStatus(message,true);
        }
        void WireVoiceEditor()
        {
            voiceImport = new VoiceForm { Language = uiImportLanguages, Zh = uiImportModelZh, Ja = uiImportModelJa,
                ZhField = uiImportZhField, JaField = uiImportJaField, RefField = uiImportTranscriptField,
                Text = uiImportRefText, Warning = uiImportModelWarning };
            voiceEdit = new VoiceForm { Language = uiVoiceEditLanguages, Zh = uiVoiceEditModelZh, Ja = uiVoiceEditModelJa,
                ZhField = uiVoiceEditZhField, JaField = uiVoiceEditJaField, RefField = uiVoiceEditTranscriptField,
                Text = uiVoiceEditRefText, Warning = uiVoiceEditModelWarning };
            foreach (var box in new[] { uiImportLanguages,uiImportModelZh,uiImportModelJa })
                box.SelectionChanged += delegate { UpdateVoiceImportButtons(); };
            foreach (var box in new[] {uiImportName,uiImportRefText})
                box.TextChanged += delegate { UpdateVoiceImportButtons(); };
            foreach (var box in new[] {uiVoiceEditModelZh,uiVoiceEditModelJa,uiVoiceEditLanguages})
                box.SelectionChanged += delegate { VoiceLanguageNotice(); };
            foreach (var box in new[] {uiVoiceEditRefText,uiVoiceEditName})
                box.TextChanged += delegate { VoiceEditStatus(""); UpdateVoiceEditButtons(); };
            uiVoiceEditList.SelectionChanged += delegate { ShowVoiceSelection(); };
            uiVoiceEditReset.Click += delegate { if (importPanel != null) uiVoiceEditName.Text = importPanel.O("clip").S("originalName"); };
            uiVoiceEditRemove.Click += delegate { ShowVoiceSelection(true); };
            uiVoiceEditClose.Click += delegate
            {
                if (importPanel != null && importPanel.S("operation") == "remove") ShowVoiceSelection();
                else CloseImport();
            };
            uiVoiceEditAdd.Click += delegate { OpenImport("voice"); };
            uiVoiceEditHidden.Click += delegate { if (importPanel != null) OpenVoiceEditor("",!importPanel.B("archived")); };
            uiVoiceEditSave.Click += delegate
            {
                if (importPanel != null && importPanel.S("kind") == "voiceEdit" && importPanel.Has("clip") && uiVoiceEditSave.IsEnabled)
                    SendImport("apply");
            };
        }
    }
}
