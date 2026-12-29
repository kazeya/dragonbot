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
        System.Media.SoundPlayer sample;
        MemoryStream trialStream;
        DateTime sampleUntil, auditionUntil;
        string sampleKind = "", sampleChoice = "", sampleLanguage = "";
        int auditionSerial;
        Obj audition;

        static Geometry PlaybackIcon(bool playing)
        {
            return Geometry.Parse(playing ? "M2 1 H14 V13 H2 Z" : "M2 1 L12 7 L2 13 Z");
        }
        string SampleLabel()
        {
            if (In((string)uiCenterVoice.Tag,"ttsJa","ttsZh")) return "参考音";
            if (sampleKind == "voiceChoice")
            {
                if (audition != null) return "取消试听";
                if (trialStream != null) return "停止播放";
            }
            return On(uiSoundVc) ? "试听变声" : "试听原生";
        }
        void UpdateTrialLabel()
        {
            bool qq = sampleKind == "qqVoiceId";
            uiQQTrialLabel.Text = qq && audition != null ? "取消试听" : qq && trialStream != null ? "停止" : "试听";
            uiQQTrialGlyph.Data = PlaybackIcon(qq && (audition != null || trialStream != null));
            uiCenterTrial.Content = audition != null ? "取消试听" : trialStream != null ? "停止播放" : "合成试听";
            string kind = (string)uiCenterVoice.Tag;
            if (kind == "voiceChoice") { UpdateNativeTrial(); return; }
            string lang = kind == "ttsJa" ? "ja" : "zh";
            uiCenterTrialInfo.Text = kind == "subscription" ? "" : audition != null ? "正在准备本机声线…" :
                trialStream != null ? "正在播放问候语" : uiCenterVoice.SelectedIndex < 0 ? "请先选择声线" :
                !HasModel(Tag(uiCenterVoice),lang) ? "尚未配置所选模型" : "用当前声线说句问候";
        }
        void StopSample()
        {
            if (sample != null)
            {
                try { sample.Stop(); sample.Dispose(); } catch {}
                sample = null;
            }
            var job = audition;
            audition = null;
            if (job != null)
            {
                try
                {
                    WriteLine((Process)job["worker"],job.B("native") ?
                        J("type","nativeVoice","action","cancel") : J("type","audition","cancel",true));
                }
                catch {}
            }
            if (trialStream != null) { trialStream.Dispose(); trialStream = null; }
            if (job != null && !quitting) WriteState(state);
            SendEnvelope(null);
            uiPreviewGlyph.Data = uiCenterGlyph.Data = PlaybackIcon(false);
            uiPreviewText.Text = "试听";
            sampleKind = sampleLanguage = sampleChoice = "";
            UpdateTrialLabel();
            uiCenterListenText.Text = SampleLabel();
            UpdateNativeTrial();
        }
        void PlayReference(string kind)
        {
            if (!In(kind,"ttsJa","ttsZh")) return;
            if (sample != null || audition != null)
            {
                bool same = trialStream == null && audition == null && sampleKind == kind;
                StopSample();
                if (same) return;
            }
            if (In(callPhase,"connecting","active") || !hasReport || pendingUpdate.HasValue) return;
            sampleKind = kind;
            sampleChoice = stats.S(kind);
            try
            {
                var clip = voiceClips.First(c => c.S("id") == sampleChoice);
                string path = clip.S("file");
                if (Path.GetFileName(path) != sampleChoice+".wav") throw new InvalidDataException();
                // Validate and play the same bytes even if a clip is replaced during playback.
                var bytes = File.ReadAllBytes(path);
                if (!string.Equals(Hash(bytes),clip.S("sha256"),StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException();
                uint rate = BitConverter.ToUInt32(bytes,28);
                if (rate < 8000 || rate > 3072000) throw new InvalidDataException();
                sample = new System.Media.SoundPlayer(new MemoryStream(bytes,false));
                sample.Load();
                if (bytes.Length < 8388608) SendEnvelope(bytes);
                host.Play(sample);
                sampleUntil = Now.AddSeconds(0.15 + bytes.Length/(double)rate);
                uiCenterGlyph.Data = PlaybackIcon(true);
                uiCenterListenText.Text = "停止";
            }
            catch { StopSample(); Feedback("无法播放本地示例，请检查试听文件和声音输出。",true); }
        }

        // Only 40 ms mouth-opening levels cross into the portrait, never the clip or its path.
        static int[] Envelope(byte[] wav)
        {
            if (wav == null || wav.Length < 46 || Encoding.ASCII.GetString(wav,0,4) != "RIFF" ||
                BitConverter.ToUInt16(wav,20) != 1 || BitConverter.ToUInt16(wav,34) != 16) return new int[0];
            int rate = BitConverter.ToInt32(wav,28);
            if (rate < 16000 || rate > 384000) return new int[0];
            int index = 12;
            while (index+8 < wav.Length && Encoding.ASCII.GetString(wav,index,4) != "data")
            {
                uint size = BitConverter.ToUInt32(wav,index+4);
                if (size > wav.Length-index-8) return new int[0];
                index += 8+(int)size+(int)(size%2);
            }
            if (index+8 >= wav.Length) return new int[0];
            int end = (int)Math.Min((long)wav.Length,index+8L+BitConverter.ToUInt32(wav,index+4));
            int step = (int)Math.Round(rate/50.0)*2, stride = Math.Max(2,(int)Math.Round(step/28.0)*2);
            var levels = new List<int>();
            for (int pos=index+8; pos<end && levels.Count<1500; pos+=step)
            {
                double power = 0;
                for (int k=pos; k<pos+step && k+1<end; k+=stride)
                {
                    double value = BitConverter.ToInt16(wav,k);
                    power += value*value;
                }
                levels.Add((int)Math.Round(Math.Min(98,Math.Max(0,(Math.Sqrt(power/14)-80)/48))));
            }
            return levels.ToArray();
        }
        void SendEnvelope(byte[] wav)
        {
            if (preview == null || preview.Phase != "ready") return;
            try { preview.View.CoreWebView2.PostWebMessageAsJson(Obj.Encode(Envelope(wav))); }
            catch {}
        }
        void StartLocalTrial()
        {
            if (audition != null || trialStream != null) { StopSample(); return; }
            if (!connected || LiveBusy) return;
            string choice, kind, language;
            if (tab == "Settings" && uiQQVoiceTrial.IsEnabled)
            {
                choice = stats.S("qqVoiceId"); kind = "qqVoiceId"; language = stats.S("qqVoiceLanguage");
            }
            else if (tab == "Live" && uiCenterTrial.IsEnabled)
            {
                choice = Tag(uiCenterVoice); kind = (string)uiCenterVoice.Tag; language = On(uiSoundZh) ? "zh" : "ja";
            }
            else return;
            if (choice == "" || !In(language,"ja","zh")) return;
            StopSample();
            sampleKind = kind;
            sampleChoice = choice;
            sampleLanguage = language;
            audition = J("request",++auditionSerial,"id",activeId,"worker",Active.Worker,"tab",tab);
            auditionUntil = Now.AddSeconds(85);
            UpdateTrialLabel();
            WriteState(state);
            try { Send(J("type","audition","request",auditionSerial,"voiceId",choice,"language",language)); }
            catch { StopSample(); Feedback("试听没有启动，请检查连接。",true); }
        }
        bool MatchesJob(Obj job, Obj item)
        {
            return job != null && job.I("request") == item.I("request") && job.V("worker") == Active.Worker && job.S("id") == activeId;
        }
        void ReceiveAudition(Obj item)
        {
            var job = audition;
            if (!MatchesJob(job,item)) return;
            audition = null;
            WriteState(state);
            if (tab != job.S("tab") || !connected || LiveBusy) { StopSample(); return; }
            if (item.S("result") != "ok")
            {
                StopSample();
                string why;
                switch (item.S("result"))
                {
                    case "cancelled": why = "已优先处理通话或 QQ 回复。"; break;
                    case "busy": why = "正在使用声线，请稍后再试。"; break;
                    case "missing": why = "请检查本地声线文件和合成组件。"; break;
                    default: why = "本机合成失败，请检查显存和模型文件。"; break;
                }
                Feedback(why,true);
                return;
            }
            try
            {
                int duration = item.I("duration");
                if (item.S("sound").Length > 3200000 || duration < 200 || duration > 25000) throw new InvalidDataException();
                byte[] bytes = Convert.FromBase64String(item.S("sound"));
                if (bytes.Length == 0 || bytes.Length > 2400000) throw new InvalidDataException();
                trialStream = new MemoryStream(bytes,false);
                sample = new System.Media.SoundPlayer(trialStream);
                sample.Load();
                SendEnvelope(bytes);
                host.Play(sample);
                sampleUntil = Now.AddMilliseconds(150+duration);
                UpdateTrialLabel();
                if (job.B("native")) UpdateNativeTrial();
            }
            catch { StopSample(); Feedback("无法播放试听音频，请检查声音输出。",true); }
        }
    }
}
