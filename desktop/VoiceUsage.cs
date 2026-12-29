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
        static readonly string[] VoiceKeys = { "ttsZh","ttsJa","qqTtsZh","qqTtsJa" };
        void SaveVoiceUsage(Slot slot, Obj report)
        {
            var ids = report.Pick(VoiceKeys);
            var signature = string.Join("|",VoiceKeys.Select(key => ids.S(key)));
            if (signature == slot.VoiceSignature) return;
            try { SaveLogin(ids,UsagePath(slot.Id)); slot.VoiceSignature = signature; }
            catch { slot.VoiceSignature = ""; }
        }
        static Obj FirstVoice(IEnumerable<Obj> voices, string language, string except = "")
        {
            return voices.FirstOrDefault(v => v.B("id") && v.S("id") != except && (!v.B("language") || v.S("language") == language));
        }

        void SavePausedVoiceChanges(Obj entry, Obj item)
        {
            string file = UsagePath(entry.S("id"));
            var report = ReadLogin(file);
            if (report == null) return;
            var changes = report.O("changes");
            bool updated = false;
            var voices = item.Rows("voices");
            var remaining = voices.FirstOrDefault(v => v.S("id") == item.S("removed"));
            foreach (string key in VoiceKeys)
            {
                if (report.S(key) != item.S("removed")) continue;
                string lang = key.EndsWith("Ja",StringComparison.Ordinal) ? "ja" : "zh";
                if (remaining != null && (!remaining.B("language") || remaining.S("language") == lang)) continue;
                var next = FirstVoice(voices,lang);
                string from = changes.O(key).S("from",report.S(key));
                report[key] = next == null ? "" : next.S("id");
                changes[key] = J("from",from,"to",report[key]);
                updated = true;
            }
            if (updated)
            {
                report["changes"] = changes;
                SaveLogin(report,file);
            }
        }
        string VoiceUsageNotice(string voiceId, bool confirm = false, string retainedLanguage = "")
        {
            var used = new List<string>();
            bool unknown = false, talking = false, zh = false, ja = false;
            foreach (var entry in book)
            {
                var id = entry.S("id");
                var slot = SlotFor(id);
                var report = slot.Report;
                if (report == null || !report.Has("ttsJa"))
                {
                    try
                    {
                        report = ReadLogin(UsagePath(id));
                        if (report == null && File.Exists(Path.Combine(Home(id),"memory-key.dpapi"))) unknown = true;
                    }
                    catch { unknown = true; continue; }
                }
                if (report == null) continue;
                var targets = new List<string>();
                if (retainedLanguage != "zh" && report.S("ttsZh") == voiceId) { targets.Add("中文通话"); zh = true; }
                if (retainedLanguage != "ja" && report.S("ttsJa") == voiceId) { targets.Add("日语通话"); ja = true; }
                if (targets.Count > 0 && In(slot.LivePhase,"connecting","active")) talking = true;
                if (retainedLanguage != "zh" && report.S("qqTtsZh") == voiceId) { targets.Add("QQ 中文"); zh = true; }
                if (retainedLanguage != "ja" && report.S("qqTtsJa") == voiceId) { targets.Add("QQ 日语"); ja = true; }
                if (targets.Count > 0) used.Add("「" + entry.S("name") + "」（" + string.Join("、",targets) + "）");
            }
            var lines = new List<string>();
            if (used.Count > 0)
            {
                lines.Add(string.Join("、",used) + "正在使用这条声线。");
                if (confirm)
                {
                    var voices = (Active.Menu ?? new Obj()).Rows("voices");
                    var cn = FirstVoice(voices,"zh",voiceId);
                    var jp = FirstVoice(voices,"ja",voiceId);
                    Action<string,Obj> describe = (label,next) => lines.Add(label + (next == null ?
                        "暂无其他声线，相关 QQ 回复暂用文字。" : "改用「" + next.S("name") + "」。"));
                    if (zh && ja && cn == jp) describe("中文和日语",cn);
                    else
                    {
                        if (zh) describe("中文",cn);
                        if (ja) describe("日语",jp);
                    }
                    if (talking) lines.Add("已接通的电话沿用当前声音。");
                }
            }
            if (unknown) lines.Add("部分伙伴的选择暂时无法核对。");
            return string.Join(Environment.NewLine,lines);
        }
    }
}
