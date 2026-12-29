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
using System.Security.Cryptography;

namespace DragonBot
{
    internal sealed partial class Panel
    {
        readonly List<Obj> book = new List<Obj>();
        bool bookFault;
        string activeId = "astra";
        string BookFile { get { return Path.Combine(dir, "companions.dpapi"); } }
        Obj Entry(string id = null) { return book.FirstOrDefault(e => e.S("id") == (id ?? activeId)); }

        string Home(string id)
        {
            if (id == "astra") return dir;
            if (id == null || !Regex.IsMatch(id, @"\A[a-f0-9]{32}\z")) throw new InvalidDataException("Invalid profile");
            return Path.Combine(dir, "companions", id);
        }

        string LoginPath(string id) { return Path.Combine(Home(id), "qq.dpapi"); }
        string UsagePath(string id) { return Path.Combine(Home(id), "voice-usage.dpapi"); }

        static void AtomicWrite(string path, byte[] bytes, bool replace)
        {
            string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    stream.Write(bytes, 0, bytes.Length);
                    stream.Flush(true);
                }
                if (replace && File.Exists(path)) File.Replace(temp, path, null);
                else File.Move(temp, path);
            }
            finally { if (File.Exists(temp)) File.Delete(temp); }
        }

        static byte[] Unseal(string file)
        {
            return ProtectedData.Unprotect(File.ReadAllBytes(file), null, DataProtectionScope.CurrentUser);
        }
        static void Seal(string file, byte[] bytes, bool replace = true)
        {
            AtomicWrite(file, ProtectedData.Protect(bytes, null, DataProtectionScope.CurrentUser), replace);
        }
        static string MemoryKey(string folder)
        {
            string path = Path.Combine(folder, "memory-key.dpapi");
            byte[] bytes = null;
            try
            {
                if (File.Exists(path)) bytes = Unseal(path);
                else
                {
                    // Do not create a new key over an existing encrypted history.
                    if (Directory.GetFiles(folder, "memory-*.enc").Length > 0 ||
                        File.Exists(Path.Combine(folder, "companion-link.enc"))) throw new InvalidDataException("Missing key");
                    bytes = new byte[32];
                    using (var rng = RandomNumberGenerator.Create()) rng.GetBytes(bytes);
                    Seal(path, bytes, false);
                }
                if (bytes.Length != 32) throw new InvalidDataException("Invalid key");
                return Convert.ToBase64String(bytes);
            }
            finally { if (bytes != null) Array.Clear(bytes, 0, bytes.Length); }
        }
        static Obj ReadLogin(string file)
        {
            if (!File.Exists(file)) return null;
            byte[] payload = Unseal(file);
            try { return Obj.Parse(Utf8.GetString(payload)); }
            finally { Array.Clear(payload, 0, payload.Length); }
        }
        static void SaveLogin(Obj data, string file)
        {
            byte[] payload = Utf8.GetBytes(Obj.Encode(data));
            try { Seal(file, payload); }
            finally { Array.Clear(payload, 0, payload.Length); }
        }

        Obj NewProfile(string id, string name)
        {
            return J("id",id,"name",name,"enabled",true,"avatar","","greeting","","personality","","voiceStyle","","preset","",
                "model","gpt-6.3-astra","protocol","openai","endpoint","","window",0,
                "chatSource","api","callSource","api","auxSource","","localAsr",false,
                "apiVoiceModel","gpt-live-1.2","apiAuxModel","","apiChatEffort","","apiVoiceEffort","","apiCallEffort","",
                "subscriptionChatModel","","subscriptionVoiceModel","@live","subscriptionCallModel","","subscriptionWindow",0,
                "subscriptionChatEffort","low","subscriptionVoiceEffort","low","subscriptionCallEffort","low",
                "deepseekChatModel","deepseek-flash","deepseekVoiceModel","deepseek-flash","deepseekAuxModel","deepseek-flash",
                "deepseekChatEffort","none","deepseekVoiceEffort","none","deepseekAuxEffort","none","deepseekWindow",0,
                "customProtocol","responses","customModel","","customVoiceModel","","customAuxModel","","customWindow",0,
                "openaiKey","","customKey","","useEnv",!portable,"deepseekKey","","useDeepLocal",!portable);
        }

        string Prompt(string file) { return File.ReadAllText(Path.Combine(repo, "prompts", file)).Trim(); }
        Obj NewWhale()
        {
            var entry = NewProfile(NewId(), "大肥鱼");
            entry.Merge(J("preset","whale","avatar","whale","personality",Prompt("大肥鱼.md"),"voiceStyle",Prompt("大肥鱼语音.md"),
                "chatSource","deepseek","callSource","deepseek","auxSource","deepseek","localAsr",true));
            return entry;
        }

        void RefreshDefault(Obj entry, string field, string file, string old)
        {
            string text = entry.S(field).Trim().Replace("\r\n", "\n");
            if (Hash(Utf8.GetBytes(text)) != old) return;
            try { var next = Prompt(file); if (next != "") entry[field] = next; }
            catch (IOException) {} catch (UnauthorizedAccessException) {}
        }

        static string DefaultGreeting(Obj entry, string name = null)
        {
            if (entry.S("preset") == "whale") return "我饿了~要吃白饭~";
            if (entry.S("id") == "astra" && (name ?? entry.S("name")) == "Astra") return "靠窗的位置，给你留着呢。";
            return "我在呢，想聊就叫我。";
        }

        static string Greeting(Obj entry)
        {
            string text = entry.S("greeting").Trim();
            return text == "" ? DefaultGreeting(entry) : text;
        }

        void ReadBook()
        {
            book.Clear();
            var defaults = NewProfile("astra", "Astra");
            book.Add(defaults);
            if (!File.Exists(BookFile))
            {
                if (File.Exists(LoginPath("astra")) || File.Exists(Path.Combine(dir,"memory-key.dpapi")) ||
                    Directory.Exists(Path.Combine(dir,"companions"))) return;
                try { SaveBook(new[] { defaults, NewWhale() }); }
                catch { Feedback("大肥鱼预设未保存，请检查安装文件和数据目录权限，在伙伴管理中重新添加。", true); }
                return;
            }
            try
            {
                var stored = ReadLogin(BookFile);
                var list = stored.Rows("profiles");
                if (stored.I("version") != 1 || list.Length == 0 || list.Length != stored.A("profiles").Length ||
                    list[0].S("id") != "astra") throw new InvalidDataException();
                var ids = new HashSet<string>();
                foreach (var entry in list)
                {
                    Home(entry.S("id"));
                    if (!ids.Add(entry.S("id")) || !entry.B("name") || !In(entry.S("protocol"),"openai","responses","chat"))
                        throw new InvalidDataException();
                    bool oldVoice = !entry.ContainsKey("subscriptionVoiceModel");
                    bool whale = !entry.ContainsKey("preset") && entry.S("name") == "大肥鱼" && entry.S("avatar") == "whale";
                    foreach (var pair in defaults) if (!entry.ContainsKey(pair.Key)) entry[pair.Key] = pair.Value;
                    if (whale) entry["preset"] = "whale";
                    if (entry.S("preset") == "whale")
                    {
                        RefreshDefault(entry, "personality", "大肥鱼.md", "28ace0abf2cfc6b3a3f9912f5c63429e50e67515005694f8af9578ec42863519");
                        RefreshDefault(entry, "voiceStyle", "大肥鱼语音.md", "237ddfb2eea2d7bb9c8510b1c4f9ae550deca74270fcee61efb8fb8957ac1d56");
                    }
                    foreach (var key in new[] {"chatSource","callSource","auxSource"})
                        if (!(key == "auxSource" && entry.S(key) == "") && !In(entry.S(key),"api","subscription","deepseek","custom"))
                            throw new InvalidDataException();
                    if (entry.S("protocol") != "openai")
                    {
                        entry.Merge(J("customProtocol",entry["protocol"],"customModel",entry["model"],"customWindow",entry["window"],
                            "protocol","openai","model","gpt-6.3-astra","window",0));
                        if (entry.S("chatSource") == "api") entry["chatSource"] = "custom";
                    }
                    if (!(entry.V("localAsr") is bool)) throw new InvalidDataException();
                    if (oldVoice && entry.B("localAsr") && entry.S("callSource") == "subscription")
                    {
                        entry["subscriptionVoiceModel"] = entry.Or("subscriptionChatModel", "@default");
                        entry["subscriptionVoiceEffort"] = entry["subscriptionChatEffort"];
                    }
                }
                book.Clear();
                book.AddRange(list);
                bookFault = false;
            }
            catch { bookFault = true; }
        }

        void SaveBook(IEnumerable<Obj> entries)
        {
            if (bookFault) throw new InvalidOperationException("book locked");
            var snapshot = entries.ToArray();
            SaveLogin(J("version",1,"profiles",snapshot),BookFile);
            book.Clear();
            book.AddRange(snapshot);
        }

        string OpenAIKey(Obj entry)
        {
            if (entry.B("openaiKey")) return entry.S("openaiKey");
            return entry.B("useEnv") ? host.UserSetting("OPENAI_API_KEY") : "";
        }

        string LocalDeepSeekKey()
        {
            var file = Path.Combine(dir,"deepseek.dpapi");
            if (!File.Exists(file)) return host.UserSetting("DEEPSEEK_API_KEY");
            try
            {
                var saved = ReadLogin(file);
                return saved.I("version") == 1 ? saved.S("key") : "";
            }
            catch { return ""; }
        }

        string DeepSeekKey(Obj entry)
        {
            if (entry.B("deepseekKey")) return entry.S("deepseekKey");
            return entry.B("useDeepLocal") ? LocalDeepSeekKey() : "";
        }

        static string AuxSource(Obj e)
        {
            return e.Or("auxSource", e.S("callSource") == "api" ? e.S("chatSource") : e.S("callSource"));
        }

        // Only public options for the chosen routes go into the worker's profile.
        // Selected credentials are carried separately over the private stdin pipe.
        static Obj PublicProfile(Obj e)
        {
            var p = e.Pick("id","name","personality","voiceStyle","avatar","chatSource","callSource","localAsr",
                "subscriptionChatModel","subscriptionCallModel","subscriptionWindow","subscriptionChatEffort",
                "subscriptionCallEffort","apiChatEffort","apiCallEffort","model","window");
            string aux = AuxSource(e);
            if (e.B("auxSource")) p["auxSource"] = aux;
            if (e.S("callSource") == "custom" || aux == "custom")
                p.Merge(J("customProtocol",e["customProtocol"],"customEndpoint",e["endpoint"]));
            p["protocol"] = "openai";
            switch (e.S("chatSource"))
            {
                case "custom":
                    p.Merge(J("protocol",e["customProtocol"],"endpoint",e["endpoint"],"model",e["customModel"],"window",e["customWindow"]));
                    break;
                case "deepseek":
                    p.Merge(J("protocol","deepseek","model",e["deepseekChatModel"],"window",e["deepseekWindow"],"apiChatEffort",e["deepseekChatEffort"]));
                    break;
            }
            switch (e.S("callSource"))
            {
                case "api":
                    if (e.B("localAsr")) p.Merge(J("voiceModel",e["apiVoiceModel"],"voiceEffort",e["apiVoiceEffort"]));
                    break;
                case "subscription":
                    if (e.B("localAsr")) p.Merge(J("voiceModel",e.S("subscriptionVoiceModel") == "@default" ? "" : e.S("subscriptionVoiceModel"),
                        "voiceEffort",e["subscriptionVoiceEffort"]));
                    break;
                case "deepseek":
                    p.Merge(J("voiceModel",e["deepseekVoiceModel"],"voiceEffort",e["deepseekVoiceEffort"]));
                    break;
                case "custom": p["voiceModel"] = e.Or("customVoiceModel", e.S("customModel")); break;
            }
            switch (aux)
            {
                case "api": p["auxModel"] = e["apiAuxModel"]; break;
                case "deepseek": p.Merge(J("auxModel",e["deepseekAuxModel"],"apiCallEffort",e["deepseekAuxEffort"])); break;
                case "custom": p["auxModel"] = e.Or("customAuxModel", e.S("customModel")); break;
            }
            return p;
        }

        bool ReservedBinding(string id, string appId)
        {
            if (appId == "") return true;
            foreach (var other in book)
            {
                string peer = other.S("id");
                if (id == peer) continue;
                if (SlotFor(peer).AppId == appId) return true;
                Obj login = ReadLogin(LoginPath(peer));
                if (login != null && login.S("appId") == appId) return true;
            }
            return false;
        }
    }
}
