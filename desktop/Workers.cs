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
        sealed class Slot
        {
            public string Id, AppId = "", Phase = "loading", VoiceSignature = "";
            public bool Scanning;
            public Obj Last = J("type","loading"), Menu, NativeMenu, Phone, Report, Bili, Sources, Speech, Live, Delivery;
            public Process Worker;
            public Task<string> Read;
            public string LivePhase { get { return Live == null ? "" : Live.S("phase"); } }
            public string BiliPhase { get { return Bili == null ? "" : Bili.S("phase"); } }
            public bool Running
            {
                get { return Worker != null && !Worker.HasExited; }
            }
            public void Send(Obj message)
            {
                if (!Running) throw new InvalidOperationException("Not connected");
                WriteLine(Worker,message);
            }
        }

        readonly Dictionary<string,Slot> slots = new Dictionary<string,Slot>();
        Slot SlotFor(string id)
        {
            Slot found;
            return slots.TryGetValue(id,out found) ? found : new Slot { Id = id, Phase = "" };
        }
        Slot Active { get { return SlotFor(activeId); } }
        bool Connected { get { return Active.Running; } }
        bool Busy(Slot s)
        {
            return Working(s.Phase) || In(s.LivePhase,"opening","ready","connecting","active") ||
                In(s.BiliPhase,"qr","checking","opening","scanned") || s.Phase == "binding";
        }
        bool PeerBusy() { return slots.Values.Any(s => s.Id != activeId && Busy(s)); }
        void Send(Obj message) { Active.Send(message); }
        static string BridgeLine(Obj record)
        {
            // .NET Framework inherits the Windows console code page for stdin.
            // Escape JSON strings on the wire instead of relying on that code page.
            return Regex.Replace(Obj.Encode(record), @"[^\x00-\x7f]", m => "\\u" + ((int)m.Value[0]).ToString("x4"));
        }
        static void WriteLine(Process worker, Obj record)
        {
            worker.StandardInput.WriteLine(BridgeLine(record));
            worker.StandardInput.Flush();
        }

        static string OnPath(string name)
        {
            foreach (var folder in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';'))
            {
                try
                {
                    string path = folder.Trim('"');
                    if (!Path.IsPathRooted(path)) continue;
                    var file = Path.Combine(path,name);
                    if (File.Exists(file)) return file;
                }
                catch (ArgumentException) {}
            }
            return "";
        }
        string Runtime()
        {
            if (portable)
            {
                var exe = Path.Combine(repo,"runtime","node.exe");
                return File.Exists(exe) ? exe : "";
            }
            string pin = Path.Combine(localRoot,"node-path.txt");
            foreach (var path in new[] {File.Exists(pin) ? File.ReadAllText(pin).Trim() : "", OnPath("node.exe")})
                if (Path.IsPathRooted(path) && File.Exists(path) && FileVersionInfo.GetVersionInfo(path).FileMajorPart >= 22)
                    return path;
            return "";
        }

        ProcessStartInfo NodeInfo(string exe, string command)
        {
            var info = new ProcessStartInfo(exe,command) {
                WorkingDirectory = Path.Combine(repo,"src"), UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
                StandardOutputEncoding = Utf8, StandardErrorEncoding = Utf8
            };
            var env = info.EnvironmentVariables;
            foreach (var key in new[] {"OPENAI_API_KEY","DEEPSEEK_API_KEY","CODEX_API_KEY","NODE_OPTIONS","NODE_PATH","NODE_DEBUG","ASTRA_FFMPEG"})
                env.Remove(key);
            env["ASTRA_QQ_LOCAL"] = localRoot;
            string ffmpeg = portable ? "" : OnPath("ffmpeg.exe");
            if (ffmpeg == "") ffmpeg = Path.Combine(localRoot,"bin","ffmpeg.exe");
            if (File.Exists(ffmpeg)) env["ASTRA_FFMPEG"] = ffmpeg;
            return info;
        }

        static Process StartNode(ProcessStartInfo info)
        {
            Process child = Process.Start(info);
            child.BeginErrorReadLine();
            return child;
        }

        static void CloseChild(Process child, int wait = 1600)
        {
            if (child == null) return;
            try
            {
                try { child.StandardInput.Close(); } catch {}
                if (!child.HasExited && !child.WaitForExit(wait)) child.Kill();
            }
            catch (InvalidOperationException) {} catch (System.ComponentModel.Win32Exception) {}
            finally { child.Dispose(); }
        }
        void StopWorker(string id)
        {
            Slot s;
            if (!slots.TryGetValue(id,out s)) return;
            slots.Remove(id);
            CloseChild(s.Worker);
            s.Worker = null;
            s.Read = null;
        }
        void Phase(Slot s, string phase)
        {
            s.Phase = phase;
            s.Last = J("type",phase);
            if (s.Id == activeId) ReceiveState(s.Last);
        }
        void FailWorker(string id)
        {
            StopWorker(id);
            var failed = new Slot { Id = id };
            slots[id] = failed;
            Phase(failed,"failed");
        }

        void StartWorker(Obj e, bool fresh = false, bool allowScan = false)
        {
            var id = e.S("id");
            var s = new Slot { Id = id };
            slots.Add(id,s);
            if (bookFault) { Phase(s,"invalidProfile"); return; }
            if (!e.B("enabled")) { Phase(s,"paused"); return; }
            try
            {
                var home = Home(id);
                Directory.CreateDirectory(home);
                var sources = new[] {e.S("chatSource"),e.S("callSource"),AuxSource(e)};
                string token = sources.Contains("api") ? OpenAIKey(e) : "";
                string deep = sources.Contains("deepseek") ? DeepSeekKey(e) : "";
                if ((token == "" && sources[0] == "api" && sources[1] == "api") ||
                    (deep == "" && sources.Contains("deepseek"))) { Phase(s,"noKey"); return; }

                Obj account = null;
                if (!fresh)
                {
                    try
                    {
                        account = ReadLogin(LoginPath(id));
                        if (account != null && ReservedBinding(id,account.S("appId"))) { Phase(s,"duplicateBot"); return; }
                    }
                    catch { Phase(s,"badVault"); return; }
                }
                if (account != null && !account.B("userOpenid")) account = null;
                s.Scanning = account == null && allowScan;
                string memory;
                try { memory = MemoryKey(home); } catch { Phase(s,"memoryError"); return; }
                string exe = Runtime();
                if (exe == "") { Phase(s,"noNode"); return; }
                foreach (string package in new[] {"qrcode-terminal","ws"})
                    if (!File.Exists(Path.Combine(repo,"node_modules",package,"package.json"))) { Phase(s,"noDeps"); return; }
                var config = J("login",account,"memoryKey",memory,"confirmBinding",true,"scan",s.Scanning,
                    "testOnce",id == "astra" && testOnce,"liveOnce",id == "astra" && liveOnce,
                    "profile",PublicProfile(e),"openaiKey",token,
                    "customKey",sources.Contains("custom") ? e.S("customKey") : "","deepseekKey",deep);
                try
                {
                    Obj usage = ReadLogin(UsagePath(id));
                    if (usage != null && usage.Has("changes")) config["voiceChanges"] = usage["changes"];
                }
                catch {}
                s.Worker = StartNode(NodeInfo(exe,"bridge.mjs"));
                s.AppId = account == null ? "" : account.S("appId");
                if (id == "astra") testOnce = liveOnce = false;
                s.Send(config);
                s.Read = s.Worker.StandardOutput.ReadLineAsync();
            }
            catch { FailWorker(id); }
        }

        void Restart(bool fresh = false)
        {
            try
            {
                StopWorker(activeId);
                InitializeBridgeDisplay();
                StartWorker(Entry(),fresh,fresh);
            }
            catch
            {
                StopWorker(activeId);
                ClearBridgeDisplay();
                ReceiveState(J("type","failed"));
            }
        }

        void AcceptBinding(Slot s, Obj login)
        {
            bool accepted = false;
            try
            {
                if (!login.B("appId") || !login.B("appSecret")) throw new InvalidDataException();
                if (ReservedBinding(s.Id,login.S("appId"))) Phase(s,"duplicateBot");
                else
                {
                    // A new QR challenge must not displace a previous login before pairing.
                    if (login.B("userOpenid"))
                    {
                        SaveLogin(login,LoginPath(s.Id));
                        s.Scanning = false;
                    }
                    s.AppId = login.S("appId");
                    s.Phase = "binding";
                    accepted = true;
                }
            }
            catch { Phase(s,"badVault"); }
            s.Send(J("type","confirmBinding","accepted",accepted));
        }

        void ReadWorkers()
        {
            foreach (var s in slots.Values.ToArray())
            {
                try
                {
                    // Bound each UI turn so a busy connection cannot starve its peers.
                    for (int i = 0; i < 12 && s.Read != null && s.Read.IsCompleted; ++i)
                    {
                        string line = s.Read.Result;
                        if (line == null)
                        {
                            s.Read = null;
                            if (!In(s.Phase,"noKey","badLogin","blocked","failed","badScan","duplicateBot","badVault","invalidProfile"))
                                WorkerEvent(s,J("type","disconnected"));
                            break;
                        }
                        s.Read = s.Worker.StandardOutput.ReadLineAsync();
                        WorkerEvent(s,Obj.Parse(line));
                    }
                }
                catch { FailWorker(s.Id); }
            }
        }

        void WorkerEvent(Slot s, Obj item)
        {
            bool selected = s.Id == activeId;
            string type = item.S("type");
            // Do not replay credentials, responses to editors or one-time URLs on switch.
            switch (type)
            {
                case "binding": AcceptBinding(s,item.O("login")); return;
                case "vault":
                    try
                    {
                        var login = item.O("login");
                        if (s.AppId == "" || s.AppId != login.S("appId") || !login.B("userOpenid")) throw new InvalidDataException();
                        SaveLogin(login,LoginPath(s.Id));
                        s.Scanning = false;
                    }
                    catch { if (selected) Feedback("无法保存当前伙伴的 QQ 绑定。",true); }
                    return;
                case "nativeMenu":
                    s.NativeMenu = item;
                    if (selected) SetNativeMenu(item);
                    return;
                case "nativeResult": if (selected) ReceiveNativeResult(item); return;
                case "nativeProgress": if (selected) ReceiveNativeProgress(item); return;
                case "auditionResult": if (selected) ReceiveAudition(item); return;
                case "importResult": if (selected) ReceiveFileImport(item); return;
                case "voiceMenu":
                    if (s.Menu != null)
                    {
                        s.Menu.Merge(item.Pick("voices","hiddenVoices","voiceRevision"));
                        if (selected) SetCallChoices(s.Menu);
                    }
                    if (item.B("changed"))
                    {
                        if (item.B("removed")) foreach (var entry in book)
                        {
                            string id = entry.S("id");
                            if (id == s.Id || SlotFor(id).Report != null) continue;
                            try { SavePausedVoiceChanges(entry,item); }
                            catch { Feedback("部分暂停中的伙伴未能同步声线，请在启动后检查。",true); }
                        }
                        foreach (var peer in slots.Values.Where(p => p != s && p.Worker != null))
                        {
                            try { peer.Send(J("type","refreshVoices","removed",item.V("removed"))); }
                            catch {}
                        }
                    }
                    return;
                case "memoryResult": case "avatarStudio": case "preferenceError": case "desktopDeclined":
                    if (selected) ReceiveState(item);
                    return;
                case "callMenu": s.Menu = item; break;
                case "rvcMenu": if (s.Menu != null) s.Menu["rvc"] = item.V("rvc"); break;
                case "liveStatus":
                    s.Live = item;
                    if (item.B("desktop") && item.B("localUrl"))
                    {
                        try { if (selected) ReceiveState(item); }
                        finally { item.Remove("localUrl"); }
                        return;
                    }
                    if (In(item.S("phase"),"opening","idle")) s.Delivery = null;
                    break;
                case "liveDelivery": s.Delivery = item; break;
                case "qqSpeech": s.Speech = item; break;
                case "biliState": s.Bili = item; break;
                case "phoneTunnel":
                    if (In(item.S("result"),"ready","saved","cleared") || item.S("mode") == "unavailable") s.Phone = item;
                    break;
                case "sources": s.Sources = item; break;
                case "preferences": s.Report = item; break;
                default:
                    if (item.Has("calls")) s.Report = item;
                    s.Phase = type;
                    s.Last = item;
                    if (NeedsConnection(type)) s.Sources = s.Report = null;
                    break;
            }
            if (item.Has("ttsJa") && item.Has("ttsZh")) SaveVoiceUsage(s,item);
            if (selected) ReceiveState(item);
            else WriteState(state);
            if (tab == "Companions") UpdateCompanionList();
        }
    }
}
