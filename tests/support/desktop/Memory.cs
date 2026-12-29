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
        void CheckMemory()
        {
            View("Memory");
            var list = ReadPacket();
            Check(list.S("type") == "memory" && list.S("action") == "list" && list.S("section") == "notes","memory opens with notes");
            ReceiveMemory(J("request",list.I("request"),"section","notes","result","ok","page",1,"pages",1,"total",1,"filtered",1,
                "items",new[] {J("id","n","text","今天的天气","pinned",false)},"revision","one"));
            Check(uiMemoryText.Text == "今天的天气","remembered note");
            uiMemoryPinned.IsChecked = true;
            Click(uiMemorySave);
            var note = ReadPacket();
            Check(note.B("pinned") && note.S("revision") == "one" && note.S("text") == "今天的天气","pin by revision");
            ReceiveMemory(J("request",note.I("request"),"section","notes","result","ok","page",1,"pages",1,"total",1,"filtered",1,
                "items",new[] {J("id","n","text","今天的天气","pinned",true)},"revision","two"));
            Click(uiMemoryTurns);
            var request = ReadPacket();
            Check(request.S("action") == "list" && request.S("section") == "turns","turn request");
            ReceiveMemory(J("request",request.I("request"),"section","turns","result","ok","page",1,"pages",1,"total",1,"filtered",1,
                "items",new[] {J("id","1","user","demo","assistant","reply")},"revision","snapshot"));
            Check(uiMemoryText.Text == "demo" && uiMemoryReply.Text == "reply" && !memoryDirty,"read turn");
            uiMemoryText.Text = string.Concat(Enumerable.Repeat(char.ConvertFromUtf32(0x1f409),3200));
            uiMemoryReply.Text = new string('星',9200);
            Check(memoryDirty && uiMemorySave.IsEnabled,"full Unicode draft");
            Click(uiMemorySave);
            var post = ReadPacket();
            string json = BridgeLine(post);
            Check(json.Length <= 100000 && json.All(c => c < 128),"ASCII-safe pipe");
            Check(post.S("user") == uiMemoryText.Text && post.S("assistant") == uiMemoryReply.Text && post.S("revision") == "snapshot","lossless turn");
            ReceiveMemory(J("request",request.I("request"),"result","ok"));
            Check(memoryFlight != null,"late memory reply");
            ReceiveMemory(J("request",post.I("request"),"result","conflict"));
            Check(memoryDirty && memoryFlight == null && uiMemoryText.Text == post.S("user"),"rejected edits preserved");
            OS.Answer = false;
            View("Home");
            Check(tab == "Memory" && memoryDirty,"can decline discard");
            OS.Answer = true;
            View("Home");
            Check(!uiMemoryText.CanUndo && uiMemoryText.Text == "" && uiMemoryReply.Text == "" && memoryRow == null &&
                memoryData == null && uiMemoryList.Items.Count == 0,"private content cleared");
            OpenMemoryExport();
            var previewRequest = ReadPacket();
            Check(previewRequest.S("action") == "preview" && previewRequest.S("type") == "export" && !previewRequest.Has("file"),"snapshot only");
            var snapshot = J("request",previewRequest.I("request"),"result","preview","revision","one",
                "counts",J("notes",2,"turns",1,"digest",0,"callSummary",1,"skipped",0));
            activeId = NewId();
            ReceiveFileImport(snapshot);
            Check(!uiImportConfirm.IsEnabled,"wrong account");
            activeId = "astra";
            ReceiveFileImport(snapshot);
            Check(uiImportConfirm.IsEnabled && On(uiExportNotes) && !On(uiExportTurns) && !uiExportDigest.IsEnabled &&
                uiExportCall.IsEnabled && !On(uiExportCall),"opt in to conversation export");
            uiExportNotes.IsChecked = false;
            Click(uiExportNotes);
            Check(!uiImportConfirm.IsEnabled,"empty export");
            uiExportTurns.IsChecked = true;
            Click(uiExportTurns);
            string file = Path.Combine(repo,"导出.json");
            importPanel["sections"] = ExportSelection();
            importPanel["file"] = file;
            SendImport("apply");
            var apply = ReadPacket();
            Check(apply.S("action") == "apply" && apply.Strings("sections").SequenceEqual(new[] {"turns"}) &&
                apply.S("revision") == "one" && !apply.Has("file") && !File.Exists(file),"private save target");
            string payload = Convert.ToBase64String(Utf8.GetBytes("{\"version\":2,\"notes\":[]}"));
            ReceiveFileImport(J("request",previewRequest.I("request"),"result","ok","payload",payload));
            Check(!File.Exists(file) && !CloseImport(),"no stale export");
            ReceiveFileImport(J("request",apply.I("request"),"result","ok","payload",payload));
            Check(importPanel == null && File.Exists(file),"saved");
            Reject<IOException>(() => WriteExport(J("file",file),payload),"new destination became occupied");
            WriteExport(J("file",file,"existed",true),Convert.ToBase64String(Utf8.GetBytes("updated")));
            Check(File.ReadAllText(file) == "updated","atomic replace");
            BeginImport("memory",file);
            var input = ReadPacket();
            Check(input.S("file") == file && input.S("action") == "preview","import preview first");
            ReceiveFileImport(J("request",input.I("request"),"result","preview","revision","ours","sample","示例",
                "counts",J("notes",1,"turns",2,"skipped",1)));
            Check(uiImportConfirm.IsEnabled && uiImportSample.Text == "示例","preview before merge");
            Click(uiImportConfirm);
            var merge = ReadPacket();
            Check(merge.S("revision") == "ours" && merge.S("action") == "apply","confirmed snapshot");
            ReceiveFileImport(J("request",merge.I("request"),"result","conflict"));
            Check(!uiImportConfirm.IsEnabled && uiImportWarning.Text.Contains("重新选择"),"changed source");
            Click(uiImportCancel);
            Check(importPanel == null && uiImportSample.Text == "","cleared import");
        }
    }
}
