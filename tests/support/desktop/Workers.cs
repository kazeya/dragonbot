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
        void AwaitWorkers(Func<bool> done,string where,Action tick = null)
        {
            try { Until(done,tick ?? ReadWorkers,where,16000); }
            catch (TimeoutException)
            {
                var states = slots.Values.Select(s => s.Phase+" "+(s.Running ? "running" : "ended"));
                throw new TimeoutException(where+" ["+string.Join(", ",states)+"]");
            }
        }
        Obj Exchange(Obj request)
        {
            string type = request.S("type") == "nativeVoice" ? "nativeResult" : "importResult";
            var slot = Active;
            slot.Send(request);
            Obj answer = null;
            AwaitWorkers(() => answer != null,type+" "+request.S("request"),() =>
            {
                foreach (var current in slots.Values.ToArray())
                {
                    if (current.Read == null || !current.Read.IsCompleted) continue;
                    string line = current.Read.Result;
                    if (line == null) throw new EndOfStreamException(current.Phase);
                    current.Read = current.Worker.StandardOutput.ReadLineAsync();
                    var item = Obj.Parse(line);
                    Check(item.S("type") != "nativeProgress","no live generation");
                    if (current == slot && item.S("type") == type && item.I("request") == request.I("request")) answer = item;
                    WorkerEvent(current,item);
                }
            });
            return answer;
        }
        static Obj Report(Slot s) { return s.Report ?? new Obj(); }
        static void SetOption(Slot s,string key,object value)
        {
            s.Send(J("type","preference","name",key,"value",value));
        }
        bool OpenedSDK(Slot s)
        {
            return File.Exists(Path.Combine(repo,s.Worker.Id+".sdk"));
        }
        void CheckWorkers()
        {
            ReadBook();
            var primary = book[0];
            primary.Merge(J("useEnv",false,"openaiKey","primary"));
            foreach (var key in new[] {"chatSource","callSource","subscriptionChatModel","subscriptionCallModel",
                "subscriptionWindow","subscriptionChatEffort","subscriptionCallEffort","apiChatEffort","apiCallEffort"}) primary.Remove(key);
            var id = NewId();
            var second = NewProfile(id,"小满");
            second.Merge(J("protocol","chat","endpoint","http://localhost:11434/v1","useEnv",false,
                "model","fixture:latest","customKey","alternate"));
            SaveBook(new[] {primary,second});
            ReadBook();
            primary = Entry("astra");
            second = Entry(id);
            Check(primary.S("chatSource") == "api" && primary.S("callSource") == "api" &&
                primary.S("subscriptionChatModel") == "" && primary.S("subscriptionCallModel") == "" &&
                primary.I("subscriptionWindow") == 0 && primary.S("apiChatEffort") == "" && primary.S("apiCallEffort") == "" &&
                primary.S("subscriptionChatEffort") == "low" && primary.S("subscriptionCallEffort") == "low","legacy OpenAI migration");
            Check(second.S("customKey") == "alternate" && second.S("chatSource") == "custom" && second.S("customProtocol") == "chat" &&
                second.S("customModel") == "fixture:latest" && second.S("callSource") == "api" && AuxSource(second) == "custom" &&
                !second.B("localAsr"),"compatible migration");
            var login = J("appId","first","appSecret","mock","userOpenid","owner");
            SaveLogin(login,LoginPath("astra"));
            ActivateProfile("astra");
            View("Home");
            Restart();
            Slot first = Active;
            StartWorker(second);
            var other = SlotFor(id);
            AwaitWorkers(() => other.Phase == "local","unbound secondary");
            Check(Report(other).S("qqState") == "unbound" && !other.Scanning && !File.Exists(LoginPath(id)) && !OpenedSDK(other),"no implicit QQ login");
            SetOption(other,"callMinutes",31);
            AwaitWorkers(() => Report(other).I("callMinutes") == 31,"local preferences");
            StopWorker(id);
            StartWorker(second,false,true);
            other = SlotFor(id);
            AwaitWorkers(() => other.Phase == "chooseBot","fake scan");
            Check(ReservedBinding(id,"first") && !ReservedBinding(id,"second"),"account reservations");
            ShowProfile(id);
            Check(uiBindBot.Items.Count == 2 && !((ComboBoxItem)uiBindBot.Items[0]).IsEnabled &&
                ((ComboBoxItem)uiBindBot.Items[1]).IsEnabled,"disable occupied accounts");
            uiBindBot.SelectedIndex = 1;
            Click(uiBindConfirm);
            AwaitWorkers(() => other.Phase == "answered" && first.Phase == "answered","two isolated replies");
            Check(ReadLogin(LoginPath(id)).S("appId") == "second" && Report(other).I("callMinutes") == 31,"explicit account choice retains local preferences");
            Check(first.Worker.Id != other.Worker.Id && MemoryKey(Home(id)) != MemoryKey(dir),"separate vaults and processes");
            StopWorker(id);
            Check(first.Running,"peer survives stop");
            Restart();
            other = Active;
            AwaitWorkers(() => other.Phase == "answered","restart secondary");
            Check(Report(other).I("turns") == 2 && Report(first).I("turns") == 1 && Report(other).S("webMode") == "off","conversation isolation");
            Check(!Report(other).B("callAvailable") && Report(first).B("callAvailable") && nativeChoices.Length == 48,"isolated API key and voice catalog");
            var tune = J("gain",-2,"eagerness","low","tone","calm","pace",1,"pitch",0,"style","本地风格");
            var answer = Exchange(J("type","nativeVoice","action","save","request",901,"tuning",tune));
            Check(answer.S("result") == "ok" && other.NativeMenu.O("tuning").S("style") == "本地风格" &&
                first.NativeMenu.O("tuning").S("style") == "","tuning scoped to worker");
            var preview = J("type","nativeVoice","action","preview","request",902,"mode","native","tuning",tune,
                "choice",Report(other).S("voiceChoice"),"text","试音","confirmed",false);
            Check(Exchange(preview).S("result") == "noKey","no credential borrowing on preview");
            CheckSharedLibrary(first,other,second);
            StopWorker(id);
            StartWorker(second,true,true);
            AwaitWorkers(() => Active.Phase == "chooseBot","rebind");
            Send(J("type","selectBot","appId","first"));
            AwaitWorkers(() => Active.Phase == "duplicateBot","duplicate rejected");
            Check(ReadLogin(LoginPath(id)).S("appId") == "second","existing binding not replaced");
            StopWorker(id);
            StopWorker("astra");
            login["paused"] = true;
            SaveLogin(login,LoginPath("astra"));
            ShowProfile("astra");
            first = Active;
            AwaitWorkers(() => Report(first).S("qqState") == "paused","pause restore");
            preview.Merge(J("request",903,"tuning",first.NativeMenu.O("tuning"),"choice",Report(first).S("voiceChoice"),"text","只查缓存"));
            answer = Exchange(preview);
            Check(answer.S("result") == "confirm" && !answer.B("sound") && Report(first).I("turns") == 1 &&
                Report(first).B("callAvailable") && !OpenedSDK(first),"no generation, no SDK while paused");
            Send(J("type","qqConnection","enabled",true));
            AwaitWorkers(() => first.Phase == "answered","resume QQ");
            Check(Report(first).I("turns") == 2 && Report(first).S("qqState") == "online","same QQ identity on resume");
            Send(J("type","qqConnection","enabled",false));
            AwaitWorkers(() => Report(first).S("qqState") == "paused","pause QQ");
            Check(Report(first).B("callAvailable") && Report(first).I("turns") == 2,"local features on pause");
            StopWorker("astra");
            SaveLogin(J("appId","blocked","appSecret","mock","userOpenid","owner"),LoginPath("astra"));
            Restart();
            first = Active;
            AwaitWorkers(() => Report(first).S("qqState") == "blocked","gateway failure");
            Check(first.Phase == "local" && Report(first).B("callAvailable") && Report(first).I("turns") == 0,"no previous account context");
            CheckSubscriber(first,primary,second);
        }


        string ImportClip(string file,string label,string language,int request)
        {
            var msg = J("type","import","kind","voice","action","preview","request",request,"file",file);
            var preview = Exchange(msg);
            Check(preview.S("result") == "preview","WAV preview "+preview.S("result"));
            msg.Merge(J("action","apply","request",request+1,"revision",preview.V("revision"),"name",label,"language",language));
            var clip = Exchange(msg);
            Check(clip.B("id"),"clip import "+clip.S("result"));
            return clip.S("id");
        }
        void ChangeClip(string id,int request,string operation,string name = "",string language = "")
        {
            var msg = J("type","import","kind","voiceEdit","action","apply","voiceId",id,
                "request",request,"revision",Active.Menu.V("voiceRevision"),"operation",operation);
            if (name != "") msg["name"] = name;
            if (language != "") msg["language"] = language;
            var answer = Exchange(msg);
            Check(answer.S("result") == "ok","library "+operation+" "+answer.S("result"));
        }
        void CheckSharedLibrary(Slot first,Slot other,Obj second)
        {
            var file = Path.Combine(repo,"demo.wav");
            var id = ImportClip(file,"微光","both",1);
            AwaitWorkers(() => first.Menu.Rows("voices").Any(v => v.S("id") == id),"shared menu");
            SetOption(other,"qqTtsZh",id);
            AwaitWorkers(() => Report(other).S("qqTtsZh") == id,"local QQ selection");
            Check(Report(first).S("qqTtsZh") == "@call" && VoiceUsageNotice(id).Contains("小满"),"independent QQ choices");
            ChangeClip(id,3,"rename","薄荷");
            AwaitWorkers(() => first.Menu.Rows("voices").Any(v => v.S("id") == id && v.S("name") == "薄荷"),"rename propagation");
            var next = Path.Combine(repo,"next.wav");
            var bytes = File.ReadAllBytes(file);
            bytes[44] = 12;
            File.WriteAllBytes(next,bytes);
            var replacement = ImportClip(next,"新月","zh",4);
            AwaitWorkers(() => first.Menu.Rows("voices").Length == 2,"second clip");
            SetOption(other,"ttsJa",id);
            SetOption(first,"ttsZh",id);
            AwaitWorkers(() => Report(other).S("ttsJa") == id && Report(first).S("ttsZh") == id,"cross-profile choices");
            var notice = VoiceUsageNotice(id,true);
            Check(new[] {"小满","Astra","新月","日语暂无"}.All(notice.Contains),"removal notice "+notice);
            notice = VoiceUsageNotice(id,true,"ja");
            Check(!notice.Contains("日语") && notice.Contains("QQ 中文") && notice.Contains("中文改用「新月」"),"language-only replacement");
            ChangeClip(id,51,"update","薄荷","ja");
            AwaitWorkers(() => Report(first).S("ttsZh") == replacement,"language propagation");
            Check(Report(other).S("ttsJa") == id && Report(other).S("qqTtsZh") == replacement &&
                Report(first).S("qqTtsZh") == "@call","do not replace the retained language");
            ChangeClip(id,52,"update","薄荷","both");
            AwaitWorkers(() => first.Menu.Rows("voices").Any(v => v.S("id") == id && !v.B("language")),"expand language");
            Check(Report(other).S("qqTtsZh") == replacement && Report(first).S("ttsZh") == replacement,"preserve original selection");
            SetOption(other,"qqTtsZh",id);
            SetOption(first,"ttsZh",id);
            AwaitWorkers(() => Report(other).S("qqTtsZh") == id && Report(first).S("ttsZh") == id,"select again");
            ChangeClip(id,6,"remove");
            AwaitWorkers(() => Report(first).S("ttsZh") == replacement,"clip removal refresh");
            Check(Report(other).S("qqTtsZh") == replacement && Report(other).S("ttsJa") == "" &&
                Report(first).S("qqTtsZh") == "@call","fallback after deletion");
            StopWorker(other.Id);
            Check(VoiceUsageNotice(replacement).Contains("小满"),"paused user visible");
            ShowProfile("astra");
            ChangeClip(replacement,7,"remove");
            var usage = ReadLogin(UsagePath(other.Id)).O("changes").O("qqTtsZh");
            Check(usage.S("from") == replacement && usage.S("to") == "","queue for paused profile");
            ShowProfile(second.S("id"));
            AwaitWorkers(() => Active.Phase == "answered","resume profile after removal");
            Check(Report(Active).S("qqTtsZh") == "" && !ReadLogin(UsagePath(activeId)).Has("changes") &&
                Active.NativeMenu.O("tuning").I("gain") == -2,"apply deferred change and keep tuning");
        }


        void CheckSubscriber(Slot first,Obj primary,Obj second)
        {
            string id = NewId();
            var sub = NewProfile(id,"小雨");
            sub.Merge(J("useEnv",false,"callSource","subscription"));
            book.Add(sub);
            StartWorker(sub);
            var s = SlotFor(id);
            AwaitWorkers(() => s.Phase == "local","subscription phone only");
            var r = Report(s);
            Check(r.B("callAvailable") && r.S("chatSource") == "api" && r.S("callSource") == "subscription","no chat key required");
            Check(r.D("sightActive") == 2.5 && r.I("sightIdle") == 6 && s.Menu.O("ranges").O("sightActive").I("decimals") == 1,"sight menu");
            Check(r.S("asrModel") == "sensevoice" && !s.Menu.O("engines").B("qwenAsr") && r.I("asrPauseMs") == 600 &&
                r.S("senseLanguage") == "zh" && s.Menu.O("ranges").O("asrPauseMs").S("unit") == "毫秒","recognition defaults");
            SetOption(s,"asrPauseMs",420);
            SetOption(s,"senseLanguage","auto");
            SetOption(s,"asrModel","qwen3-asr-0.6b-int8");
            SetOption(s,"sightActive",1.2);
            SetOption(s,"sightIdle",25.7);
            AwaitWorkers(() => Report(s).D("sightActive") == 1.2 && Report(s).D("sightIdle") == 25.7,"change sight preferences");
            Check(Report(first).D("sightActive") == 2.5 && Report(first).I("sightIdle") == 6 &&
                Report(first).S("asrModel") == "sensevoice" && Report(first).I("asrPauseMs") == 600 && Report(first).S("senseLanguage") == "zh",
                "do not share sight or ASR preferences");
            StopWorker(id);
            sub.Merge(J("chatSource","subscription","subscriptionChatModel","fixture-chat","subscriptionCallModel","fixture-vision",
                "subscriptionChatEffort","high","subscriptionCallEffort","medium"));
            SaveBook(new[] {primary,second,sub});
            ReadBook();
            sub = Entry(id);
            Check(sub.S("subscriptionChatModel") == "fixture-chat" && sub.S("subscriptionCallModel") == "fixture-vision","persist subscription models");
            StartWorker(sub);
            s = SlotFor(id);
            AwaitWorkers(() => s.Phase == "local","subscription restore");
            r = Report(s);
            Check(r.D("sightActive") == 1.2 && r.D("sightIdle") == 25.7 && r.S("asrModel") == "qwen3-asr-0.6b-int8" &&
                r.I("asrPauseMs") == 420 && r.S("senseLanguage") == "auto","restore local recognition");
            Check(r.I("contextWindow") == 272000 && r.I("contextTrigger") == 223040,"subscription budget");
            Check(r.B("callAvailable") && r.S("webMode") == "off" && r.S("qqState") == "unbound" &&
                r.S("chatModel") == "ChatGPT 订阅 · fixture-chat" && s.Menu.Rows("captionModels").Length == 1,"keyless local companion");
            StopWorker(id);
            sub["subscriptionWindow"] = 360000;
            SaveBook(book);
            ReadBook();
            sub = Entry(id);
            Check(sub.I("subscriptionWindow") == 360000 && sub.S("subscriptionCallEffort") == "medium","manual budget and effort");
            SaveLogin(J("appId","subscriber","appSecret","mock","userOpenid","owner"),LoginPath(id));
            for (int count=1; count<=2; count++)
            {
                StartWorker(sub);
                s = SlotFor(id);
                AwaitWorkers(() => s.Phase == "answered","subscription reply");
                r = Report(s);
                Check(r.I("contextWindow") == 360000 && r.D("sightActive") == 1.2 && r.D("sightIdle") == 25.7 &&
                    r.I("turns") == count && r.B("callAvailable"),"bound subscription survives restarts");
                StopWorker(id);
            }
        }
    }
}
