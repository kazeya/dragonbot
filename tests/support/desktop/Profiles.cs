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
        void CheckProfiles()
        {
            ReadBook();
            Check(!bookFault && book.Count == 2 && book[0].S("id") == "astra" && File.Exists(BookFile),"first launch");
            var whale = book[1];
            var id = whale.S("id");
            Check(!whale.B("openaiKey") && !whale.B("deepseekKey") && !whale.B("customKey"),"no preset credentials");
            Check(NewWhale().S("id") != id && LoginPath(id) == Path.Combine(dir,"companions",id,"qq.dpapi") &&
                !File.Exists(LoginPath(id)),"separate IDs and QQ");
            Reject<InvalidDataException>(() => Home("../invalid"),"invalid companion directory");
            SelectInitial("");
            UpdateCompanionList();
            Check(activeId == "astra" && uiCompanionWhale.Visibility == Visibility.Collapsed,"fresh selection");
            const string seat = "靠窗的位置，给你留着呢。", rice = "我饿了~要吃白饭~";
            Check(Greeting(book[0]) == seat && Greeting(whale) == rice,"default greetings");
            File.WriteAllText(Path.Combine(repo,"profile.json"),Obj.Encode(PublicProfile(whale)),Utf8);
            ReadBook();
            Check(book.Count == 2 && book[1].S("id") == id,"stable identity");
            var other = NewProfile(NewId(),"小满");
            var generic = Greeting(other);
            other["avatar"] = "whale";
            Check(generic != "" && generic != seat && generic != rice && Greeting(other) == generic,"no avatar-based greeting");
            book[0]["greeting"] = "今天想去哪儿？";
            book[1].Merge(J("name","小蓝","avatar","off","greeting","晚饭给你留了一份。","personality","自定义","voiceStyle","轻声","enabled",false));
            SaveBook(book.Concat(new[] {other}));
            ReadBook();
            var saved = Entry(id);
            Check(book.Count == 3 && saved.S("name") == "小蓝" && saved.S("personality") == "自定义" && saved.S("voiceStyle") == "轻声" &&
                saved.S("avatar") == "off" && !saved.B("enabled"),"never overwrite user edits");
            Check(Greeting(book[0]) == "今天想去哪儿？" && Greeting(saved) == "晚饭给你留了一份。" && Greeting(book[2]) == generic,"per-profile greetings");
            foreach (var item in book.Take(2)) Check(!Obj.Encode(PublicProfile(item)).Contains(item.S("greeting")),"private greeting");
            saved["greeting"] = "";
            SaveBook(book);
            ReadBook();
            Check(Greeting(Entry(id)) == rice && Greeting(book[0]) == "今天想去哪儿？","clear after rename");
            state = "local";
            OpenProfile("astra");
            uiCompanionGreeting.Text = "   回来啦！  ";
            Check(GreetingOnly(),"greeting-only edit");
            SaveProfile();
            ReadBook();
            Check(!profileDirty && uiGreeting.Text == "回来啦！" && Greeting(book[0]) == "回来啦！" && !Connected,"save with no restart");
            var key = MemoryKey(dir);
            Check(Convert.FromBase64String(key).Length == 32 && MemoryKey(dir) == key,"stable local memory key");
            var lost = Directory.CreateDirectory(Path.Combine(repo,"missing")).FullName;
            File.WriteAllText(Path.Combine(lost,"memory-chat.enc"),"untouched");
            Reject<InvalidDataException>(() => MemoryKey(lost),"missing memory key");
            Check(!File.Exists(Path.Combine(lost,"memory-key.dpapi")),"no replacement over encrypted data");
            foreach (var marker in new[] {"qq.dpapi","memory-key.dpapi","companions","book","damaged"})
            using (var p = FixturePanel(repo,"legacy-"+marker,OS))
            {
                if (marker == "damaged")
                {
                    File.WriteAllText(p.BookFile,"damaged");
                    p.ReadBook();
                    p.UpdateCompanionList();
                    Check(p.bookFault && p.uiCompanionWhale.Visibility == Visibility.Collapsed,"locked book");
                    Reject<InvalidOperationException>(() => p.SaveBook(p.book),"locked book overwrite");
                    Check(File.ReadAllText(p.BookFile) == "damaged","unreadable profiles untouched");
                    continue;
                }
                var path = Path.Combine(p.dir,marker);
                if (marker == "companions") Directory.CreateDirectory(path);
                else if (marker == "book") p.SaveBook(new[] {p.NewProfile("astra","Astra")});
                else File.WriteAllText(path,"fixture");
                p.ReadBook();
                p.UpdateCompanionList();
                Check(!p.bookFault && p.book.Count == 1 && p.Entry().S("id") == "astra" &&
                    p.uiCompanionWhale.Visibility == Visibility.Visible,"legacy profile "+marker);
                p.SaveBook(p.book.Concat(new[] {p.NewWhale()}));
                p.ReadBook();
                p.UpdateCompanionList();
                Check(p.book.Count == 2 && p.uiCompanionWhale.Visibility == Visibility.Collapsed,"manual preset");
            }


            var before = NewProfile("astra","Astra");
            var legacy = NewWhale();
            var edited = NewWhale();
            var chat = whale.S("personality").Replace("台词要自然到能直接发出去或念出来。别把括号动作、内心旁白或表情指令写进台词里。",
                "只说能直接发出去或念出来的话，省去括号动作、内心旁白和表情指令。");
            var style = whale.S("voiceStyle").Replace("笑意、犹豫和心虚都藏在语气和停顿里，台词里不用描述自己的表情和动作。","只念对白，动作和表情交给形象去做。");
            Check(chat != whale.S("personality") && style != whale.S("voiceStyle"),"legacy text fixture");
            foreach (var item in new[] {before,legacy}) { item.Remove("preset"); item.Remove("greeting"); }
            legacy.Merge(J("personality",chat.Replace("\r\n","\n").Replace("\n","\r\n"),"voiceStyle",style));
            edited.Merge(J("personality",chat+" 叫我船长。","voiceStyle",style));
            other.Merge(J("personality",chat,"voiceStyle",style,"protocol","chat","model","local-model","window",8000));
            SaveBook(new[] {before,legacy,edited,other});
            var disk = File.ReadAllBytes(BookFile);
            ReadBook();
            Check(!bookFault && book.Count == 4 && book.All(e => e.Has("greeting")) && Greeting(book[0]) == seat && Greeting(book[1]) == rice,"legacy greeting");
            Check(book[1].S("personality") == whale.S("personality") && book[1].S("voiceStyle") == whale.S("voiceStyle"),"known unmodified prompts upgraded");
            Check(book[2].S("personality") == edited.S("personality") && book[2].S("voiceStyle") == whale.S("voiceStyle"),"retain edited prompts independently");
            Check(book[3].S("personality") == chat && book[3].S("voiceStyle") == style && book[3].S("chatSource") == "custom" &&
                book[3].S("customModel") == "local-model" && book[3].I("customWindow") == 8000,"legacy endpoint and unrelated prompts");
            Check(File.ReadAllBytes(BookFile).SequenceEqual(disk),"no rewrite on read");
        }
    }
}
