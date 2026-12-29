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
        sealed class ModelCatalog
        {
            public Obj[] Rows = new Obj[0];
            public string[] Ids = new string[0];
            public int ChatCount;
            public bool Loaded;
            public string DefaultModel = "", Label = "", Problem = "", Owner = "", Expand = "";
            public CompanionHelper Job;
            public DateTime? Due;
        }
        readonly Dictionary<string,ModelCatalog> catalogs = new Dictionary<string,ModelCatalog>();
        string pickRole = "chat";
        void StopLookup(string only = "")
        {
            foreach (var pair in catalogs)
            {
                if (only != "" && pair.Key != only) continue;
                var c = pair.Value;
                c.Due = null;
                if (c.Job == null) continue;
                if (!c.Job.Read.IsCompleted) c.Loaded = false;
                c.Job.Dispose();
                c.Job = null;
                c.Owner = c.Expand = "";
            }
        }
        void ResetModels(string route)
        {
            StopLookup(route);
            if (routes.S(pickRole) == route) CloseModelChoices();
            var catalog = catalogs[route] = new ModelCatalog();
            if (route == "deepseek")
                catalog.Rows = new[] {
                    J("id","deepseek-flash","label","DeepSeek Flash","images",true,"window",1048576),
                    J("id","deepseek-v4-pro","label","DeepSeek V4 Pro","images",false,"window",1048576)
                };
        }
        string[] RolePresets()
        {
            if (routes.S(pickRole) == "custom") return new string[0];
            if (pickRole == "voice") return new[] {LiveModel};
            if (pickRole == "aux") return new[] {"gpt-6-luna","gpt-6.1-terra","gpt-6.3-astra"};
            return new string[0];
        }
        void UpdateModels()
        {
            string term = uiCompanionSearch.Text.Trim();
            Show(uiCompanionSearchHint,term == "");
            var catalog = catalogs[routes.S(pickRole)];
            int count = catalog.Ids.Length;
            bool group = catalog.ChatCount > 0 && catalog.ChatCount < count;
            Show(uiCompanionAllModels,group);
            uiCompanionAllModels.IsEnabled = term == "";
            if (group && !On(uiCompanionAllModels) && term == "") count = catalog.ChatCount;
            uiCompanionModels.Items.Clear();
            foreach (string model in RolePresets().Concat(catalog.Ids.Take(count)).Distinct(StringComparer.OrdinalIgnoreCase))
                if (model != "" && model.IndexOf(term,StringComparison.OrdinalIgnoreCase) >= 0) uiCompanionModels.Items.Add(model);
            Show(uiCompanionNoModels,uiCompanionModels.Items.Count == 0);
        }
        void CloseModelChoices()
        {
            Show(uiCompanionModelChoices,false);
            SetField(uiCompanionSearch,"");
            uiCompanionModels.Items.Clear();
        }
        void ShowModels()
        {
            string route = routes.S(pickRole);
            if (!In(route,"openai","custom")) return;
            if (catalogs[route].Ids.Length == 0)
            {
                RequestModels(false,route,true);
                if (RolePresets().Length == 0) return;
            }
            Show(uiCompanionModelChoices,false);
            SetField(uiCompanionSearch,"");
            uiCompanionAllModels.IsChecked = false;
            UpdateModels();
            Show(uiCompanionModelChoices,true);
            uiCompanionModelChoices.UpdateLayout();
            uiCompanionModelChoices.BringIntoView();
            uiCompanionSearch.Focus();
        }
        void CatalogStatus()
        {
            bool working = false;
            var problems = new List<string>();
            var details = new List<string>();
            foreach (string route in ActiveProviders())
            {
                var catalog = catalogs[route];
                string name = ProviderNames.S(route);
                if (catalog.Job != null) { working = true; details.Add(name+" 读取中…"); }
                else if (catalog.Problem != "") problems.Add(name+" · "+catalog.Problem);
                else if (catalog.Label != "") details.Add(name+" · "+catalog.Label);
                else details.Add(route == "subscription" ? "使用本机登录的 Codex" : route == "deepseek" ? "DeepSeek 提供 Flash 和 Pro" :
                    route == "custom" ? "填写地址后可刷新其他 API" : "可直接填写模型 ID");
            }
            uiCompanionFetch.Content = working ? "读取中…" : "刷新模型";
            uiCompanionFetch.IsEnabled = !working;
            uiCompanionCatalogHint.Foreground = ColorBrush(problems.Count > 0 ? "#A94455" : "#666784");
            int ready = ActiveProviders().Count(route => catalogs[route].Loaded);
            uiCompanionCatalogHint.Text = problems.Count > 0 ? string.Join("。",problems) :
                details.Count > 1 && !working ? (ready == details.Count ? "已读取 "+ready+" 个服务的模型列表" : "各行独立选择，同一服务共用密钥。") :
                string.Join("  /  ",details);
            uiCompanionCatalogHint.ToolTip = string.Join(Environment.NewLine,problems.Concat(details));
        }
        void RequestModels(bool automatic = false, string only = "", bool expand = false)
        {
            if (profileDraft == null || bookFault || !On(uiCompanionApi)) return;
            foreach (string route in ActiveProviders())
            {
                if (only != "" && only != route) continue;
                var c = catalogs[route];
                c.Due = null;
                if (c.Job != null)
                {
                    if (expand) c.Expand = pickRole;
                    continue;
                }
                if (automatic && (c.Loaded || route == "custom")) continue;
                c.Problem = "";
                Obj request;
                if (route == "subscription") request = J("action","subscription");
                else
                {
                    string protocol = route, url = "";
                    if (route == "custom")
                    {
                        protocol = Tag(uiCompanionCustomProtocol);
                        try { url = CompanionEndpoint(); }
                        catch { c.Problem = "请先在下方填写接口地址"; continue; }
                    }
                    string credential = ProviderSecret(route);
                    if (credential == "" && route == "openai" && On(uiCompanionUseEnv))
                        credential = host.UserSetting("OPENAI_API_KEY");
                    if (credential == "" && route == "deepseek" && On(uiCompanionUseDeepLocal)) credential = LocalDeepSeekKey();
                    if (route != "custom" && credential == "")
                    {
                        if (!automatic) c.Problem = "请先填写密钥";
                        continue;
                    }
                    if (route == "deepseek" && WrongDeepSeekKey(credential)) { c.Problem = "请检查密钥是否来自 DeepSeek"; continue; }
                    if (automatic && loginFields[route].Box.SecurePassword.Length > 0 && !Regex.IsMatch(credential,@"\Ask-[A-Za-z0-9_-]{20,}\z")) continue;
                    request = J("action","models","protocol",protocol,"endpoint",url,"credential",credential);
                }
                try
                {
                    c.Job = StartHelper(request);
                    c.Owner = profilePanel;
                    c.Expand = expand ? pickRole : "";
                }
                catch { c.Problem = "读取失败，已保留原选项"; }
            }
            CatalogStatus();
        }

        void CompleteLookup()
        {
            foreach (string route in catalogs.Keys.ToArray())
            {
                var c = catalogs[route];
                if (c.Due.HasValue && Now >= c.Due.Value) RequestModels(true,route);
                var job = c.Job;
                if (job == null || (!job.Read.IsCompleted && Now < job.Until)) continue;
                try
                {
                    if (c.Owner != profilePanel || !routes.Values.Contains(route)) continue;
                    if (!job.Read.IsCompleted || string.IsNullOrEmpty(job.Read.Result)) throw new TimeoutException();
                    ApplyCatalog(route,c,Obj.Parse(job.Read.Result));
                }
                catch { c.Problem = "暂时无法读取，已保留原选项"; }
                finally { StopLookup(route); CatalogStatus(); }
            }
        }
        void ApplyCatalog(string route, ModelCatalog c, Obj result)
        {
            if (result.S("error") == "auth") { c.Problem = "密钥或权限有误"; return; }
            if (In(route,"subscription","deepseek"))
            {
                var rows = result.Rows("models");
                if (route == "subscription" && (!result.B("ok") || rows.Length == 0))
                {
                    string reason = result.S("reason");
                    c.Problem = reason == "missing" ? "未找到 Codex，请安装并登录" : reason == "login" ?
                        "请用 ChatGPT 账号登录 Codex" : "未能读取模型，已保留原选项";
                    return;
                }
                if (rows.Length == 0) throw new InvalidDataException();
                bool sync = profileSync;
                try
                {
                    profileSync = true;
                    c.Rows = rows;
                    c.DefaultModel = result.S("defaultModel");
                    foreach (string role in Roles)
                    {
                        if (routes.S(role) != route) continue;
                        SaveRouteDraft(role);
                        SetModelChoices(role);
                    }
                    ProfileHints();
                }
                finally { profileSync = sync; }
                c.Label = route == "subscription" ? (result.B("realtime") ? "支持实时语音" : "未检测到实时语音权限")+
                    (c.DefaultModel == "" ? "" : " · 默认 "+c.DefaultModel) : c.Rows.Length+" 个模型";
            }
            else
            {
                var ids = result.Strings("ids");
                if (ids.Length == 0) throw new InvalidDataException();
                c.Ids = ids;
                c.ChatCount = result.I("chatCount");
                c.Label = c.Ids.Length+" 个模型";
                if (routes.S(pickRole) == route)
                {
                    if (uiCompanionModelChoices.Visibility == Visibility.Visible) UpdateModels();
                    else if (c.Expand == pickRole) ShowModels();
                }
            }
            c.Loaded = true;
        }
        void UpdateAvatars(string chosen)
        {
            bool before = profileSync;
            profileSync = true;
            try
            {
                uiCompanionAvatar.Items.Clear();
                var entries = new List<Option> { new Option("","跟随形象库"), new Option("off","关闭动态形象") };
                try
                {
                    var result = LocalCheck(J("action","avatars"));
                    foreach (var model in result.Rows("models"))
                        if (model.B("id") && model.B("label")) entries.Add(new Option(model.S("id"),model.S("label")));
                }
                catch {}
                if (chosen != "" && !entries.Any(x => x.Id == chosen))
                    entries.Add(new Option(chosen,chosen == "whale" ? "蓝鲸女仆 · 请安装组件 11" : "原形象暂不可用"));
                foreach (var option in entries) uiCompanionAvatar.Items.Add(option);
                uiCompanionAvatar.SelectedValue = chosen;
                if (uiCompanionAvatar.SelectedIndex < 0) uiCompanionAvatar.SelectedIndex = 0;
            }
            finally { profileSync = before; }
        }
        void ChangeCredential(string route)
        {
            if (profileSync || profileDraft == null) return;
            ProfileDirty(true);
            ResetModels(route);
            CatalogStatus();
            if (In(route,"openai","deepseek") && routes.Values.Contains(route) && On(uiCompanionApi))
                catalogs[route].Due = Now.AddMilliseconds(850);
        }
        void WireModels()
        {
            InitRouteFields();
            foreach (var role in Roles)
            {
                var f = fields[role];
                f.Source.SelectionChanged += delegate
                {
                    if (profileSync || profileDraft == null || f.Source.SelectedItem == null) return;
                    string route = Tag(f.Source);
                    SetRoute(role,route);
                    ShowProviderFields();
                    RequestModels(true,route);
                    ProfileDirty(true);
                };
                Action changeModel = () =>
                {
                    if (profileSync || profileDraft == null) return;
                    SetRoleEffort(role,Selected(f.Effort).Id);
                    ProfileDirty(true);
                };
                f.Choice.SelectionChanged += delegate { changeModel(); };
                f.Box.TextChanged += delegate { changeModel(); };
                f.Effort.SelectionChanged += delegate { ProfileDirty(true); };
                f.Pick.Click += delegate
                {
                    if (uiCompanionModelChoices.Visibility == Visibility.Visible && role == pickRole) Show(uiCompanionModelChoices,false);
                    else { pickRole = role; ShowModels(); }
                };
            }
            uiCompanionWindowAuto.Click += delegate { uiCompanionWindow.Clear(); };
            uiCompanionCustomProtocol.SelectionChanged += delegate
            {
                if (profileSync) return;
                ResetModels("custom");
                CatalogStatus();
                ProfileDirty(true);
            };
            uiCompanionEndpoint.TextChanged += delegate
            {
                if (profileSync) return;
                ResetModels("custom");
                CatalogStatus();
                bool cleared = uiCompanionCustomKey.SecurePassword.Length > 0;
                if (cleared) uiCompanionCustomKey.Clear();
                ProfileDirty(true);
                if (cleared) ProfileMessage("地址已改变，请重新填写兼容接口密钥。");
            };
            uiCompanionWindow.TextChanged += delegate { ProfileDirty(true); };
            foreach (var pair in loginFields)
            {
                pair.Value.Box.PasswordChanged += delegate { ChangeCredential(pair.Key); };
                pair.Value.Clear.Checked += delegate { ChangeCredential(pair.Key); };
                pair.Value.Clear.Unchecked += delegate { ChangeCredential(pair.Key); };
            }
            uiCompanionUseEnv.Checked += delegate { ChangeCredential("openai"); };
            uiCompanionUseEnv.Unchecked += delegate { ChangeCredential("openai"); };
            uiCompanionUseDeepLocal.Checked += delegate { ChangeCredential("deepseek"); };
            uiCompanionUseDeepLocal.Unchecked += delegate { ChangeCredential("deepseek"); };
            uiCompanionSearch.TextChanged += delegate { if (uiCompanionModelChoices.Visibility == Visibility.Visible) UpdateModels(); };
            uiCompanionAllModels.Click += delegate { UpdateModels(); };
            uiCompanionFetch.Click += delegate { RequestModels(); };
            uiCompanionModels.SelectionChanged += delegate
            {
                if (uiCompanionModels.SelectedItem == null) return;
                var box = fields[pickRole].Box;
                box.Text = (string)uiCompanionModels.SelectedItem;
                Show(uiCompanionModelChoices,false);
                box.BringIntoView();
            };
        }
    }
}
