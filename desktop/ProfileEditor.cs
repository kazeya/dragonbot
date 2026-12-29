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
        Obj profileDraft;
        bool profileNew, routeDirty, settingSection, hasDeepKey;
        void ProfileMessage(string text, bool problem = false)
        {
            uiCompanionMessage.Text = text;
            uiCompanionMessage.Foreground = ColorBrush(problem ? "#AA4051" : "#626580");
        }
        bool ConfirmProfileDiscard()
        {
            return !profileDirty || Ask("这位伙伴还有未保存的设置。要放弃修改吗？","伙伴管理");
        }
        bool ConfirmOtherWork()
        {
            if (nativeRequest != null && nativeRequest.S("action") == "create" &&
                !Ask("正在创建项目声线。现在退出，已创建的声线可能来不及保存到本机。确定退出吗？","设计声线")) return false;
            return !PeerBusy() || Ask("其他伙伴还有通话或任务正在进行。退出会一起中断，确定退出吗？","伙伴管理");
        }
        void ProfileSection(bool api)
        {
            settingSection = true;
            try
            {
                uiCompanionApi.IsChecked = api;
                uiCompanionIdentity.IsChecked = !api;
            }
            finally { settingSection = false; }
            Show(uiCompanionIdentityForm,!api);
            Show(uiCompanionApiForm,api);
            uiCompanionScroll.ScrollToTop();
            if (api) RequestModels(true);
            else { StopLookup(); CloseModelChoices(); }
        }
        void ProfileHints()
        {
            var entry = profileDraft;
            if (entry == null) return;
            string who = uiCompanionName.Text.Trim();
            uiCompanionEditTarget.Text = who == "" ? "新伙伴" : profileNew ? "新建 · "+who : who;
            uiCompanionEditTarget.ToolTip = uiCompanionEditTarget.Text;
            bool original = entry.S("id") == "astra" && uiCompanionName.Text == "Astra";
            uiCompanionGreetingTip.Text = DefaultGreeting(entry,who);
            Show(uiCompanionGreetingTip,uiCompanionGreeting.Text == "");
            uiCompanionChatTip.Text = "填写模型 ID";
            uiCompanionVoiceModelTip.Text = routes.S("voice") == "custom" && routes.S("chat") == "custom" ? "跟随聊天模型" : "填写模型 ID";
            uiCompanionAuxTip.Text = routes.S("aux") == "custom" ? (routes.S("chat") == "custom" ? "跟随聊天模型" : "填写模型 ID") : "自动";
            foreach (var f in fields.Values)
            {
                Show(f.Tip,f.Box.Text == "");
                f.Box.ToolTip = f.Box.Text;
                f.Choice.ToolTip = Selected(f.Choice).Hint;
            }
            string hint = !IsLiveModel() ? "通话用本地识别和配音，通话模型负责回复，辅助模型负责看图、表情动作和通话整理。" :
                routes.S("voice") == "subscription" ? "GPT-Live 订阅实时回答，辅助模型负责看图、表情动作、翻译、委托和通话整理。" :
                "GPT-Live 直接听和看，辅助模型负责翻译、委托和通话整理。";
            if ((routes.S("chat") == "deepseek" && RoleModel("chat") == "deepseek-v4-pro") ||
                (routes.S("aux") == "deepseek" && RoleModel("aux") == "deepseek-v4-pro"))
                hint += " 图片交给 DeepSeek 时使用 Flash。";
            if (routes.S("aux") == "subscription" && !Selected(uiCompanionAuxChoice).Info.B("images",true))
                hint += " 当前辅助模型仅支持文字。";
            uiCompanionRoleHint.Text = hint;
            UpdateModelBudget();
            Show(uiCompanionFile,entry.S("id") == "astra");
            uiCompanionVoiceFile.Visibility = uiCompanionFile.Visibility;
            uiCompanionPersonaTip.Text = original ? "留空时使用原来的「人格设定.md」。在这里输入可以单独覆盖，不会改动原文件。" :
                "写下她的身份、性格和说话习惯。留空时使用通用的伙伴设定。";
            uiCompanionVoiceTip.Text = original && uiCompanionPersona.Text.Trim() == "" ? "留空时沿用「语音人格.md」。" : "留空时沿用聊天人格。可补充语速和说话习惯。";
            Show(uiCompanionPersonaTip,uiCompanionPersona.Text == "");
            Show(uiCompanionVoiceTip,uiCompanionVoiceStyle.Text == "");
            Show(uiCompanionEndpointTip,uiCompanionEndpoint.Text == "");
            foreach (var pair in loginFields)
            {
                var f = pair.Value;
                string route = pair.Key;
                bool saved = entry.B(f.Key);
                Show(f.Clear,saved);
                f.Box.IsEnabled = !On(f.Clear);
                Show(f.Tip,f.Box.SecurePassword.Length == 0);
                f.Tip.Text = On(f.Clear) ? "保存后清除这位伙伴的专用密钥" :
                    route == "custom" && saved && entry.S("endpoint") != EndpointText() ? "地址已更改，原密钥不会发往新地址" :
                    saved ? "已加密保存 · 输入新密钥即可更换" :
                    route == "openai" && On(uiCompanionUseEnv) && !string.IsNullOrEmpty(host.UserSetting("OPENAI_API_KEY")) ?
                    "正在使用 OPENAI_API_KEY" : route == "deepseek" && On(uiCompanionUseDeepLocal) && hasDeepKey ? "使用本机 DeepSeek 密钥 · 可单独填写" :
                    route == "custom" ? "本地服务无需密钥时可留空" : "粘贴当前服务的 API Key";
            }
            uiCompanionSave.IsEnabled = !bookFault && (profileDirty || profileNew);
            uiCompanionSave.Content = !On(uiCompanionEnabled) ? "保存并暂停" : "保存并应用";
            uiCompanionCancel.Content = profileNew ? "取消" : "还原";
            uiCompanionCancel.IsEnabled = profileNew || profileDirty;
            Show(uiCompanionUse,!profileNew);
            uiCompanionUse.Content = entry.S("id") == activeId ? "返回面板" : "切换到她";
        }
        bool GreetingOnly()
        {
            var d = profileDraft;
            return !profileNew && !routeDirty && uiCompanionGreeting.Text != d.S("greeting") &&
                uiCompanionName.Text == d.S("name") && On(uiCompanionEnabled) == d.B("enabled") &&
                Selected(uiCompanionAvatar).Id == d.S("avatar") && NormalizeLines(uiCompanionPersona.Text) == NormalizeLines(d.S("personality")) &&
                NormalizeLines(uiCompanionVoiceStyle.Text) == NormalizeLines(d.S("voiceStyle"));
        }
        void ProfileDirty(bool routeChanged = false)
        {
            if (profileSync || profileDraft == null) return;
            if (routeChanged) routeDirty = true;
            if (!profileDirty) { profileDirty = true; WriteState(state); }
            ProfileHints();
            ProfileMessage(profileNew ? "保存后即可使用。想在 QQ 私聊，稍后在「概览」绑定。" :
                GreetingOnly() ? "问候语只在面板上显示。清空后保存可恢复默认。" : "保存后只重启这位伙伴，其他伙伴继续运行。");
        }
        void ClearProfileEditor()
        {
            profileSync = true;
            try
            {
                StopLookup();
                profilePanel = "";
                profileDraft = null;
                profileDirty = profileNew = routeDirty = false;
                routeDrafts.Clear();
                routes.Clear();
                catalogs.Clear();
                CloseModelChoices();
                foreach (var login in loginFields.Values) login.Box.Clear();
                foreach (var field in fields.Values)
                {
                    field.Choice.Items.Clear();
                    field.Box.ToolTip = field.Choice.ToolTip = null;
                    SetField(field.Box,"");
                }
                foreach (var field in new[] {uiCompanionName,uiCompanionGreeting,uiCompanionPersona,uiCompanionVoiceStyle,uiCompanionEndpoint,uiCompanionWindow})
                    SetField(field,"");
                uiCompanionList.Items.Clear();
                uiCompanionEditTarget.Text = "";
                uiCompanionEditTarget.ToolTip = null;
                WriteState(state);
            }
            finally { profileSync = false; }
        }
        void OpenProfile(string id, bool api = false, bool whale = false)
        {
            StopLookup();
            profileSync = true;
            try
            {
                profileNew = string.IsNullOrEmpty(id);
                var entry = !profileNew ? Entry(id) : whale ? NewWhale() : NewProfile(NewId(),"");
                if (entry == null) throw new InvalidDataException();
                profilePanel = entry.S("id");
                profileDraft = entry;
                profileDirty = routeDirty = false;
                UpdateCompanionList();
                foreach (var f in loginFields.Values) { f.Box.Clear(); f.Clear.IsChecked = false; }
                uiCompanionUseEnv.IsChecked = entry.B("useEnv");
                uiCompanionUseDeepLocal.IsChecked = entry.B("useDeepLocal");
                hasDeepKey = File.Exists(Path.Combine(dir,"deepseek.dpapi")) ||
                    !string.IsNullOrEmpty(host.UserSetting("DEEPSEEK_API_KEY"));
                uiCompanionEnabled.IsChecked = entry.B("enabled");
                LoadModelDrafts(entry);
                routes.Clear();
                catalogs.Clear();
                pickRole = "chat";
                foreach (var provider in Providers) ResetModels(provider);
                uiCompanionCustomProtocol.SelectedValue = entry.S("customProtocol");
                SetField(uiCompanionName,entry.S("name"));
                SetField(uiCompanionGreeting,entry.S("greeting"));
                SetField(uiCompanionPersona,entry.S("personality"));
                SetField(uiCompanionVoiceStyle,entry.S("voiceStyle"));
                SetField(uiCompanionEndpoint,entry.S("endpoint"));
                foreach (string role in Roles)
                {
                    string route = role == "aux" ? AuxSource(entry) : entry.S(Sources.S(role));
                    SetRoute(role,route == "api" ? "openai" : route);
                }
                ShowProviderFields();
                UpdateAvatars(entry.S("avatar"));
                ProfileSection(api);
                ProfileHints();
                if (bookFault) ProfileMessage("无法解密伙伴配置。已停止保存，请用原 Windows 账户打开。",true);
                else if (whale) ProfileMessage("预选 DeepSeek Flash，暂时没有密钥可以关掉「启用」再保存。形象请在「安装环境」选 11。");
                else if (profileNew) ProfileMessage("每位伙伴都有独立记忆。QQ 可选，在「模型与密钥」选择服务。");
                else ProfileMessage("切换面板不会中断其他伙伴。每位伙伴都可以单独绑定 QQ。");
                WriteState(state);
            }
            finally { profileSync = false; }
        }

        void SaveProfile()
        {
            var was = profileDraft;
            if (was == null || bookFault) return;
            string id = was.S("id");
            if (Busy(SlotFor(id)) || nativeRequest != null || pendingUpdate.HasValue || pendingDesktop != "" || phoneAction != "" || memoryFlight != null)
            {
                ProfileMessage("请等当前任务完成，或先结束这位伙伴的通话和邀请，再保存。",true);
                return;
            }
            string name = uiCompanionName.Text.Trim();
            if (name == "" || name == "你" || book.Any(e => e.S("id") != id && string.Equals(e.S("name"),name,StringComparison.OrdinalIgnoreCase)))
            {
                ProfileSection(false);
                ProfileMessage("请填写不重复的名字，不能用「你」。",true);
                return;
            }
            var next = was.Clone();
            next["greeting"] = uiCompanionGreeting.Text.Trim();
            if (GreetingOnly())
            {
                try { SaveBook(book.Select(e => e.S("id") == id ? next : e)); }
                catch { ProfileMessage("问候语保存失败，原设置已保留。",true); return; }
                profileDraft = next;
                profileDirty = false;
                if (id == activeId && (state == "local" || (state == "online" && !stats.B("waiting")))) uiGreeting.Text = Greeting(next);
                profileSync = true;
                try { SetField(uiCompanionGreeting,next.S("greeting")); }
                finally { profileSync = false; }
                ProfileHints();
                ProfileMessage("面板问候语已保存。");
                WriteState(state);
                return;
            }
            next["name"] = name;
            next["enabled"] = On(uiCompanionEnabled);
            next["avatar"] = Selected(uiCompanionAvatar).Id;
            next["personality"] = NormalizeLines(uiCompanionPersona.Text).Trim();
            next["voiceStyle"] = NormalizeLines(uiCompanionVoiceStyle.Text).Trim();
            if ((routeDirty || profileNew || (next.B("enabled") && !was.B("enabled"))) && !SaveRoutes(next)) return;
            try
            {
                var test = LocalCheck(J("action","validate","profile",PublicProfile(next)));
                if (!test.B("ok")) throw new InvalidDataException();
                if (routes.Values.Contains("custom")) next["endpoint"] = test.S("endpoint");
            }
            catch { ProfileMessage("检查名字、人格、模型和接口地址。请不要把密钥写进这些字段。",true); return; }
            if (!ConfirmProviderSwitch(next) || was != profileDraft) return;
            if (Busy(SlotFor(id)))
            {
                ProfileMessage("这位伙伴刚刚开始处理新任务，请稍后再保存。",true);
                return;
            }
            var profiles = book.Select(e => e.S("id") == id ? next : e).ToList();
            if (profileNew) profiles.Add(next);
            try { SaveBook(profiles); }
            catch { ProfileMessage("保存失败，请检查 Windows 账户或磁盘。原设置保留。",true); return; }
            profileDirty = false;
            ShowProfile(id,true);
            Feedback("伙伴配置已在本机加密保存。");
        }
        void OpenPersona(bool voice)
        {
            var entry = Entry();
            if (entry.S("id") == "astra" && entry.S("name") == "Astra" && !entry.B("personality") && (!voice || !entry.B("voiceStyle")))
                OpenDocument(voice ? "语音人格.md" : "人格设定.md");
            else
            {
                View("Companions");
                if (tab == "Companions") (voice ? uiCompanionVoiceStyle : uiCompanionPersona).Focus();
            }
        }
        void WireProfiles()
        {
            WireModels();
            uiSetupCompanion.Click += delegate
            {
                View("Companions");
                if (tab != "Companions") return;
                ProfileSection(state != "paused");
                if (state != "noKey") return;
                ProfileMessage("请选择接入方式，再设置这位伙伴使用的模型。");
                uiCompanionChatSource.Focus();
                uiCompanionScroll.ScrollToTop();
            };
            uiCompanionHub.Click += delegate { View(tab == "Companions" ? "Home" : "Companions"); };
            uiCompanionIdentity.Checked += delegate { if (!settingSection) ProfileSection(false); };
            uiCompanionApi.Checked += delegate { if (!settingSection) ProfileSection(true); };
            uiCompanionList.SelectionChanged += delegate
            {
                var row = uiCompanionList.SelectedItem as ProfileRow;
                if (profileSync || row == null || row.Id == profilePanel) return;
                if (ConfirmProfileDiscard()) OpenProfile(row.Id); else UpdateCompanionList();
            };
            uiCompanionNew.Click += delegate { if (ConfirmProfileDiscard()) OpenProfile(""); };
            uiCompanionWhale.Click += delegate
            {
                if (!ConfirmProfileDiscard()) return;
                try { OpenProfile("",false,true); }
                catch { ProfileMessage("无法读取大肥鱼预设，请检查 prompts 目录下的两份大肥鱼设定。",true); }
            };
            uiCompanionCancel.Click += delegate
            {
                if (profileNew) OpenProfile(activeId); else OpenProfile(profilePanel,On(uiCompanionApi));
            };
            uiCompanionUse.Click += delegate { if (!profileNew) ShowProfile(profilePanel); };
            uiCompanionSave.Click += delegate { SaveProfile(); };
            uiCompanionFile.Click += delegate { OpenDocument("人格设定.md"); };
            uiCompanionVoiceFile.Click += delegate { OpenDocument("语音人格.md"); };
            uiCompanionReloadAvatar.Click += delegate { UpdateAvatars(Selected(uiCompanionAvatar).Id); };
            uiCompanionAvatar.SelectionChanged += delegate { ProfileDirty(); };
            uiCompanionEnabled.Checked += delegate { ProfileDirty(); };
            uiCompanionEnabled.Unchecked += delegate { ProfileDirty(); };
            foreach (var field in new[] {uiCompanionName,uiCompanionGreeting,uiCompanionPersona,uiCompanionVoiceStyle})
                field.TextChanged += delegate { ProfileDirty(); };
        }
    }
}
