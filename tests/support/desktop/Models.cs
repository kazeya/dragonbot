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
        void Loaded(string route)
        {
            var c = catalogs[route];
            Until(() => c.Job == null,CompleteLookup,"model list "+route);
            Check(c.Loaded && c.Problem == "",route+" load "+c.Problem);
        }
        void SelectSources(string source)
        {
            foreach (var role in Roles) fields[role].Source.SelectedValue = source;
        }
        Obj ReadRoutes()
        {
            var e = profileDraft.Clone();
            e["name"] = uiCompanionName.Text.Trim();
            Check(SaveRoutes(e),"save provider roles "+uiCompanionMessage.Text);
            var profile = PublicProfile(e);
            var validation = LocalCheck(J("action","validate","profile",profile));
            Check(validation.B("ok"),"validate using actual companion parser "+validation+" "+profile);
            return e;
        }
        void ShowRoute(Obj entry,bool asr,bool conversion)
        {
            book[0] = entry;
            ActivateProfile("astra");
            SyncCallOptions();
            SetAvailable();
            Check((uiAsrSettings.Visibility == Visibility.Visible) == asr,"local ASR options");
            Check((uiSubscriptionSightOptions.Visibility != Visibility.Visible) == conversion,"picture options");
            foreach (var field in new FrameworkElement[] {uiNativeSettings,uiSoundVc,uiRvcSection,uiJumpToRvc,uiCenterRvcGroup})
                Check((field.Visibility == Visibility.Visible) == conversion,"only API conversion "+field.Name);
            Check(stats.S("callSound") == "vc","hide mode without changing it");
        }
        void CheckModels()
        {
            stats["callSound"] = "vc";
            var original = Entry();
            original.Merge(J("model","example-model","window",65000,"useDeepLocal",true));
            SaveLogin(J("version",1,"key","local-demo"),Path.Combine(dir,"deepseek.dpapi"));
            View("Companions");
            Check(!profileDirty && uiCompanionApiForm.Visibility == Visibility.Collapsed,"identity section");
            uiCompanionApi.IsChecked = true;
            Check(!profileDirty && uiCompanionApiForm.Visibility == Visibility.Visible,"keyboard section selection");
            foreach (var f in fields.Values) Check(Tag(f.Source) == "openai" && f.Source.Items.Count == 4,"source default");
            Loaded("openai");
            Check(!profileDirty && uiCompanionModel.Text == "example-model" && uiCompanionModelChoices.Visibility == Visibility.Collapsed &&
                uiCompanionVoiceEffort.Visibility == Visibility.Collapsed && RoleModel("voice") == LiveModel,"preserve API draft");
            ShowModels();
            Check(uiCompanionModels.Items.Count == 2,"chat-only model list");
            uiCompanionSearch.Text = "ENGine";
            Check(uiCompanionModels.Items.Count == 1 && (string)uiCompanionModels.Items[0] == "another-engine","search entire list");
            CloseModelChoices();
            RequestModels();
            uiCompanionCallSource.SelectedValue = "subscription";
            Check(catalogs["openai"].Job != null && catalogs["subscription"].Job != null,"parallel catalogs");
            Loaded("openai");
            Loaded("subscription");
            Check(catalogs["openai"].Ids[0] == "fixture-chat" && uiCompanionVoiceChoice.Items.Count == 5,"separate provider lists");
            SelectSources("subscription");
            Check(uiCompanionOpenCredentials.Visibility == Visibility.Collapsed && uiCompanionChatChoice.Visibility == Visibility.Visible &&
                uiCompanionCatalogHint.Text.Contains("支持实时语音") && RoleModel("voice") == "@live","subscription availability");
            uiCompanionChatChoice.SelectedValue = "fixture-chat";
            uiCompanionAuxChoice.SelectedValue = "fixture-vision";
            Check(uiCompanionChatEffort.Items.Count == 4 && uiCompanionAuxEffort.Items.Count == 3,"per-model effort levels");
            uiCompanionChatEffort.SelectedValue = "xhigh";
            uiCompanionAuxEffort.SelectedValue = "medium";
            uiCompanionChatChoice.SelectedValue = "fixture-text";
            Check(Selected(uiCompanionChatEffort).Unavailable && !SaveRoutes(original.Clone()),"unsupported effort rejected");
            uiCompanionChatChoice.SelectedValue = "fixture-chat";
            foreach (string invalid in new[] {"1","8100","9999.9","872001","abc"})
            {
                uiCompanionWindow.Text = invalid;
                Check(!SaveRoutes(original.Clone()),"budget rejected "+invalid);
            }
            Click(uiCompanionWindowAuto);
            Check(uiCompanionWindow.Text == "" && !uiCompanionWindowAuto.IsEnabled,"auto budget");
            uiCompanionWindow.Text = "426000";
            RequestModels();
            Loaded("subscription");
            var sub = ReadRoutes();
            Check(sub.I("subscriptionWindow") == 426000 && sub.S("subscriptionChatEffort") == "xhigh" &&
                sub.S("subscriptionCallEffort") == "medium" && sub.S("subscriptionCallModel") == "fixture-vision" &&
                sub.I("window") == 65000 && sub.S("openaiKey") == "test-only" && !sub.B("localAsr"),"retain both sets of options");
            ShowRoute(sub,false,false);
            OpenProfile("astra",true);
            Loaded("subscription");
            Check(!profileDirty && uiCompanionWindow.Text == "426000" && RoleModel("aux") == "fixture-vision","restore subscription draft");
            var catalog = catalogs["subscription"];
            ApplyCatalog("subscription",catalog,J("reason","login"));
            Check(RoleModel("aux") == "fixture-vision" && !profileDirty,"login failure preserves choices");
            ApplyCatalog("subscription",catalog,J("ok",true,"models",new[] {catalog.Rows[0]}));
            Check(Selected(uiCompanionAuxChoice).Label.Contains("列表外") && !profileDirty,"retain unavailable subscription models");
            RequestModels();
            Loaded("subscription");
            uiCompanionVoiceChoice.SelectedValue = "fixture-chat";
            uiCompanionVoiceEffort.SelectedValue = "high";
            var local = ReadRoutes();
            Check(local.B("localAsr") && PublicProfile(local).S("voiceModel") == "fixture-chat" &&
                PublicProfile(local).S("voiceEffort") == "high","local subscription");
            ShowRoute(local,true,false);
            uiCompanionChatSource.SelectedValue = "openai";
            Check(uiCompanionModel.Text == "example-model" && uiCompanionWindow.Text == "65000" && RoleModel("voice") == "fixture-chat","provider drafts");
            uiCompanionChatEffort.SelectedValue = "high";
            uiCompanionCallSource.SelectedValue = "openai";
            uiCompanionAuxSource.SelectedValue = "openai";
            uiCompanionAuxEffort.SelectedValue = "medium";
            var api = ReadRoutes();
            Check(api.S("apiChatEffort") == "high" && api.S("apiCallEffort") == "medium" &&
                api.I("subscriptionWindow") == 426000 && !api.B("localAsr"),"independent API settings");
            ShowRoute(api,false,true);

            uiCompanionChatSource.SelectedValue = "deepseek";
            uiCompanionCallSource.SelectedValue = "subscription";
            Loaded("deepseek");
            uiCompanionChatChoice.SelectedValue = "deepseek-v4-pro";
            uiCompanionChatEffort.SelectedValue = "max";
            uiCompanionWindow.Text = "1048577";
            uiCompanionVoiceChoice.SelectedValue = "fixture-chat";
            uiCompanionVoiceEffort.SelectedValue = "high";
            uiCompanionAuxModel.Text = "gpt-6-luna";
            uiCompanionAuxEffort.SelectedValue = "none";
            Check(!SaveRoutes(api.Clone()),"DeepSeek cap");
            uiCompanionWindow.Text = "900000";
            uiCompanionChatSource.SelectedValue = "openai";
            Check(uiCompanionWindow.Text == "65000","restore API budget");
            uiCompanionChatSource.SelectedValue = "deepseek";
            var mixed = ReadRoutes();
            var pub = PublicProfile(mixed);
            Check(pub.S("protocol") == "deepseek" && pub.S("model") == "deepseek-v4-pro" && pub.I("window") == 900000 &&
                pub.S("apiChatEffort") == "max" && pub.S("voiceEffort") == "high" && pub.S("apiCallEffort") == "none" &&
                pub.S("auxModel") == "gpt-6-luna","mixed routing");
            Check(DeepSeekKey(mixed) == "local-demo" && !mixed.B("deepseekKey") && mixed.S("openaiKey") == "test-only" &&
                !pub.ToString().Contains("test-only") && !pub.ToString().Contains("local-demo"),"credential isolation");
            SelectSources("deepseek");
            uiCompanionVoiceChoice.SelectedValue = "deepseek-v4-pro";
            uiCompanionVoiceEffort.SelectedValue = "low";
            uiCompanionAuxChoice.SelectedValue = "deepseek-flash";
            uiCompanionAuxEffort.SelectedValue = "none";
            var deep = ReadRoutes();
            Check(deep.S("deepseekVoiceModel") == "deepseek-v4-pro" && deep.S("deepseekVoiceEffort") == "low" &&
                deep.S("deepseekAuxModel") == "deepseek-flash","independent DeepSeek roles");
            ShowRoute(deep,true,false);
            OpenProfile("astra",true);
            Check(uiCompanionDeepKey.Password == "" && uiCompanionOpenKey.Password == "","never echo saved secrets");
            uiCompanionDeepKey.Password = "sk-"+"proj-"+"invalid";
            Check(!SaveRoutes(deep.Clone()),"wrong provider key");
            uiCompanionDeepKey.Clear();
            uiCompanionCallSource.SelectedValue = "openai";
            uiCompanionVoiceModel.Text = "gpt-6-luna";
            uiCompanionVoiceEffort.SelectedValue = "low";
            uiCompanionAuxSource.SelectedValue = "custom";
            uiCompanionEndpoint.Text = "http://localhost:11434/v1";
            uiCompanionAuxModel.Text = "custom-vision";
            var custom = ReadRoutes();
            Check(custom.S("customAuxModel") == "custom-vision" && PublicProfile(custom).S("customEndpoint") == "http://localhost:11434/v1" &&
                PublicProfile(custom).S("voiceModel") == "gpt-6-luna","dedicated auxiliary endpoint");
            RequestModels(false,"openai");
            SelectSources("custom");
            uiCompanionCustomProtocol.SelectedValue = "chat";
            uiCompanionEndpoint.Text = "http://127.0.0.1:11434/v1";
            uiCompanionCustomKey.Password = "alternate";
            CompleteLookup();
            Check(catalogs["openai"].Job == null && catalogs["custom"].Job == null && catalogs["custom"].Ids.Length == 0,"no automatic custom lookup");
            ShowModels();
            Loaded("custom");
            Check((string)uiCompanionModels.Items[0] == "local:one","manual query using only custom credential");
            uiCompanionModels.SelectedIndex = 0;
            uiCompanionEndpoint.Text = "http://127.0.0.1:11435/v1";
            Check(catalogs["custom"].Ids.Length == 0 && uiCompanionCustomKey.Password == "" && ProviderSecret("custom") == "","changed endpoint invalidates credentials");
            foreach (var bad in new[] {"http://example.invalid/v1","https://example.invalid/?key=value","https://user@example.invalid/v1","file:///c:/folder"})
            {
                uiCompanionEndpoint.Text = bad;
                Reject<InvalidDataException>(() => CompanionEndpoint(),"external endpoint restriction");
            }
            uiCompanionEndpoint.Text = "http://127.0.0.1:11434/v1";
            OS.Answer = false;
            var changed = ReadRoutes();
            Check(!ConfirmProviderSwitch(changed) && OS.LastMessage.Contains("11434"),"explicit consent for changed endpoint");
            NoCommands();
            var second = NewProfile(NewId(),"小满");
            second.Merge(J("chatSource","subscription","callSource","subscription","auxSource","subscription","avatar","fixture"));
            book.Add(second);
            SelectSources("subscription");
            RequestModels();
            var stale = catalogs["subscription"].Job;
            OpenProfile(second.S("id"),true);
            Check(stale != null && stale.Child == null && catalogs["subscription"].Job != stale,"cancel pending lookup");
            Loaded("subscription");
            Check(!profileDirty && RoleModel("chat") == "" && Selected(uiCompanionChatEffort).Id == "low" &&
                uiCompanionWindow.Text == "" && Selected(uiCompanionAvatar).Id == "fixture","clean second profile");
            uiCompanionChatChoice.SelectedValue = "fixture-vision";
            Check(profileDirty && uiCompanionSave.IsEnabled,"enable save");
            Click(uiCompanionCancel);
            Check(!profileDirty && RoleModel("chat") == "","restore saved defaults");
            SelectInitial(second.S("id"));
            Check(activeId == second.S("id") && subscriptionCall,"preferred profile");
            second["enabled"] = false;
            SelectInitial(second.S("id"));
            Check(activeId == "astra","skip disabled profile");
            OpenProfile("",true);
            uiCompanionName.Text = "小满";
            SaveProfile();
            Check(uiCompanionMessage.Text.Contains("不重复") && book.Count == 2,"unique names");
            uiCompanionName.Text = "小霁";
            uiCompanionUseEnv.IsChecked = false;
            uiCompanionChatSource.SelectedValue = "deepseek";
            var chatOnly = ReadRoutes();
            Check(chatOnly.S("callSource") == "api" && !chatOnly.B("openaiKey") && !chatOnly.B("deepseekKey"),"text only, shared local key");
            uiCompanionEnabled.IsChecked = false;
            SaveProfile();
            Check(book.Count == 3 && Entry().S("name") == "小霁" && !Entry().B("enabled") && !Connected,"save disabled profile "+uiCompanionMessage.Text);
        }
    }
}
