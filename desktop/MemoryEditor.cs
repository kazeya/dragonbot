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
        int memorySerial;
        Obj memoryFlight, memoryData, memoryRow;
        Obj[] memoryRows = new Obj[0];
        string memorySection = "notes", memoryFilter = "";
        bool memorySync, memoryDirty;
        DateTime memoryUntil;

        static string NormalizeLines(string text) { return text.Replace("\r\n","\n").Replace('\r','\n'); }
        static int CodePoints(string text) { return Regex.Replace(text,@"[\uD800-\uDBFF][\uDC00-\uDFFF]","a").Length; }
        static void SetField(TextBox field, string text)
        {
            // A different profile's last edit must not be accessible through Undo.
            field.IsUndoEnabled = false;
            field.Text = text ?? "";
            field.IsUndoEnabled = true;
            field.CaretIndex = 0;
            field.ScrollToHome();
        }

        void ClearMemory()
        {
            memorySync = true;
            try
            {
                memoryFlight = memoryRow = memoryData = null;
                memoryRows = new Obj[0];
                memoryFilter = "";
                memoryDirty = false;
                uiMemoryList.Items.Clear();
                foreach (var field in new[] {uiMemoryQuery,uiMemoryText,uiMemoryReply}) SetField(field,"");
                uiMemoryPinned.IsChecked = false;
                uiMemoryCount.Text = uiMemoryPage.Text = uiMemoryTitle.Text = uiMemoryHint.Text = "";
                Show(uiMemoryDetail,false);
                Show(uiMemoryEmpty,true);
                uiMemoryEmptyTitle.Text = "正在读取本机记忆…";
                uiMemoryEmptyText.Text = "";
                uiMemoryView.IsEnabled = true;
            }
            finally { memorySync = false; }
        }
        bool ConfirmMemoryDiscard()
        {
            if (!connected) return true;
            if (memoryFlight != null && memoryFlight.S("action") != "list")
            {
                Feedback("正在保存，请稍等一下。");
                return false;
            }
            return !memoryDirty || Ask("这条内容有未保存的修改。要放弃修改吗？","Astra · 记忆");
        }
        void MemoryTabs()
        {
            uiMemoryNotes.IsChecked = memorySection == "notes";
            uiMemoryTurns.IsChecked = memorySection == "turns";
            uiMemorySummaries.IsChecked = memorySection == "summaries";
            Show(uiMemoryAdd,On(uiMemoryNotes));
        }
        string MemoryTitle(Obj row)
        {
            string id = row.S("id");
            if (memorySection == "notes") return id == "" ? "新增长期记忆" : "记忆 #"+id;
            if (memorySection == "turns") return "第 "+id+" 轮";
            return id == "digest" ? "早期对话摘要" : id == "callSummary" ? "上次通话摘要" : id == "previous" ? "上次主动消息" : "";
        }
        void UpdateDraft()
        {
            var row = memoryRow;
            if (memorySync || row == null) return;
            bool turn = memorySection == "turns", note = memorySection == "notes", previous = row.S("id") == "previous";
            string text = NormalizeLines(uiMemoryText.Text), reply = NormalizeLines(uiMemoryReply.Text);
            bool dirty = text != NormalizeLines(row.S(turn ? "user" : "text")) || (turn && reply != NormalizeLines(row.S("assistant"))) ||
                (note && On(uiMemoryPinned) != row.B("pinned"));
            if (dirty != memoryDirty) { memoryDirty = dirty; WriteState(state); }
            int limit = note ? 80 : turn ? 6400 : row.S("id") == "callSummary" ? 720 : previous ? 2000 : 3500;
            int length = turn || previous ? text.Length : CodePoints(text);
            uiMemoryLength.Text = length+" / "+limit;
            uiMemoryReplyLength.Text = reply.Length+" / 9200";
            bool problem = length > limit || (turn && reply.Length > 9200);
            uiMemoryLength.Foreground = ColorBrush(length > limit ? "#BD4359" : "#74758B");
            uiMemoryReplyLength.Foreground = ColorBrush(reply.Length > 9200 ? "#BD4359" : "#74758B");
            uiMemorySave.IsEnabled = dirty && !problem && text.Trim().Length > 0 && (!turn || reply.Trim().Length > 0);
            uiMemoryUndo.IsEnabled = dirty || !row.B("id");
            uiMemoryHint.Foreground = ColorBrush(problem ? "#A73E34" : "#686B83");
            uiMemoryHint.Text = problem ? "内容超过长度上限，请缩短后再保存。" : note ? "固定后不会自动改写这条记忆。请避开隐私和密钥。" :
                turn ? "只修改本机上下文，QQ 里的原消息和其他记忆会保留。" : previous ? "用于接续她上次主动发来的话。修改后不会重发消息。" :
                "修改只影响这份摘要，其他记忆和对话会保留。";
        }
        void ShowMemoryRow(Obj row)
        {
            bool turn = memorySection == "turns", note = memorySection == "notes";
            memorySync = true;
            try
            {
                memoryRow = row;
                var entry = row ?? new Obj();
                Show(uiMemoryDetail,row != null);
                Show(uiMemoryEmpty,row == null);
                Show(uiMemoryPinned,note);
                uiMemoryPinned.IsChecked = note && entry.B("pinned");
                Show(uiMemoryReplyBox,turn);
                Show(uiMemoryReplyLabel,turn);
                Show(uiMemoryDelete,entry.B("id"));
                uiMemoryUndo.Content = entry.B("id") ? "还原" : "取消";
                uiMemoryTitle.Text = MemoryTitle(entry);
                uiMemoryCaption.Text = note ? "记忆内容" : turn ? "我" : entry.S("id") == "digest" ? "已整理 "+entry.S("turns")+" 轮对话" :
                    entry.B("at") ? DateTimeOffset.FromUnixTimeMilliseconds(entry.L("at")).LocalDateTime.ToString("yyyy-MM-dd  HH:mm") : "内容";
                SetField(uiMemoryText,entry.S(turn ? "user" : "text"));
                SetField(uiMemoryReply,entry.S("assistant"));
            }
            finally { memorySync = false; }
            if (row != null) { UpdateDraft(); return; }
            memoryDirty = false;
            uiMemoryEmptyTitle.Text = memoryFilter != "" ? "没找到相关内容" : "这里还没有记录";
            uiMemoryEmptyText.Text = memoryFilter != "" ? "试试别的关键词，或点「刷新」查看全部。" : note ?
                "可以先加一条希望她记住的事。" : turn ? "这里会显示保留下来的 QQ 对话和通话文字。" :
                "较早的对话整理成摘要后，或者有通话回忆时，会出现在这里。";
        }
        void ShowMemoryPage(Obj data)
        {
            memoryData = data;
            memoryRows = data.Rows("items");
            int index = -1;
            memorySync = true;
            try
            {
                uiMemoryList.Items.Clear();
                foreach (var row in memoryRows)
                {
                    var title = MemoryTitle(row);
                    if (row.B("pinned")) title += "  ·  固定";
                    if (row.S("id") == "callSummary") title += "  ·  "+row.S("turns")+" 轮";
                    string previewText = row.Or("user",row.S("text"));
                    if (row.B("user") && memoryFilter != "" && previewText.IndexOf(memoryFilter,StringComparison.OrdinalIgnoreCase) < 0)
                    {
                        previewText = row.S("assistant");
                        title += "  ·  "+uiMemoryReplyLabelText.Text;
                    }
                    int i = uiMemoryList.Items.Add(new { Title = title, Preview = Regex.Replace(previewText,@"\s+"," ").Trim() });
                    if (i == 0 || row.S("id") == data.S("selected")) index = i;
                }
                uiMemoryList.SelectedIndex = index;
                if (index >= 0) uiMemoryList.ScrollIntoView(uiMemoryList.SelectedItem);
            }
            finally { memorySync = false; }
            string unit = memorySection == "turns" ? "轮" : "条";
            uiMemoryCount.Text = memoryFilter != "" ? "找到 "+data.S("filtered")+" "+unit+"  ·  共 "+data.S("total")+" "+unit :
                memorySection == "summaries" ? "上下文补充  ·  "+data.S("total")+" 条" : "共 "+data.S("total")+" "+unit+"  ·  最新在前";
            uiMemoryPage.Text = data.S("page")+" / "+data.S("pages");
            uiMemoryBack.IsEnabled = data.I("page") > 1;
            uiMemoryNext.IsEnabled = data.I("page") < data.I("pages");
            uiMemoryAdd.IsEnabled = true;
            ShowMemoryRow(index >= 0 ? memoryRows[index] : null);
        }

        void MemoryError(string reason)
        {
            string message;
            switch (reason)
            {
                case "offline": message = "当前未连接，暂时不能读取或保存记忆。"; break;
                case "busy": message = "Astra 正在处理消息，稍后再点保存即可。"; break;
                case "review": message = "正在整理通话回忆，等整理完再保存吧。"; break;
                case "calling": message = "正在通话，挂断后再保存吧。"; break;
                case "conflict": message = "列表已变化。请先复制你的修改，再刷新并重新编辑。"; break;
                case "duplicate": message = "已有相同的记忆，可以直接编辑那条。"; break;
                case "invalid": message = memorySection == "notes" ? "请填写 2–80 字，避开网址、密钥和敏感信息。" :
                    "请检查内容和长度，避开密钥、临时链接和要求不保存的对话。"; break;
                case "storage": message = "本机保存失败，原内容仍然保留。请检查磁盘后重试。"; break;
                case "timeout": message = "未收到确认。请先复制你的修改，再刷新确认结果。"; break;
                default: message = "记忆暂时无法加载，请刷新后再试。"; break;
            }
            if (memoryRow != null) { uiMemoryHint.Foreground = ColorBrush("#A73E34"); uiMemoryHint.Text = message; }
            else { uiMemoryEmptyTitle.Text = "暂时无法读取"; uiMemoryEmptyText.Text = message; }
        }
        void ReceiveMemory(Obj item)
        {
            var pending = memoryFlight;
            if (pending == null || tab != "Memory" || pending.S("request") != item.S("request")) return;
            memoryFlight = null;
            uiMemoryView.IsEnabled = true;
            try
            {
                if (item.S("result") != "ok" || item.S("section") != memorySection) { MemoryError(item.S("result")); return; }
                memoryFilter = pending.S("query");
                SetField(uiMemoryQuery,memoryFilter);
                ShowMemoryPage(item);
                if (pending.S("action") != "list")
                    Feedback(pending.S("action") == "delete" ? "已从本机删除这一条。" :
                        memoryFilter != "" && !item.B("selected") ? "修改已保存。这条内容不再匹配当前搜索。" : "修改已在本机加密保存。");
            }
            catch { MemoryError("error"); }
            finally { WriteState(state); }
        }
        void MemoryRequest(string action, int page, string query)
        {
            if (tab != "Memory" || memoryFlight != null) return;
            if (!connected || !Connected) { MemoryError("offline"); return; }
            var req = J("type","memory","request",++memorySerial,"section",memorySection,"action",action,"page",page,"query",query.Trim());
            if (action != "list")
            {
                if (memoryData == null || memoryRow == null) return;
                req["revision"] = memoryData.V("revision");
                req["id"] = memoryRow.S("id");
                if (action != "delete")
                {
                    var text = NormalizeLines(uiMemoryText.Text);
                    if (memorySection == "turns") req.Merge(J("user",text,"assistant",NormalizeLines(uiMemoryReply.Text)));
                    else
                    {
                        req["text"] = text;
                        if (memorySection == "notes") req["pinned"] = On(uiMemoryPinned);
                    }
                }
            }
            memoryFlight = req.Pick("request","action","query");
            memoryUntil = Now.AddSeconds(15);
            uiMemoryView.IsEnabled = false;
            WriteState(state);
            try { Send(req); }
            catch { ReceiveMemory(J("request",memorySerial,"result","offline")); }
        }
        void OpenMemory(string section)
        {
            if (!ConfirmMemoryDiscard()) { MemoryTabs(); return; }
            ClearMemory();
            memorySection = section;
            MemoryTabs();
            uiMemoryAdd.IsEnabled = uiMemoryBack.IsEnabled = uiMemoryNext.IsEnabled = false;
            MemoryRequest("list",1,"");
        }
        void SearchMemory()
        {
            if (ConfirmMemoryDiscard()) MemoryRequest("list",1,uiMemoryQuery.Text);
        }

        void WireMemory()
        {
            uiMemoryNotes.Click += delegate { if (memorySection != "notes") OpenMemory("notes"); };
            uiMemoryTurns.Click += delegate { if (memorySection != "turns") OpenMemory("turns"); };
            uiMemorySummaries.Click += delegate { if (memorySection != "summaries") OpenMemory("summaries"); };
            uiMemoryQuery.TextChanged += delegate { Show(uiMemoryPrompt,uiMemoryQuery.Text == ""); };
            uiMemoryQuery.KeyDown += (sender,e) => { if (e.Key == Key.Return) { e.Handled = true; SearchMemory(); } };
            uiMemoryFind.Click += delegate { SearchMemory(); };
            uiMemoryRefresh.Click += delegate { OpenMemory(memorySection); };
            uiMemoryList.SelectionChanged += delegate
            {
                int index = uiMemoryList.SelectedIndex;
                if (memorySync || memoryFlight != null || index < 0 || index >= memoryRows.Length) return;
                if (!ConfirmMemoryDiscard())
                {
                    memorySync = true;
                    try { uiMemoryList.SelectedIndex = Array.IndexOf(memoryRows,memoryRow); }
                    finally { memorySync = false; }
                    return;
                }
                ShowMemoryRow(memoryRows[index]);
            };
            uiMemoryBack.Click += delegate { if (ConfirmMemoryDiscard()) MemoryRequest("list",memoryData.I("page")-1,memoryFilter); };
            uiMemoryNext.Click += delegate { if (ConfirmMemoryDiscard()) MemoryRequest("list",memoryData.I("page")+1,memoryFilter); };
            uiMemoryAdd.Click += delegate
            {
                if (!ConfirmMemoryDiscard()) return;
                uiMemoryList.SelectedIndex = -1;
                ShowMemoryRow(J("id","","text","","pinned",true));
                uiMemoryText.Focus();
            };
            uiMemoryText.TextChanged += delegate { UpdateDraft(); };
            uiMemoryReply.TextChanged += delegate { UpdateDraft(); };
            uiMemoryPinned.Checked += delegate { UpdateDraft(); };
            uiMemoryPinned.Unchecked += delegate { UpdateDraft(); };
            uiMemoryUndo.Click += delegate
            {
                if (memoryRow != null && memoryRow.B("id")) ShowMemoryRow(memoryRow);
                else if (memoryData != null) { ShowMemoryPage(memoryData); WriteState(state); }
            };
            uiMemorySave.Click += delegate
            {
                if (!uiMemorySave.IsEnabled || memoryRow == null) return;
                if (!memoryRow.B("id")) MemoryRequest("add",1,"");
                else MemoryRequest("save",memoryData.I("page"),memoryFilter);
            };
            uiMemoryDelete.Click += delegate
            {
                if (memoryRow == null || !memoryRow.B("id")) return;
                string affected = memorySection == "turns" ? "这轮双方原话都会从本机上下文移除。" : "其他记忆和对话不会改变。";
                if (Ask("确定要删除「"+MemoryTitle(memoryRow)+"」吗？"+affected,"Astra · 记忆"))
                    MemoryRequest("delete",memoryData.I("page"),memoryFilter);
            };
        }
    }
}
