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
        const string LiveModel = "gpt-live-1.2";
        static readonly string[] Roles = {"chat","voice","aux"};
        static readonly string[] Providers = {"openai","subscription","deepseek","custom"};
        static readonly Obj RoleNames = J("chat","聊天","voice","通话","aux","通话辅助");
        static readonly Obj ProviderNames = J("openai","OpenAI API","subscription","OpenAI 订阅","deepseek","DeepSeek API","custom","其他 API");
        static readonly Obj EffortNames = J("none","关闭","minimal","极低","low","低","medium","中","high","高","xhigh","很高","max","最高","ultra","超高","persistent","持续推理");
        static readonly Obj Sources = J("chat","chatSource","voice","callSource","aux","auxSource");
        // Read and write the same per-role fields. Switching providers before saving
        // keeps both drafts, including the budget belonging to the chat provider.
        static readonly Obj RouteProperties = J(
            "openai",J("chat","model","voice","apiVoiceModel","aux","apiAuxModel","window","window",
                "chatLevel","apiChatEffort","voiceLevel","apiVoiceEffort","auxLevel","apiCallEffort"),
            "subscription",J("chat","subscriptionChatModel","voice","subscriptionVoiceModel","aux","subscriptionCallModel","window","subscriptionWindow",
                "chatLevel","subscriptionChatEffort","voiceLevel","subscriptionVoiceEffort","auxLevel","subscriptionCallEffort"),
            "deepseek",J("chat","deepseekChatModel","voice","deepseekVoiceModel","aux","deepseekAuxModel","window","deepseekWindow",
                "chatLevel","deepseekChatEffort","voiceLevel","deepseekVoiceEffort","auxLevel","deepseekAuxEffort"),
            "custom",J("chat","customModel","voice","customVoiceModel","aux","customAuxModel","window","customWindow"));
        readonly Obj routes = new Obj(), routeDrafts = new Obj();
        readonly Dictionary<string,RoleField> fields = new Dictionary<string,RoleField>();
        readonly Dictionary<string,LoginField> loginFields = new Dictionary<string,LoginField>();
        sealed class RoleField
        {
            public ComboBox Source, Choice, Effort;
            public TextBox Box;
            public FrameworkElement Edit, Auto;
            public TextBlock Tip;
            public Button Pick;
        }
        sealed class LoginField
        {
            public FrameworkElement Block;
            public PasswordBox Box;
            public TextBlock Tip;
            public CheckBox Clear;
            public string Key;
        }
        sealed class Option
        {
            public string Id { get; set; }
            public string Label { get; set; }
            public string Hint { get; set; }
            public bool Unavailable { get; set; }
            public Obj Info { get; set; }
            public Option(string id, string label, string hint = "", Obj info = null)
            {
                Id = id; Label = label; Hint = hint; Info = info ?? new Obj();
            }
            public override string ToString() { return Label; }
        }
        static Option Selected(ComboBox box)
        {
            return box.SelectedItem as Option ?? new Option("","");
        }
        void InitRouteFields()
        {
            fields.Add("chat",new RoleField { Source = uiCompanionChatSource, Box = uiCompanionModel, Edit = uiCompanionChatEdit,
                Tip = uiCompanionChatTip, Choice = uiCompanionChatChoice, Effort = uiCompanionChatEffort, Auto = uiCompanionChatAuto, Pick = uiCompanionPick });
            fields.Add("voice",new RoleField { Source = uiCompanionCallSource, Box = uiCompanionVoiceModel, Edit = uiCompanionVoiceEdit,
                Tip = uiCompanionVoiceModelTip, Choice = uiCompanionVoiceChoice, Effort = uiCompanionVoiceEffort, Auto = uiCompanionVoiceAuto, Pick = uiCompanionVoicePick });
            fields.Add("aux",new RoleField { Source = uiCompanionAuxSource, Box = uiCompanionAuxModel, Edit = uiCompanionAuxEdit,
                Tip = uiCompanionAuxTip, Choice = uiCompanionAuxChoice, Effort = uiCompanionAuxEffort, Auto = uiCompanionAuxAuto, Pick = uiCompanionAuxPick });
            loginFields.Add("openai",new LoginField { Block = uiCompanionOpenCredentials, Box = uiCompanionOpenKey,
                Tip = uiCompanionOpenTip, Clear = uiCompanionOpenClear, Key = "openaiKey" });
            loginFields.Add("deepseek",new LoginField { Block = uiCompanionDeepCredentials, Box = uiCompanionDeepKey,
                Tip = uiCompanionDeepTip, Clear = uiCompanionDeepClear, Key = "deepseekKey" });
            loginFields.Add("custom",new LoginField { Block = uiCompanionCustomCredentials, Box = uiCompanionCustomKey,
                Tip = uiCompanionCustomTip, Clear = uiCompanionCustomClear, Key = "customKey" });
        }
        void ReasoningLevels(ComboBox box, string[] levels, string chosen, string automatic = "")
        {
            bool before = profileSync;
            profileSync = true;
            try
            {
                box.Items.Clear();
                if (automatic != "") box.Items.Add(new Option("",automatic,"沿用当前任务的默认推理强度。"));
                else if (levels.Length == 0)
                {
                    levels = new[] {"low","medium","high"};
                    if (chosen != "" && !levels.Contains(chosen)) levels = levels.Concat(new[] {chosen}).ToArray();
                }
                foreach (var id in levels)
                    if (EffortNames.Has(id)) box.Items.Add(new Option(id,EffortNames.S(id),EffortNames.S(id)+" · "+id));
                if (chosen != "" && !levels.Contains(chosen))
                    box.Items.Add(new Option(chosen,"请重选","当前模型不支持这个档位，请重新选择。") { Unavailable = true });
                box.SelectedValue = chosen;
                if (box.SelectedIndex < 0 && box.Items.Count > 0) box.SelectedIndex = 0;
            }
            finally { profileSync = before; }
        }
        static string[] ApiEfforts(string model)
        {
            model = model.ToLowerInvariant();
            var standard = new[] {"low","medium","high"};
            var full = new[] {"low","medium","high","xhigh","max"};
            if (Regex.IsMatch(model,@"^gpt-(6-luna|6\.1-terra|6-sol|5\.6-luna)(-|$)")) return new[] {"none"}.Concat(full).ToArray();
            if (Regex.IsMatch(model,@"^gpt-6([.-]|$)")) return full;
            if (Regex.IsMatch(model,@"^gpt-5\.[2-5](-|$)")) return new[] {"none","low","medium","high","xhigh"};
            if (Regex.IsMatch(model,@"^gpt-5\.1(-|$)")) return new[] {"none","low","medium","high"};
            if (Regex.IsMatch(model,@"^gpt-5(-|$)")) return new[] {"minimal","low","medium","high"};
            return Regex.IsMatch(model,@"^(gpt-4|chatgpt-|gpt-3)") ? new string[0] : standard;
        }
        void LoadModelDrafts(Obj entry)
        {
            routeDrafts.Clear();
            foreach (var route in Providers)
            {
                var props = RouteProperties.O(route);
                var draft = new Obj();
                foreach (var key in props.Keys) draft[key] = entry.V(props.S(key));
                routeDrafts[route] = draft;
            }
        }
        string RoleModel(string role)
        {
            var f = fields[role];
            return In(routes.S(role),"subscription","deepseek") ? Selected(f.Choice).Id : f.Box.Text.Trim();
        }
        bool IsLiveModel()
        {
            string id = RoleModel("voice");
            return (routes.S("voice") == "openai" && id == LiveModel) || (routes.S("voice") == "subscription" && id == "@live");
        }
        void SaveRouteDraft(string role)
        {
            string route = routes.S(role);
            if (route == "") return;
            var draft = routeDrafts.O(route);
            draft[role] = RoleModel(role);
            if (fields[role].Effort.Visibility == Visibility.Visible) draft[role+"Level"] = Selected(fields[role].Effort).Id;
            if (role == "chat") draft["window"] = uiCompanionWindow.Text.Trim();
        }
        void SetRoleEffort(string role, string chosen)
        {
            var f = fields[role];
            string id = RoleModel(role), route = routes.S(role);
            bool hide = route == "custom" || (role == "voice" && IsLiveModel());
            Show(f.Auto,hide);
            Show(f.Effort,!hide);
            switch (route)
            {
                case "openai":
                    var levels = role == "aux" && id == "" ? new[] {"low","medium","high","xhigh","max"} : ApiEfforts(id);
                    ReasoningLevels(f.Effort,levels,chosen,"自动");
                    break;
                case "subscription": ReasoningLevels(f.Effort,Selected(f.Choice).Info.Strings("efforts"),chosen); break;
                case "deepseek": ReasoningLevels(f.Effort,new[] {"none","low","high","max"},chosen); break;
            }
        }
        void SetModelChoices(string role)
        {
            string route = routes.S(role);
            var draft = routeDrafts.O(route);
            var catalog = catalogs[route];
            var f = fields[role];
            bool list = In(route,"deepseek","subscription");
            Show(f.Choice,list);
            Show(f.Edit,!list);
            var box = f.Choice;
            box.Items.Clear();
            string selected = draft.S(role);
            if (!list) SetField(f.Box,selected);
            else
            {
                if (route == "subscription")
                {
                    if (role == "voice") box.Items.Add(new Option("@live","GPT-Live 订阅","原生实时语音，使用订阅的实时语音模型。"));
                    string hint = catalog.DefaultModel == "" ? "跟随本机 Codex 默认模型" : "Codex 默认 · "+catalog.DefaultModel;
                    var item = catalog.Rows.FirstOrDefault(x => x.S("id") == catalog.DefaultModel);
                    box.Items.Add(new Option(role == "voice" ? "@default" : "","跟随 Codex",hint,item));
                }
                foreach (var row in catalog.Rows)
                {
                    if (!row.B("id")) continue;
                    string label = row.S("label")+(!row.B("images",true) && route == "subscription" ? "（仅文字）" : "");
                    box.Items.Add(new Option(row.S("id"),label,row.S("id"),row));
                }
                box.SelectedValue = selected;
                if (box.SelectedIndex < 0 && selected != "")
                    box.SelectedIndex = box.Items.Add(new Option(selected,selected+"（列表外）","保留原来的选择"));
                if (box.SelectedIndex < 0 && box.Items.Count > 0) box.SelectedIndex = 0;
            }
            SetRoleEffort(role,draft.S(role+"Level"));
            if (role == "chat") SetField(uiCompanionWindow,draft.B("window") ? draft.S("window") : "");
        }

        int ChatCapacity()
        {
            if (routes.S("chat") == "deepseek") return 1048576;
            int max = Selected(uiCompanionChatChoice).Info.I("maxWindow");
            return routes.S("chat") == "subscription" && max > 0 ? max : 2000000;
        }
        static bool ValidWindow(string length, int max)
        {
            if (length == "") return true;
            if (!Regex.IsMatch(length,@"\A[0-9]{4,7}\z")) return false;
            int value = int.Parse(length,CultureInfo.InvariantCulture);
            return value >= 8192 && value <= max;
        }
        void UpdateModelBudget()
        {
            string length = uiCompanionWindow.Text.Trim(), chat = routes.S("chat");
            int max = ChatCapacity();
            int normal = chat == "deepseek" ? 1048576 : chat == "subscription" ? Selected(uiCompanionChatChoice).Info.I("window") :
                chat == "custom" || uiCompanionModel.Text.Trim() != "gpt-6.3-astra" ? 32768 : 0;
            Show(uiCompanionWindowTip,length == "");
            uiCompanionWindowTip.Text = normal > 0 ? "自动 · "+normal.ToString("N0") : "自动";
            uiCompanionWindowAuto.IsEnabled = length != "";
            uiCompanionWindowHint.Foreground = ColorBrush(ValidWindow(length,max) ? "#666784" : "#AA4051");
            uiCompanionWindowHint.Text = "可填 8,192 至 "+max.ToString("N0")+" tokens，留空使用自动预算。";
        }
        string EndpointText() { return uiCompanionEndpoint.Text.Trim().TrimEnd('/'); }
        string CompanionEndpoint()
        {
            string value = EndpointText();
            Uri uri;
            if (!Regex.IsMatch(value,@"^https?://[^/]",RegexOptions.IgnoreCase) ||
                Regex.IsMatch(value,@"[\s\\#?@]|sk-[\w-]{20,}|[a-z]+_?key=",RegexOptions.IgnoreCase) ||
                !Uri.TryCreate(value,UriKind.Absolute,out uri) || uri.UserInfo != "" || uri.Host == "" ||
                (uri.Scheme != "https" && (uri.Scheme != "http" || !In(uri.Host,"localhost","127.0.0.1","[::1]"))))
                throw new InvalidDataException();
            return value;
        }
        string ProviderSecret(string route)
        {
            LoginField f;
            if (!loginFields.TryGetValue(route,out f) || On(f.Clear)) return "";
            if (f.Box.SecurePassword.Length > 0) return f.Box.Password.Trim();
            if (route == "custom" && profileDraft.S("endpoint") != EndpointText()) return "";
            return profileDraft.S(f.Key);
        }
        IEnumerable<string> ActiveProviders()
        {
            return Providers.Where(route => routes.Values.Contains(route));
        }
        void ShowProviderFields()
        {
            Show(uiCompanionCustomBlock,routes.Values.Contains("custom"));
            foreach (var pair in loginFields) Show(pair.Value.Block,routes.Values.Contains(pair.Key));
            uiCompanionPrivacy.Text = !routes.Values.Contains("subscription") || ActiveProviders().Count() > 1 ?
                "每个服务只用自己的密钥，由 Windows 加密保存。所选服务会收到对应任务所需的对话、相关记忆或画面。" :
                "使用本机 Codex 登录的 ChatGPT 账号。订阅额度用完不会自动切换到 API。";
            CatalogStatus();
        }
        void SetRoute(string role, string route)
        {
            bool before = profileSync;
            profileSync = true;
            try
            {
                string old = routes.S(role);
                if (old != "") SaveRouteDraft(role);
                CloseModelChoices();
                routes[role] = route;
                if (old != "" && !routes.Values.Contains(old)) StopLookup(old);
                fields[role].Source.SelectedValue = route;
                SetModelChoices(role);
            }
            finally { profileSync = before; }
        }
        bool ConfirmProviderSwitch(Obj next)
        {
            var changed = Roles.Where(role => next.S(Sources.S(role)) == "custom" &&
                ((role == "aux" ? AuxSource(profileDraft) : profileDraft.S(Sources.S(role))) != "custom" ||
                profileDraft.S("endpoint") != next.S("endpoint"))).Select(role => RoleNames.S(role)).ToArray();
            if (changed.Length == 0) return true;
            return Ask("确认使用 "+next.S("endpoint")+" 处理"+string.Join("、",changed)+"吗？相关对话、记忆、图片或转写可能发往该服务。其他服务的密钥不会发往此地址。","确认兼容接口");
        }
        bool RouteError(string text, FrameworkElement control)
        {
            ProfileSection(true);
            control.BringIntoView();
            ProfileMessage(text,true);
            return false;
        }
        static bool WrongDeepSeekKey(string value)
        {
            return Regex.IsMatch(value,@"^sk-(proj|svcacct|admin)-",RegexOptions.IgnoreCase);
        }
        bool SaveRoutes(Obj next)
        {
            next["localAsr"] = !IsLiveModel();
            foreach (var role in Roles)
            {
                SaveRouteDraft(role);
                string route = routes.S(role);
                var draft = routeDrafts.O(route);
                var field = fields[role];
                var props = RouteProperties.Get(route);
                if (props == null) return RouteError("请选择接入方式。",field.Source);
                next[Sources.S(role)] = route == "openai" ? "api" : route;
                if (field.Effort.Visibility == Visibility.Visible)
                {
                    if (field.Effort.SelectedItem == null || Selected(field.Effort).Unavailable)
                        return RouteError("所选模型不支持当前推理档位，请重新选择。",field.Effort);
                    next[props.S(role+"Level")] = draft.S(role+"Level");
                }
                string model = draft.S(role);
                if (In(route,"openai","custom"))
                {
                    if (model != "" && !Regex.IsMatch(model,@"\A[\p{L}\p{N}_.:@/+~-]+\z"))
                        return RouteError("请填入有效的模型 ID。",field.Box);
                    bool optional = (role == "aux" && route == "openai") ||
                        (role != "chat" && route == "custom" && routes.S("chat") == "custom");
                    if (!optional && model == "") return RouteError("请选择或填写"+RoleNames.S(role)+"模型。",field.Box);
                    if (route == "openai" && model.StartsWith("gpt-live",StringComparison.OrdinalIgnoreCase) && (role != "voice" || next.B("localAsr")))
                        return RouteError("实时语音仅用于通话，请在通话一行选择 gpt-live-1.2。",field.Box);
                }
                next[props.S(role)] = model;
                if (role == "chat")
                {
                    int limit = ChatCapacity();
                    if (!ValidWindow(draft.S("window"),limit))
                        return RouteError("聊天预算可留空，或填入 8,192 至 "+limit.ToString("N0")+" 的整数。",uiCompanionWindow);
                    next[props.S("window")] = draft.I("window");
                }
            }
            foreach (var route in ActiveProviders())
            {
                if (route == "subscription") continue;
                string secret = ProviderSecret(route);
                var field = loginFields[route];
                if (secret != "" && !Regex.IsMatch(secret,@"\A[\x21-\x7e]{1,4096}\z"))
                    return RouteError("请检查密钥，不能包含空格或换行。",field.Box);
                next[field.Key] = secret;
                if (route == "openai")
                {
                    next["useEnv"] = On(uiCompanionUseEnv);
                    if (next.B("enabled") && OpenAIKey(next) == "" && ((next.S("callSource") == "api" && next.S("chatSource") == "api") ||
                        (next.S("callSource") != "api" && next.S("auxSource") == "api")))
                        return RouteError("请填写 OpenAI 密钥或为通话和辅助选择其他服务。",uiCompanionOpenKey);
                }
                else if (route == "deepseek")
                {
                    next["useDeepLocal"] = On(uiCompanionUseDeepLocal);
                    string key = DeepSeekKey(next);
                    if (next.B("enabled") && key == "") return RouteError("请填写 DeepSeek 密钥或启用本机密钥。",uiCompanionDeepKey);
                    if (WrongDeepSeekKey(key)) return RouteError("请检查密钥是否来自 DeepSeek。",uiCompanionDeepKey);
                }
                else
                {
                    try { next["endpoint"] = CompanionEndpoint(); }
                    catch { return RouteError("请填写 HTTPS 地址，本机可用 http://127.0.0.1:端口/v1。",uiCompanionEndpoint); }
                    next["customProtocol"] = Tag(uiCompanionCustomProtocol);
                }
            }
            return true;
        }
    }
}
