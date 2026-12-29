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
        Obj importPanel;
        int importSerial;
        DateTime importUntil;
        bool CanImport()
        {
            return (importPanel == null || !importPanel.B("request")) && memoryFlight == null && connected && !pendingUpdate.HasValue;
        }
        bool CloseImport(bool force = false)
        {
            var was = importPanel;
            if (!force && was != null && was.B("request") && was.S("action") == "apply") return false;
            importPanel = null;
            Show(uiImportShade,false);
            Show(uiVoiceEditor,false);
            Show(uiImportCard,true);
            uiVoiceEditList.Items.Clear();
            foreach (var box in new[] {uiVoiceEditName,uiVoiceEditRefText,uiImportRefText,uiImportName}) SetField(box,"");
            Show(uiExportFields,false);
            Show(uiImportChoose,true);
            uiImportChoose.Content = "重新选择";
            uiImportChoose.IsEnabled = uiImportCancel.IsEnabled = true;
            foreach (var label in new[] {uiImportTitle,uiImportFile,uiImportSample,uiImportHint,uiImportSummary,uiImportDetail,uiImportWarning}) label.Text = "";
            uiImportLanguages.SelectedIndex = 0;
            if (was != null)
            {
                if (was.S("kind") == "export") uiMemoryExport.Focus();
                else if (was.S("kind") == "memory") uiMemoryImport.Focus();
                else if (tab == "Settings") uiQQVoiceImport.Focus();
                else uiCenterImport.Focus();
                WriteState(state);
            }
            return true;
        }
        void OpenImport(string kind)
        {
            bool memory = kind == "memory";
            if (!CanImport() || (memory && !ConfirmMemoryDiscard())) return;
            string target = activeId;
            var worker = Active.Worker;
            var picker = new Microsoft.Win32.OpenFileDialog {
                Multiselect = false, CheckFileExists = true,
                Title = memory ? "导入记忆 · Astra v2 或每行一条的文本" : "导入声线 · 选择有权使用的 WAV 参考音",
                Filter = memory ? "记忆文件 (*.json, *.txt, *.md)|*.json;*.txt;*.md|Astra v2 (*.json)|*.json|纯文本 (*.txt, *.md)|*.txt;*.md" :
                    "WAV 参考音 (*.wav)|*.wav"
            };
            try { if (picker.ShowDialog(window) != true) return; }
            catch { Feedback("无法打开文件选择窗口。",true); return; }
            if (!connected || target != activeId || worker != Active.Worker) return;
            BeginImport(kind,picker.FileName);
        }
        void BeginImport(string kind, string file)
        {
            StopSample();
            bool memory = kind == "memory";
            importPanel = J("kind",kind,"file",file,"id",activeId,"worker",Active.Worker,"revision","","ready",false,"sync",true);
            Show(uiVoiceEditor,false);
            Show(uiImportCard,true);
            uiImportTitle.Text = memory ? "导入记忆 · "+Entry().S("name") : "导入声线";
            uiImportFile.Text = Path.GetFileName(file);
            uiImportSummary.Text = "正在检查文件…";
            uiImportSample.Text = uiImportDetail.Text = uiImportWarning.Text = "";
            Show(uiImportSample,false);
            Show(uiImportFields,false);
            uiImportHint.Text = memory ? "预览不会写入记忆。" : "仅在本机读取 WAV 文件。";
            uiImportLanguages.SelectedIndex = !memory && tab == "Live" ? (On(uiSoundJa) ? 2 : 1) :
                !memory && tab == "Settings" ? (On(uiQQVoiceZh) ? 1 : 2) : 0;
            if (!memory) voiceImport.Load(null,speechEngines.Get("models"));
            importPanel["sync"] = false;
            Show(uiImportShade,true);
            uiImportConfirm.Content = memory ? "确认合并" : "加入声线库";
            uiImportCancel.Focus();
            WriteState(state);
            SendImport("preview");
        }
        void SendImport(string action)
        {
            var p = importPanel;
            if (p == null || p.B("request") || (action == "apply" && !p.B("ready"))) return;
            if (!connected || p.S("id") != activeId || p.V("worker") != Active.Worker)
            {
                CloseImport(true);
                Feedback("连接已变化，请重新选择文件。",true);
                return;
            }
            p["request"] = ++importSerial;
            p["action"] = action;
            importUntil = Now.AddSeconds(25);
            uiImportConfirm.IsEnabled = uiImportChoose.IsEnabled = uiImportFields.IsEnabled = false;
            uiImportCancel.IsEnabled = action != "apply";
            uiImportWarning.Text = "";
            var req = p.Pick("kind","request","action","revision");
            req["type"] = "import";
            switch (p.S("kind"))
            {
                case "voiceEdit":
                    req["voiceId"] = p.O("clip").S("id");
                    req["operation"] = p.S("operation");
                    if (p.S("operation") == "update")
                    {
                        req["name"] = uiVoiceEditName.Text.Trim();
                        req["language"] = Tag(uiVoiceEditLanguages);
                        req.Merge(voiceEdit.Draft());
                    }
                    VoiceEditStatus("");
                    UpdateVoiceEditButtons();
                    break;
                case "export":
                    // The destination is known only to the WPF process.
                    req["type"] = "export";
                    req["kind"] = "memory";
                    if (p.Has("sections")) req["sections"] = p["sections"];
                    uiExportFields.IsEnabled = false;
                    break;
                default:
                    req["file"] = p.S("file");
                    if (p.S("kind") == "voice" && action == "apply")
                    {
                        req["name"] = uiImportName.Text.Trim();
                        req["language"] = Tag(uiImportLanguages);
                        req.Merge(voiceImport.Draft());
                    }
                    break;
            }
            try
            {
                if (BridgeLine(req).Length > 8192) throw new InvalidDataException();
                Send(req);
            }
            catch { ReceiveFileImport(J("request",p.I("request"),"result","file")); }
        }
        void ReceiveFileImport(Obj item)
        {
            var p = importPanel;
            if (!MatchesJob(p,item) || !p.B("request")) return;
            p["request"] = 0;
            bool voice = p.S("kind") == "voice";
            uiImportChoose.IsEnabled = uiImportCancel.IsEnabled = uiImportFields.IsEnabled = true;
            if (p.S("kind") == "voiceEdit") { ReceiveVoiceEdit(p,item); return; }
            if (p.S("kind") == "export") { ReceiveMemoryExport(p,item); return; }
            var counts = item.O("counts");
            string result = item.S("result");
            string amount = counts.S("notes")+" 条记忆、"+counts.S("turns")+" 轮对话和 "+counts.S("summaries")+" 份摘要";
            if (result == "ok")
            {
                CloseImport();
                if (voice)
                {
                    OpenVoiceEditor(item.S("id"));
                    VoiceEditStatus("已添加「"+item.S("name")+"」。关闭后可在通话或 QQ 中选用。");
                }
                else
                {
                    memoryDirty = false;
                    OpenMemory(counts.B("notes") ? "notes" : counts.B("turns") ? "turns" : "summaries");
                    Feedback("已合并 "+amount+"。");
                }
                return;
            }
            if (In(result,"preview","unchanged"))
            {
                if (voice)
                {
                    var info = item.O("info");
                    uiImportSummary.Text = "WAV  ·  "+Math.Round(info.D("seconds"),1)+" 秒  ·  "+(info.I("channels") == 1 ? "单声道" : "双声道");
                    uiImportDetail.Text = info.S("rate")+" Hz  ·  "+info.S("bits")+" 位";
                    string name = Regex.Replace(Path.GetFileNameWithoutExtension(p.S("file")),@"[^\p{L}\p{N} _·.\-()（）]","").Trim();
                    name = Regex.Replace(name,@"^[^\p{L}\p{N}]+","");
                    SetField(uiImportName,name.Substring(0,Math.Min(40,name.Length)).TrimEnd('.',' '));
                    SetField(uiImportRefText,item.S("suggestedText"));
                    Show(uiImportFields,true);
                    uiImportHint.Text = "请只导入你有权使用的声音。参考音会复制到本机声线库，所有伙伴都能选用，当前选择保持不变。";
                    uiImportName.Focus();
                    uiImportName.SelectAll();
                }
                else
                {
                    uiImportSummary.Text = "新增 "+amount;
                    uiImportDetail.Text = "其中 "+counts.S("pinned")+" 条固定  ·  去重 "+counts.S("duplicates")+" 条  ·  跳过 "+
                        counts.S("skipped")+" 条  ·  保留原摘要 "+counts.S("kept")+" 份";
                    uiImportSample.Text = item.S("sample");
                    Show(uiImportSample,item.B("sample"));
                    uiImportHint.Text = "只合并新内容。导入的对话排在本机对话之前，过长或敏感的内容会跳过。确认后会参与这位伙伴的聊天。";
                }
                p["revision"] = item.V("revision");
                p["ready"] = result == "preview";
                if (!p.B("ready")) uiImportWarning.Text = "没有可新增的内容。";
            }
            else
            {
                switch (result)
                {
                    case "busy": uiImportWarning.Text = "正在回复消息，请稍后再试。"; break;
                    case "review": uiImportWarning.Text = "通话回忆还在整理中，请稍后再试。"; break;
                    case "calling": uiImportWarning.Text = "请在通话结束后合并记忆。"; break;
                    case "offline": uiImportWarning.Text = "请等这位伙伴启动完成后重试。"; break;
                    case "conflict": uiImportWarning.Text = "文件或本地内容有变化，请重新选择并预览。"; break;
                    case "secret": uiImportWarning.Text = "内容疑似含有密钥或登录信息，请移除后重试。"; break;
                    case "format": uiImportWarning.Text = "请用 UTF-8 编码，JSON 须为 Astra v2 格式，TXT 或 Markdown 每行写一条记忆。"; break;
                    case "storage": uiImportWarning.Text = "记忆没有写入，请检查本机存储。"; break;
                    case "library": uiImportWarning.Text = "声线库索引异常，已停止写入。"; break;
                    case "wav": uiImportWarning.Text = "请选择 1–60 秒、8–96 kHz 的单声道或双声道 WAV，支持 PCM 或 32 位浮点。"; break;
                    case "model": uiImportWarning.Text = "请选择该语言支持的 TTS 模型。"; break;
                    case "transcript": uiImportWarning.Text = "请按原声填写逐字稿，最多 1000 字，避免密钥或登录信息。"; break;
                    case "name": uiImportWarning.Text = "请用字母、汉字或数字开头，名称不超过 40 个字。"; break;
                    case "sameName": uiImportWarning.Text = "声线名称已存在，请换一个名字。"; break;
                    case "full": uiImportWarning.Text = "本机声线库已导入 64 条，请先删除不再使用的声线。"; break;
                    case "timeout": uiImportWarning.Text = "暂时没收到确认，请刷新后核对结果。"; break;
                    case "tooLarge": uiImportWarning.Text = voice ? "WAV 不能超过 32 MB。" : "记忆文件不能超过 4 MB。"; break;
                    case "duplicate": uiImportWarning.Text = "已导入为「"+item.S("name")+"」。请返回编辑声线，直接修改它的模型。"; break;
                    case "hidden": uiImportWarning.Text = "「"+item.S("name")+"」已从列表移出，可在编辑声线中恢复。"; break;
                    default: uiImportWarning.Text = "无法读取或保存文件。请选择本机文件，并检查文件权限。"; break;
                }
                if (!p.B("ready")) { uiImportSummary.Text = "没有导入"; uiImportDetail.Text = "可以重新选择一个文件。"; }
                if (!In(result,"busy","name","sameName","review","calling","model","transcript")) p["ready"] = false;
            }
            uiImportConfirm.IsEnabled = p.B("ready");
            if (voice) UpdateVoiceImportButtons();
        }

        // Ask for counts first. Only confirmed categories may leave the worker.
        void OpenMemoryExport()
        {
            if (memoryDirty) { Feedback("先保存或还原当前修改，再导出记忆。",true); return; }
            if (!connected || memoryFlight != null || (importPanel != null && importPanel.B("request"))) return;
            importPanel = J("kind","export","id",activeId,"worker",Active.Worker,"revision","","ready",false);
            uiImportTitle.Text = "导出记忆 · "+Entry().S("name");
            uiImportFile.Text = "Astra v2  ·  适用于 DragonBot 和 AstraLink";
            uiImportSummary.Text = "正在统计可导出的内容…";
            uiImportDetail.Text = "按所选分类导出全部已保存内容，不受当前搜索和分页影响。";
            Show(uiImportSample,false);
            Show(uiImportFields,false);
            Show(uiExportFields,false);
            uiImportHint.Text = "JSON 文件未加密，可能含有私人对话，请妥善保管。账号、密钥、向量索引和待跟进事项不在导出范围内。";
            uiImportChoose.Content = "重新统计";
            uiImportConfirm.Content = "另存为 JSON";
            Show(uiImportShade,true);
            uiImportCancel.Focus();
            WriteState(state);
            SendImport("preview");
        }
        string[] ExportSelection()
        {
            return uiExportFields.Children.OfType<CheckBox>().Where(box => box.IsEnabled && On(box)).Select(box => (string)box.Tag).ToArray();
        }
        void UpdateExportSelection()
        {
            uiImportConfirm.IsEnabled = importPanel != null && importPanel.B("ready") && !importPanel.B("request") && ExportSelection().Length > 0;
        }
        void SaveMemoryExport()
        {
            var p = importPanel;
            if (p == null || !p.B("ready") || p.B("request") || p.S("kind") != "export") return;
            var selected = ExportSelection();
            if (selected.Length == 0) return;
            p["sections"] = selected;
            try
            {
                var picker = new Microsoft.Win32.SaveFileDialog { Title = "导出记忆 · 明文 JSON", Filter = "Astra v2 (*.json)|*.json",
                    DefaultExt = ".json", OverwritePrompt = true, FileName = "DragonBot-记忆-"+DateTime.Now.ToString("yyyyMMdd-HHmmss")+".json" };
                if (picker.ShowDialog(window) != true || importPanel != p) return;
                var file = picker.FileName;
                if (!Regex.IsMatch(file,@"\A[A-Za-z]:\\[^:]+\.json\z",RegexOptions.IgnoreCase)) throw new InvalidDataException();
                p["file"] = file;
                p["existed"] = File.Exists(file);
            }
            catch { uiImportWarning.Text = "请选择本机上的 .json 文件。"; return; }
            SendImport("apply");
        }
        static void WriteExport(Obj p, string payload)
        {
            var bytes = Convert.FromBase64String(payload);
            try
            {
                if (bytes.Length == 0 || bytes.Length > 4194304) throw new InvalidDataException();
                AtomicWrite(p.S("file"),bytes,p.B("existed"));
            }
            finally { Array.Clear(bytes,0,bytes.Length); }
        }
        void ReceiveMemoryExport(Obj p, Obj item)
        {
            uiExportFields.IsEnabled = true;
            string result = item.S("result");
            if (result == "preview" && item.B("revision"))
            {
                var c = item.O("counts");
                uiExportNotes.Content = "长期记忆  ·  "+c.S("notes")+" 条";
                uiExportTurns.Content = "近期对话  ·  "+c.S("turns")+" 轮";
                foreach (var box in uiExportFields.Children.OfType<CheckBox>())
                {
                    box.IsEnabled = c.I((string)box.Tag) > 0;
                    box.IsChecked = box.IsEnabled && (string)box.Tag == "notes";
                }
                Show(uiExportFields,true);
                p["revision"] = item["revision"];
                p["ready"] = uiExportFields.Children.OfType<CheckBox>().Any(box => box.IsEnabled);
                uiImportSummary.Text = p.B("ready") ? "选择要带走的内容" : "暂无可导出的内容";
                if (c.B("skipped")) uiImportWarning.Text = "已跳过 "+c.S("skipped")+" 项可能含链接、敏感信息或格式异常的内容。";
            }
            else if (result == "ok" && p.S("action") == "apply" && p.B("file"))
            {
                try
                {
                    WriteExport(p,item.S("payload"));
                    CloseImport();
                    Feedback("已保存明文 JSON，请妥善保管。");
                    return;
                }
                catch { uiImportWarning.Text = "保存失败，请换一个文件名或目录再试。"; }
            }
            else
            {
                p["ready"] = result == "tooLarge";
                uiImportWarning.Text = result == "conflict" ? "记忆有更新，请重新统计后再导出。" :
                    result == "tooLarge" ? "每份文件最多 4 MB，每类最多 4096 条。请分开选择分类。" : "未能导出，请检查连接后重新统计。";
            }
            UpdateExportSelection();
        }
        void WireImports()
        {
            WireVoiceEditor();
            uiImportCancel.Click += delegate
            {
                bool back = importPanel != null && importPanel.S("kind") == "voice";
                if (CloseImport() && back) OpenVoiceEditor();
            };
            uiImportChoose.Click += delegate
            {
                if (importPanel == null) return;
                if (importPanel.S("kind") == "export") OpenMemoryExport(); else OpenImport(importPanel.S("kind"));
            };
            uiImportConfirm.Click += delegate
            {
                if (importPanel == null) return;
                if (importPanel.S("kind") == "export") SaveMemoryExport(); else SendImport("apply");
            };
            uiMemoryImport.Click += delegate { OpenImport("memory"); };
            foreach (var option in uiExportFields.Children.OfType<CheckBox>()) option.Click += delegate { UpdateExportSelection(); };
            uiMemoryExport.Click += delegate { OpenMemoryExport(); };
        }
    }
}
