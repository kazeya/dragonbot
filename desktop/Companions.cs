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
        bool subscriptionCall, localAsrCall, fixedCaption, profileSync, profileDirty;
        string localAsrLabel = "", profilePanel = "", initialCompanion = "";

        void ActivateProfile(string id)
        {
            var entry = Entry(id);
            if (entry == null) throw new InvalidDataException("Missing profile");
            activeId = id;
            subscriptionCall = entry.S("callSource") == "subscription";
            localAsrCall = entry.B("localAsr");
            fixedCaption = localAsrCall || AuxSource(entry) != "api" || entry.B("apiAuxModel");
            switch (entry.S("callSource"))
            {
                case "deepseek": localAsrLabel = "DeepSeek"; break;
                case "api": localAsrLabel = "OpenAI API"; break;
                case "custom": localAsrLabel = "兼容接口"; break;
                default: localAsrLabel = "订阅"; break;
            }
            bool astra = id == "astra" && entry.S("name") == "Astra";
            uiArt.Source = astra ? primaryArt : null;
            uiWordmark.Text = entry.S("name");
            uiWordmark.ToolTip = uiWordmark.Text;
            string model;
            switch (entry.S("chatSource"))
            {
                case "subscription": model = entry.Or("subscriptionChatModel","ChatGPT 订阅"); break;
                case "deepseek": model = entry.S("deepseekChatModel"); break;
                case "custom": model = entry.S("customModel"); break;
                default: model = entry.S("model") == "gpt-6.3-astra" ? "GPT-6.3 Astra" : entry.S("model"); break;
            }
            uiChatModelName.Text = model;
            uiChatModelName.ToolTip = entry.S("chatSource") == "subscription" && entry.B("subscriptionChatModel") ?
                "ChatGPT 订阅 · " + model : model;
            uiCompanionHubLabel.Text = book.Count > 1 ? "伙伴管理 · " + book.Count : "伙伴管理";
            uiPersonaHint.Text = astra && !entry.B("personality") ? "聊天和原生通话共用这份设定，下次聊天或通话时生效。" :
                "在「伙伴管理」中修改 " + entry.S("name") + " 的独立设定。";
            uiPersona.IsEnabled = true;
            uiMemoryReplyLabelText.Text = entry.S("name");
            window.Title = "DragonBot · " + entry.S("name");
        }

        bool HasCredentials(Obj e)
        {
            return (!In("deepseek",e.S("chatSource"),e.S("callSource"),AuxSource(e)) || DeepSeekKey(e) != "") &&
                (e.S("chatSource") != "api" || e.S("callSource") != "api" || OpenAIKey(e) != "");
        }
        void SelectInitial(string preferred)
        {
            initialCompanion = preferred;
            var enabled = book.Where(e => e.B("enabled")).ToList();
            var chosen = enabled.FirstOrDefault(e => e.S("id") == preferred) ?? enabled.FirstOrDefault(HasCredentials)
                ?? enabled.FirstOrDefault() ?? book[0];
            ActivateProfile(chosen.S("id"));
        }

        void ShowProfile(string id, bool restart = false)
        {
            if (nativeRequest != null || pendingUpdate.HasValue || phoneAction != "" || pendingDesktop != "" ||
                memoryFlight != null || importPanel != null)
            {
                Feedback("正在处理上一项操作，请稍后切换。",true);
                return;
            }
            View("Home");
            if (tab != "Home") return;
            ActivateProfile(id);
            if (restart || !slots.ContainsKey(id)) { Restart(); return; }
            Slot s = Active;
            replaying = true;
            try
            {
                InitializeBridgeDisplay();
                if (s.Menu != null) ReceiveState(s.Menu);
                if (s.NativeMenu != null) SetNativeMenu(s.NativeMenu);
                if (s.Phone != null) ReceiveState(s.Phone);
                if (s.Report != null)
                {
                    var snapshot = s.Report.Clone();
                    snapshot["type"] = NeedsConnection(s.Phase) ? "online" : s.Phase;
                    ReceiveState(snapshot);
                }
                if ((s.Report == null || NeedsConnection(s.Phase)) && s.Last != null && s.Last.S("type") != "loading")
                    ReceiveState(s.Last);
                foreach (var part in new[] {s.Bili,s.Sources,s.Speech,s.Live,s.Delivery}) if (part != null) ReceiveState(part);
                WriteState(state);
            }
            finally { replaying = false; }
        }

        sealed class ProfileRow
        {
            public string Id { get; set; }
            public string Title { get; set; }
            public string Status { get; set; }
            public string Color { get; set; }
        }

        ProfileRow CompanionStatus(Obj e)
        {
            var s = SlotFor(e.S("id"));
            string qq = s.Report == null ? "" : s.Report.S("qqState");
            string label = !e.B("enabled") ? "已暂停" : s.LivePhase == "active" ? "通话中" :
                In(s.LivePhase,"opening","ready","connecting") ? "通话邀请" :
                In(s.Phase,"qr","pair","refresh","binding","chooseBot") ? "绑定中" :
                s.Phase == "noKey" ? "待配密钥" : In(s.Phase,"loading","connecting","retry") ? "连接中" :
                s.Phase == "" || NeedsConnection(s.Phase) ? "未连接" : Working(s.Phase) ? "回复中" :
                qq == "unbound" ? "已就绪" : qq == "paused" ? "QQ 已暂停" : s.Phase == "local" ? "QQ 离线" : "QQ 在线";
            string color = In(label,"通话中","回复中","已就绪","QQ 在线","通话邀请") ? "#18AC83" :
                In(label,"已暂停","QQ 已暂停") ? "#999BB5" : "#CA9133";
            return new ProfileRow { Id = s.Id, Title = e.S("name"), Color = color,
                Status = label + (s.Id == activeId ? " · 当前" : "") };
        }

        void UpdateCompanionList()
        {
            bool before = profileSync;
            profileSync = true;
            try
            {
                var rows = book.Select(CompanionStatus).ToList();
                var existing = uiCompanionList.Items;
                if (existing.Count != rows.Count || rows.Where((r,i) => {
                    var old = existing[i] as ProfileRow;
                    return old == null || old.Status != r.Status || old.Title != r.Title || old.Id != r.Id;
                }).Any())
                {
                    existing.Clear();
                    foreach (var row in rows) existing.Add(row);
                }
                uiCompanionList.SelectedIndex = rows.FindIndex(r => r.Id == profilePanel);
                Show(uiCompanionWhale,!bookFault && !book.Any(e => e.S("name") == "大肥鱼"));
                uiCompanionCount.Text = "我的伙伴 · " + rows.Count;
            }
            finally { profileSync = before; }
        }
    }
}
