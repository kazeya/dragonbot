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
        void Command(string type,string action)
        {
            var message = ReadPacket();
            Check(message.S("type") == type && message.S("action") == action,type+" action "+action);
        }
        void CheckCalls()
        {
            string fragment = "/#"+new string('a',48);
            string url = "http://127.0.0.1:5200"+fragment;
            string studio = "http://127.0.0.1:65535"+fragment;
            var qr = Enumerable.Repeat(new string('1',21),21).ToArray();
            var ready = J("phase","ready","desktop",true,"localUrl",url);
            ReceiveLive(ready);
            ReceiveStudio(J("localUrl",studio));
            Check(OS.Links.Count == 0,"unsolicited links");
            LiveView("idle");
            Click(uiDesktopVoice);
            SendLive("desktop-video");
            Command("call","desktop-voice");
            NoCommands();
            LiveView("opening",null,true);
            ReceiveLive(ready);
            ReceiveLive(ready);
            Check(OS.Links.SequenceEqual(new[] {url}) && pendingDesktop == "" && LiveBusy,"launch once");
            LiveView("active",null,true);
            Check(!uiDesktopVideo.IsEnabled && (string)uiLiveEnd.Content == "挂断电话","busy state");
            Click(uiLiveEnd);
            Command("call","end");
            LiveView("ended",null,true);
            Click(uiDesktopVideo);
            Command("call","desktop-video");
            LiveView("opening",null,true,true);
            ReceiveLive(ready);
            Command("call","end");
            Check(OS.Links.Count == 1 && launchFailed,"mismatched call type");
            ReceiveLive(J("phase","failed","desktop",true,"portUnavailable",true));
            Check(uiLiveHint.Text.Contains("5200"),"busy call port");
            Click(uiDesktopVideo);
            Command("call","desktop-video");
            LiveView("opening",null,true,true);
            Click(uiLiveEnd);
            Command("call","end");
            ready["video"] = true;
            ReceiveLive(ready);
            Check(OS.Links.Count == 1,"late call after cancel");
            LiveView("ended");
            Click(uiOpenAvatarStudio);
            Click(uiOpenAvatarStudio);
            Check(ReadPacket().S("type") == "avatarStudio","studio click");
            NoCommands();
            ReceiveStudio(J("localUrl",studio));
            ReceiveStudio(J("localUrl",studio));
            Check(OS.Links.SequenceEqual(new[] {url,studio}),"one studio request");
            foreach (string link in new[] {"https://example.invalid"+fragment,"http://localhost:5200"+fragment,
                "http://127.0.0.1:65536"+fragment,url+"?query",url+"\n",url.Substring(0,url.Length-2)})
                Check(!ValidStudioUrl(link) && !ValidCallUrl(link),"reject invalid URL");
            ReceivePhone(J("result","ready","mode","quick","port",5555));
            uiPhoneFixed.IsChecked = true;
            uiPhoneHost.Text = "call.example.com";
            uiPhoneToken.Password = "OnlyTest123";
            foreach (string port in new[] {"5200","1023","65536","-50","01"})
            {
                uiPhonePort.Text = port;
                Click(uiPhoneSave);
                Check(phoneAction == "","invalid fixed port");
            }
            NoCommands();
            uiPhonePort.Text = "5400";
            Click(uiPhoneSave);
            var save = ReadPacket();
            Check(save.S("type") == "phoneTunnel" && save.S("action") == "save" && save.S("mode") == "fixed" &&
                save.S("token") == "OnlyTest123" && save.I("port") == 5400 && !uiLiveStart.IsEnabled,"fixed tunnel payload");
            var fixedMode = J("result","saved","mode","fixed","port",5400,"hostname","call.example.com","hasToken",true);
            ReceivePhone(fixedMode);
            Check(TokenLength() == 0 && uiPhoneTest.IsEnabled && !uiPhoneSave.IsEnabled,"clear password and enable test");
            Click(uiPhoneTest);
            Command("phoneTunnel","test");
            ReceivePhone(J("result","verifying"));
            Click(uiPhoneTest);
            Command("phoneTunnel","cancel");
            ReceivePhone(J("result","cancelled"));
            uiPhoneToken.Password = "UnusedToken";
            uiPhoneExternal.IsChecked = true;
            Check(TokenLength() == 0,"external connector clears token");
            ReceivePhone(fixedMode);
            Click(uiLiveStart);
            Command("call","new");
            ReceiveLive(J("phase","opening","fixed",true));
            ReceiveLive(J("phase","ready","fixed",true,"matrix",qr,"expiresAt",EpochMs+120000));
            Check(uiLiveQr.Source != null && uiLiveLimit.Text.Contains("邀请剩余") && !uiPhoneTest.IsEnabled,"single-use invite");
            ReceiveLive(J("phase","failed","fixed",true,"phoneIssue","route"));
            Check(uiLiveHint.Text.Contains("域名") && uiLiveQr.Source == null,"route troubleshooting");
            OS.Answer = false;
            Click(uiPhoneClear);
            NoCommands();
            OS.Answer = true;
            Click(uiPhoneClear);
            Command("phoneTunnel","clear");
            ReceivePhone(J("result","cleared","mode","quick"));
            Check(On(uiPhoneQuick) && !On(uiPhoneFixed),"return to temporary tunnel");
            var status = File.ReadAllText(Path.Combine(dir,"status.json"));
            Check(!status.Contains(fragment) && !status.Contains("OnlyTest123") && !status.Contains("call.example.com"),"status privacy");
            Click(uiBiliSign);
            Command("bili","login");
            ReceiveBili(J("phase","qr","matrix",qr));
            Check(uiBiliQr.Source != null && uiBiliScan.Visibility == Visibility.Visible,"second QR login");
            Click(uiBiliCancel);
            Command("bili","cancel");
            ReceiveBili(J("phase","paused","signed",true,"paused",true,"name","测试号","replyCount",3,"commentCount",1));
            Check(uiBiliQr.Source == null && uiBiliName.Text.Contains("测试号") && uiBiliCounts.Text.Contains("3 条") &&
                uiBiliResume.Visibility == Visibility.Visible,"named paused account");
            Click(uiBiliResume);
            Command("bili","resume");
            Click(uiBiliExit);
            Command("bili","logout");
            ReceiveBili(J("phase","storage"));
            Check(!uiBiliSign.IsEnabled,"unreadable login storage");
            NoCommands();
        }
    }
}
