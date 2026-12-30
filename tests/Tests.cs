using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ReplyCopy {
    internal static class Tests {
        static int failed;
        static void LoginStartTests() {
            string saved=null;
            int writes=0;
            const string path=@"D:\我的 应用\随手复制.exe";
            var startup=new LoginStart(path,()=>saved,value=>{saved=value;writes++;});
            Test(!startup.IsCurrent(startup.Read()) && writes==0,"default login option off without writes");
            startup.Apply(null,false,delegate {});
            Test(writes==0,"no registration on unchanged save");
            startup.Apply(null,true,delegate {});
            string first=startup.Read();
            Test(first=="\""+path+"\" "+LoginStart.Argument && startup.IsCurrent(first),"explicit opt-in with quoted executable and silent flag");
            startup.Apply(first,true,delegate {});
            Test(writes==1,"saving again does not recreate registration");
            try { startup.Apply(first,false,delegate {throw new IOException("read-only");}); } catch(IOException) {}
            Test(saved==first,"rollback if preferences cannot be saved");
            var moved=new LoginStart(@"E:\新位置\随手复制.exe",()=>saved,v=>saved=v);
            Test(!moved.IsCurrent(moved.Read()),"moved portable copy does not claim existing registration");
            moved.Apply(first,true,delegate {});
            string second=moved.Read();
            Test(moved.IsCurrent(second),"explicit opt-in updates moved path");
            bool concurrent=false;
            try { startup.Apply(first,false,delegate {}); } catch(IOException){concurrent=true;}
            Test(concurrent && saved==second,"leave concurrently changed registration alone");
            moved.Apply(second,false,delegate {});
            Test(saved==null,"opt-out removes only owned registration");
            saved="unrelated";
            bool rejected=false;
            try { startup.Read(); } catch(IOException) {rejected=true;}
            Test(rejected && saved=="unrelated","same name foreign registration protected");
            saved=null;
            bool tooLong=false;
            try { new LoginStart(@"D:\"+new string('a',251)+".exe",()=>saved,v=>saved=v).Apply(null,true,delegate {}); }
            catch(IOException){tooLong=true;}
            Test(tooLong && saved==null,"refuse truncated startup paths");
        }
        static void Test(bool ok,string name) {
            if (!ok) failed++;
            Console.WriteLine((ok?"PASS ":"FAIL ")+name);
        }
        static void Render(App app,string file,int width,int height) {
            app.ArrangePanels(width);
            app.Window.Width=width;app.Window.Height=height;
            var root = (Grid)app.Window.Content;
            root.Width=width-root.Margin.Left-root.Margin.Right; root.Height=height-root.Margin.Top-root.Margin.Bottom;
            root.Measure(new Size(width,height)); root.Arrange(new Rect(0,0,width,height)); root.UpdateLayout();
            var picture=new RenderTargetBitmap(width,height,96,96,PixelFormats.Pbgra32);
            var visual=new DrawingVisual();
            using (DrawingContext dc=visual.RenderOpen()) {
                dc.DrawRectangle(app.Window.Background,null,new Rect(0,0,width,height));
                dc.DrawRectangle(new VisualBrush(root) { AutoLayoutContent=false },null,new Rect(root.Margin.Left,root.Margin.Top,root.ActualWidth,root.ActualHeight));
            }
            picture.Render(visual);
            var encoder=new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(picture));
            using (var stream=File.Create(file)) encoder.Save(stream);
        }
        static void ObsidianTests() {
            const string head="| 编号 | 类型 | 内容 |\r\n| --- | :--- | ---: |\r\n";
            const string raw="| **DOC-A**<br>\r\n\r\n<br>日期 | 报告 | 1. 一；<br>\r\n\r\n<br>2. 二。 |\r\n";
            const string good="| **DOC-A**<br>日期 | 报告 | 1. 一；<br>2. 二。 |\r\n";
            const string orphan="| 附件 | A | 复核。\r\n\r\n |";
            const string restored="| 附件 | A | 复核。 |";
            const string sample=head+raw+orphan;
            const string result=head+good+restored;
            int count;
            Test(ObsidianMarkdown.Repair(sample,out count)==result && count==2,"Obsidian restores <br> and orphan pipes");
            Test(ObsidianMarkdown.Repair(result,out count)==result && count==0,"Obsidian valid table unchanged");
            Test(ObsidianMarkdown.Repair(sample.Replace("\r","\n").Replace("\n\n","\n"),out count)==result.Replace("\r",""),"Obsidian LF preserved");
            foreach(string p in new[]{"~~~","$$","\x60\x60\x60","%%"}) {
                var code=p+"\n"+sample+"\n"+p+"\n\n";
                Test(ObsidianMarkdown.Repair(code+sample,out count)==code+result,"Obsidian keep code or formula "+p);
            }
            foreach(string s in new[]{"普通文字<br>\n\n<br>下一段",head+"| x | y | z\n\n| 1 | 2 | 3 |",
                head+"| a | b | $x<br>\n\n<br>y$ |",head+"| a | b | \x60x<br>\n\n<br>y\x60 |",
                head+"| x | y | z\n\n---\n\n正文",head+"| 一 | 二 | 三 |"}) {
                Test(ObsidianMarkdown.Repair(s,out count)==s,"Obsidian leave ambiguous or normal text intact");
            }
            Test(ObsidianMarkdown.Repair(head+"| [[笔记\\|别名]] | a\\|b | $x$。\n\n&#x20;|",out count)==head+"| [[笔记\\|别名]] | a\\|b | $x$。 |","Obsidian preserve escaped pipes and inline formulas");
            string html=Encoding.UTF8.GetString(MarkdownBody.Format(sample));
            Test(html.Contains("<table>") && html.Contains("复核。") && html.Contains("<br />") &&
                !html.Contains("&lt;br&gt;") && html.Split(new[]{"<td"},StringSplitOptions.None).Length==7,"rich preview has all data cells and safe breaks");
            html=Encoding.UTF8.GetString(MarkdownBody.Format(head+"| <br onclick='alert()'> | \x60<br>\x60 | $a<br>b$ |\n\n<script>test</script>"));
            Test(!html.Contains("<script>") && !html.Contains("<br onclick") && html.Contains("<code>&lt;br&gt;</code>") &&
                html.Contains("$a&lt;br&gt;b$"),"literal HTML, formula and code cannot become raw tags");
        }
        static void MarkdownTests() {
            string token=new string('\x60',3);
            string code=token+"python\r\nprint(1)\r\n"+token+"\r\n";
            string output=token+"text\n1\n"+token+"\n\n";
            string body="### 结果 🚀\n\n**保留** \x60x=2\x60\n\n"+code+"下一段  \r\n\n- 甲\n- 乙\n\n|列|值|\n|---|---|\n|A|1|\n";
            Test(Gemini.Clean("\uFEFF\n  "+code+"\r\n"+output+body)==body,"only remove complete adjacent prefix with output");
            Test(Gemini.Clean(body)==body && Gemini.Clean("说明\n"+code+body)=="说明\n"+code+body,"middle code and preface survive unchanged");
            Test(Gemini.Clean(code+output)==code+output && Gemini.Clean(code)==code,"code-only copies kept");
            string partial=code+token+"text\nmissing closing fence";
            Test(Gemini.Clean(partial)==partial,"unfinished last leading block preserves everything");
            Test(Gemini.Clean("~~~~js\n~~~\n~~~~\n    indented\n"+body)=="    indented\n"+body,"match fence character and minimum width");
            Test(Gemini.Clean("\x60a\x60\n"+code+body)=="\x60a\x60\n"+code+body,"leading inline code counts as prose");
            Test(Gemini.Clean("~~~\n   x\n~~~\n\n"+body)==body,"tilde prefix");
            Test(Gemini.HasTitle("Google Gemini - Google Chrome") && Gemini.HasTitle("对话 - Gemini - Microsoft Edge") &&
                 !Gemini.HasTitle("Gemini API quickstart - Microsoft Edge") && !Gemini.HasTitle("How to use Gemini - Chrome"),"specific Gemini browser titles");
            Test(Gemini.Matches("chrome","Version:1.0\r\nSourceURL:https://gemini.google.com/app/abc\r\n<html>",false) &&
                Gemini.Matches("Gemini",null,false) && Gemini.Matches("msedge",null,true) &&
                !Gemini.Matches("chrome","SourceURL:https://gemini.google.com.example.com/",true) &&
                !Gemini.Matches("chrome","<p>\nSourceURL:https://gemini.google.com/app",false) &&
                !Gemini.Matches("notepad",null,true),"source header takes precedence over title");
            var data=MarkdownBody.Format(body);
            string all=Encoding.UTF8.GetString(data);
            Func<string,int> offset=name=>Int32.Parse(all.Substring(all.IndexOf(name+":",StringComparison.Ordinal)+name.Length+1,10));
            int first=offset("StartFragment"), last=offset("EndFragment");
            string html=Encoding.UTF8.GetString(data,first,last-first);
            Test(offset("EndHTML")==data.Length-1 && data[offset("StartHTML")]=='<' && data[last]=='<' &&
                html.Contains("🚀") && html.Contains("<strong>保留</strong>") && html.Contains("<h3>") &&
                html.Contains("<code>x=2</code>") && html.Contains("<pre>") && html.Contains("print(1)") &&
                html.Contains("<ul>") && html.Contains("<table>"),"Unicode CF_HTML byte offsets, heading, emphasis, inline and block code, list and table");
            string links=Encoding.UTF8.GetString(MarkdownBody.Format("<script>bad</script>\n\n![pic](https://example.org/1.png) [site](https://example.org/) [bad](javascript:foo) [local](file:///D:/x)"));
            Test(!links.Contains("<script>") && !links.Contains("<img") && links.Contains("href=\"https://example.org/\"") &&
                !links.Contains("href=\"javascript:") && !links.Contains("href=\"file:"),"no raw HTML, automatic image fetches or active non-web links");
        }
        static void ImageStorageTests() {
            const int w=1920,h=1080;
            var pixels=new byte[w*h*4];
            for(int y=0;y<h;y++) for(int x=0;x<w;x++) {
                int i=4*(y*w+x);
                pixels[i]=(byte)(x/180*10);
                pixels[i+1]=(byte)(y%42<2?48:225);
                pixels[i+2]=(byte)(y/90*15);
                pixels[i+3]=(byte)(x%100==0?128:255);
            }
            var picture=BitmapSource.Create(w,h,96,96,PixelFormats.Bgra32,null,pixels,w*4);
            var start=System.Diagnostics.Stopwatch.StartNew();
            var clip=Clip.Image(picture,"demo",32L*1024*1024);
            Console.WriteLine("Synthetic 1080p: {0} raw bytes, {1} accounted bytes, {2} ms",pixels.Length,clip.Cost,start.ElapsedMilliseconds);
            Test(clip.Cost<pixels.Length/2 && clip.IsPicture,"compressed screenshot reduces resident history");
            var copy=new byte[pixels.Length];
            clip.Picture().CopyPixels(copy,w*4,0);
            Test(copy.SequenceEqual(pixels),"compressed BGRA and alpha exact round trip");
            Test(clip.Picture(92)==clip.Picture(92) && clip.Picture(1300).PixelWidth==1300,"compressed cached thumbnail and large preview");
            var same=Clip.Image(picture,"another app",32L*1024*1024);
            Test(clip.Same(same) && clip.Same(new Clip{W=w,H=h,Pixels=pixels}),"compressed and uncompressed duplicate detection");
            Test(Clip.Image(picture,"demo",1024L)==null,"decoded image size guard retained");
            var noise=new byte[512*512*4];
            new Random(37).NextBytes(noise);
            var noisy=Clip.Image(BitmapSource.Create(512,512,96,96,PixelFormats.Bgra32,null,noise,512*4),"demo",8L*1024*1024);
            Test(noisy.Cost>=noise.Length && noisy.Pixels.SequenceEqual(noise),"incompressible pixels keep original representation");
        }
        [STAThread] public static int Main() {
            try {
                LoginStartTests();
                MarkdownTests();
                ObsidianTests();
                ImageStorageTests();
                string here=AppDomain.CurrentDomain.BaseDirectory;
                string dir=Path.Combine(here,"示例");
                var testRoot=Path.GetFullPath(Path.Combine(here,"checks"));
                Directory.CreateDirectory(testRoot);
                string one=Path.Combine(dir,"会前提要.md"), two=Path.Combine(dir,"讨论清单.txt");
                string session=Path.Combine(testRoot,Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(session);
                string bookPath=Path.Combine(session,"常用Prompt.xml");
                var book=new PromptBook(bookPath);
                var initialPrompt=book.Items.Single();
                Test(initialPrompt.Matches("行动项") && initialPrompt.Matches("负责人和截止日期") && !File.Exists(bookPath),"seeded Prompt and no automatic writes");
                var multi=new PromptItem("Proof & <demo>","  **先整理。**\r\n再给出自己的判断。\n<> & \"测试\"  ");
                book.Change(null,multi);
                var reloaded=new PromptBook(bookPath);
                Test(reloaded.Items.Count()==2 && reloaded.Items.First().Body==multi.Body && reloaded.Items.First().Matches("PROOF"),"Prompt multiline Markdown and XML round trip");
                reloaded.Change(reloaded.Items.First(),new PromptItem("新标题","新正文"));
                Test(new PromptBook(bookPath).Items.First().Title=="新标题","Prompt edit persists");
                foreach(var item in reloaded.Items.ToArray()) reloaded.Change(item,null);
                Test(!new PromptBook(bookPath).Items.Any(),"deleting last Prompt does not re-seed");
                bool rejected=false;
                try {new PromptItem("空","  ");}catch(InvalidDataException){rejected=true;}
                Test(rejected,"reject empty Prompt");
                File.WriteAllText(bookPath,"<invalid/>");
                rejected=false;
                try {new PromptBook(bookPath);}catch(InvalidDataException){rejected=true;}
                Test(rejected && File.ReadAllText(bookPath)=="<invalid/>","do not replace unreadable Prompt file");
                string copy=Path.Combine(session,"讨论清单.txt");
                File.WriteAllText(copy, "different data",Encoding.UTF8);
                string third=Path.Combine(session,"周报 A (修订版).csv");
                File.WriteAllText(third,"a,b",Encoding.UTF8);
                string mixed="**本周小结**\n\n请看[提要]("+one.Replace('\\','/')+")，谢谢。\n\n[提要]("+one+")\n- `"+two+"`\n[表格]("+third+")";
                Reply reply=Reply.Parse(mixed);
                Test(reply.Body=="本周小结\r\n\r\n请看会前提要.md，谢谢。\r\n\r\n会前提要.md\r\n- 讨论清单.txt\r\n周报 A (修订版).csv","preserve actual filenames in prose and separate lines");
                Test(reply.Files.Count==3 && reply.Files.All(f=>f.Chosen),"3 distinct candidates including spaces & parentheses");
                Test(Reply.Parse("附件："+third).Files.Count==1,"bare path with spaces");
                Test(Reply.Parse("文件:"+two).Files.Count==1,"ASCII colon before drive");
                Test(Reply.Parse("正文\n\n## 附件\n- [附表]("+third+")\n- "+two).Body=="正文\r\n\r\n附件\r\n- 周报 A (修订版).csv\r\n- 讨论清单.txt","keep attachment list and heading");
                Test(Reply.Parse("正文\n**附件**："+two).Body=="正文\r\n附件：讨论清单.txt","bold attachment label");
                var rich=Reply.Parse("正文\n讨论清单.txt");
                string html="<a href='"+new Uri(two).AbsoluteUri+"'><span>讨论清单.txt</span></a>";
                Test(rich.RecoverLinks("正文\n讨论清单.txt",html)==1 && !rich.Files.Single().Chosen && rich.Body=="正文\r\n讨论清单.txt","visible file link from HTML needs selection");
                Test(Reply.Parse("正文").RecoverLinks("正文",html)==0,"ignore invisible HTML links");
                Test(Reply.Parse("`"+one+"`\r\n"+two).Body=="会前提要.md\r\n讨论清单.txt","files only");
                Test(Reply.Parse("说明见 `"+two+"`。").Body=="说明见 讨论清单.txt。","inline filename");
                Test(Reply.Parse("[资料]("+new Uri(third).AbsoluteUri+")").Files.Count==1,"encoded file URI");
                Test(Reply.Parse("["+one+"](/"+one.Replace('\\','/')+")").Files.Count==1,"leading /C:/");
                Test(Reply.Parse("```ps\n"+two+"\n```").Files.Count==0,"no candidates in code");
                Test(Reply.Parse("请看[网站](https://example.org/help/2026) 和 1/3").Body=="请看网站（https://example.org/help/2026） 和 1/3","keep web URLs and numbers");
                Test(Reply.Parse("中文 / English\nA/B 3:2").Body=="中文 / English\r\nA/B 3:2","normal text");
                Test(Reply.Parse("附件：D:\\项目\\不存在.pdf\n这部分保留。").Body=="附件：不存在.pdf\r\n这部分保留。","keep name of missing file");
                Test(Reply.Parse("[下载](sandbox:/mnt/data/demo.pdf)\n普通文本").Body=="demo.pdf\r\n普通文本","sandbox links");
                string wrapped="sandbox:/"+third.Replace('\\','/');
                var chat=Reply.Parse("## 正文\n[表格]("+wrapped+") ｜ [附录](sandbox:/"+one.Replace('\\','/')+")",true);
                Test(chat.Files.Count==2 && chat.Files.All(f=>f.Chosen) && chat.Files[0].Path==third &&
                     chat.Files[0].Alias=="表格" && chat.Files[1].Path==one &&
                     chat.Body=="## 正文\r\n周报 A (修订版).csv ｜ 会前提要.md","ChatGPT local sandbox files and body");
                Test(Reply.Parse(wrapped).Files.Single().Path==third,"ChatGPT bare sandbox drive and spaces");
                Test(Reply.Parse("[表]("+wrapped.Replace(" ","%20")+")").Files.Single().Path==third,"ChatGPT encoded spaces");
                string underscore=Path.Combine(session,"draft_copy.txt");
                File.WriteAllText(underscore,"not a child");
                string wrappedName="sandbox:/"+underscore.Replace('\\','/');
                Test(Reply.Parse("[表]("+wrappedName.Replace("draft_","draft/_")+")").Files.Count==0,
                     "never collapse folder and underscore into a different attachment");
                Test(Reply.Parse("[表]("+wrappedName.Replace("draft_",@"draft\_")+")").Files.Single().Path==underscore,
                     "literal Markdown escape in a local sandbox filename");
                Test(Reply.Parse("[表]("+wrapped+")\n[重复]("+third+")").Files.Count==1,"deduplicate shared local path");
                Test(!Reply.Parse("[行]("+wrapped+"#L5)").Files.Single().Chosen,"wrapped line reference");
                Test(Reply.Parse("~~~\n[说明]("+wrapped+")\n~~~").Files.Count==0,"skip sandbox example inside a fence");
                var recoveredChat=Reply.Parse("表格");
                Test(recoveredChat.RecoverLinks("表格","<a href=\""+wrapped+"\">表格</a>")==1 &&
                     !recoveredChat.Files.Single().Chosen && recoveredChat.Files.Single().Path==third,"visible HTML sandbox link remains opt-in");
                foreach (string bad in new[]{"sandbox:/mnt/data/demo.pdf","sandbox://server/share/data.pdf",
                    "sandbox:/"+third.Replace('\\','/').Replace("/周报","/elsewhere/../周报"),
                    wrapped+":stream","sandbox:/C:/Windows/notepad.exe","sandbox:/mnt/data/"+third.Replace('\\','/')})
                    Test(Reply.Parse("[下载]("+bad+")").Files.Count==0,"sandbox cloud or disallowed target");
                Test(Reply.Parse(@"\\server\share\demo.doc").Files.Count==0,"no network shares");
                Test(!Reply.Allowed(@"C:\Windows\notepad.exe") && !Reply.Allowed(dir) && !Reply.Allowed(one+":stream"),"exclude executable directory and stream");
                Test(!Reply.Parse("[提要]("+one+"#L8)").Files.Single().Chosen,"line references unchecked");
                Test(CopySource.Accepted("Codex") && CopySource.Accepted("ChatGPT") && !CopySource.Accepted("chrome") && !CopySource.Accepted("CodexCopy"),"follow allowlist");
                reply.AddFile(copy,true);
                reply.Files.First().Chosen=false;
                var checkedPaths=Batch.Check(reply.Files);
                Test(checkedPaths.Length==3 && !checkedPaths.Contains(one),"selection respected");
                var obj=new DataObject(DataFormats.FileDrop,checkedPaths);
                Test(((string[])obj.GetData(DataFormats.FileDrop)).SequenceEqual(checkedPaths),"file drop data roundtrip");
                string staged=Batch.Save(session,checkedPaths);
                Test(Directory.GetFiles(staged).Length==3 && File.ReadAllBytes(two).SequenceEqual(File.ReadAllBytes(Path.Combine(staged,Path.GetFileName(two)))) &&
                    File.ReadAllBytes(copy).SequenceEqual(File.ReadAllBytes(Path.Combine(staged,"讨论清单 (2).txt"))),"stage, resolve collisions, preserve content");
                Test(Batch.Save(session,checkedPaths)!=staged,"unique batch");
                Test(Reply.Parse("请看[下载]("+new Uri(third).AbsoluteUri+")。").Body=="请看周报 A (修订版).csv。","decoded original name");
                Test(Reply.Parse("[演示]("+two+"#L8)").Body=="讨论清单.txt","no line number");
                Test(!Reply.Parse("正文 https://example.org/abc.pdf").HasPaths,"ordinary website is untouched");
                Test(Reply.Parse("可用 "+two+" 和 "+one+"。").Body=="可用 讨论清单.txt 和 会前提要.md。","two paths within a sentence");
                Test(!Reply.Parse("// 输出版本 v1.0\nconst x = 2; // 备注").HasPaths,"do not rewrite code comments");
                string literal=Path.Combine(session,"进度%20表.txt");
                File.WriteAllText(literal,"ok");
                Test(Reply.Parse(literal).Body=="进度%20表.txt","preserve literal percent filename");
                Test(reply.Files[0].Alias=="提要" && reply.Files[0].Name=="会前提要.md","link alias and disk name");
                var alias=Reply.Parse(two+"\n[清单]("+two+")");
                Test(alias.Files.Single().Alias=="清单","late link label merged with bare path");
                var visible=Reply.Parse("讨论事项");
                int recovered=visible.RecoverLinks("讨论事项",html.Replace("讨论清单.txt","讨论事项"));
                Test(recovered==1 && visible.Files[0].Alias=="讨论事项" && !visible.Files[0].Chosen && visible.Body=="讨论清单.txt","visible HTML alias paired with actual filename");
                var history=new History(new Options{Count=10,MB=32});
                for(int n=0;n<35;n++) history.AddText("abc"+n,"editor");
                Test(history.Items.Count==10 && history.Items.Last().Body=="abc25","count cap and oldest-first eviction");
                history.AddText("abc29","editor");
                Test(history.Items.Count==10 && history.Items[0].Body=="abc29","move duplicate to top");
                history.Preferences.Paused=true;
                history.AddText("private","editor");
                Test(!history.Items.Any(x=>x.Body=="private"),"pause");
                history.Preferences.Paused=false;
                history.AddText("one","codex",alias.Files);
                Test(history.Items[0].Matches(3,"清单") && history.Items[0].Matches(1,"讨论清单.txt"),"search alias and filename");
                var a=new Clip{Pixels=new byte[2048*2048*4],W=2048,H=2048};
                var b=new Clip{Pixels=new byte[2048*2048*4],W=2048,H=2048};
                b.Pixels[1]=1;
                history.Add(a);history.Add(b);
                Test(history.Items.Count==1 && history.Items[0]==b && history.Used<history.Budget,"byte limit removes oldest large image");
                history.Clear();
                Test(history.Used==0 && history.Items.Count==0,"release history");
                Test(!Options.DefaultFolder().StartsWith(@"C:\",StringComparison.OrdinalIgnoreCase),"non-system default path");
                Test(!Options.IsLocal(@"\\server\share") && Options.IsLocal(@"D:\随手复制\暂存"),"manual folder choice");
                var preferencesFile=Path.Combine(session,"test-preferences.ini");
                var originalOptions=new Options{Count=30,MB=64,Folder=Path.Combine(session,"用户指定的路径"),Paused=true,FilterGemini=false,RichMarkdown=false};
                originalOptions.SaveTo(preferencesFile);
                originalOptions.MB=256;
                originalOptions.SaveTo(preferencesFile);
                var loaded=Options.ReadFrom(preferencesFile);
                Test(loaded.Count==30 && loaded.MB==256 && loaded.Folder==originalOptions.Folder && loaded.Paused,"preferences survive restart");
                Test(!loaded.FilterGemini && !loaded.RichMarkdown && new Options().FilterGemini && new Options().RichMarkdown,"default and saved rule switches");
                Test(File.ReadAllLines(preferencesFile).Length==8 && !File.ReadAllText(preferencesFile).Contains("讨论清单"),"preferences file has eight settings and no clipboard history");
                File.WriteAllLines(preferencesFile,File.ReadAllLines(preferencesFile).Take(4));
                var migrated=Options.ReadFrom(preferencesFile);
                Test(migrated.FilterGemini && migrated.RichMarkdown && migrated.Count==30 && migrated.Paused,"read v1.2 settings");
                Test(Reply.Parse("# 标题\n**见** [文件]("+one+")",true).Body=="# 标题\r\n**见** 会前提要.md","Codex keeps Markdown during file extraction");
                var customBatch=Batch.Save(Options.CheckFolder(loaded.Folder),new[]{one});
                Test(Path.GetDirectoryName(customBatch)==loaded.Folder && File.Exists(Path.Combine(customBatch,Path.GetFileName(one))),"staging respects custom folder");
                var app=new App();
                string sizePath=Path.Combine(session,"弹窗.ini");
                Test(app.Recent.Preferences.Count==100 && app.Recent.Preferences.MB==128,"default 100 records under 128 MB budget");
                app.SavePopupResize(386,262,510,262,o=>o.SaveTo(sizePath));
                var restoredSize=Options.ReadFrom(sizePath);
                Test(restoredSize.PopupWidth==510 && restoredSize.PopupHeight==0,"width adjustment preserves automatic height");
                app.SavePopupResize(510,262,510,338,o=>o.SaveTo(sizePath));
                app.Recent.Preferences=Options.ReadFrom(sizePath);
                app.Layout(true);
                Test(app.Window.Width==510 && app.Window.Height==338,"both popup dimensions survive reopening from disk");
                app.Layout(false);
                Test(app.Window.Width==644 && app.Window.Height==392,"popup size is independent of main window");
                try {app.SavePopupResize(510,338,640,432,o=>{throw new IOException();});}catch(IOException){}
                Test(app.Recent.Preferences.PopupWidth==510 && app.Recent.Preferences.PopupHeight==338,"failed resize save rolls back");
                app.Recent.Preferences=new Options();
                app.Example();
                var w=app.Window;
                Test(((StackPanel)w.FindName("Rows")).Children.Count==3,"WPF example rows");
                Test(((Button)w.FindName("Both")).IsEnabled,"combined action");
                app.Layout(false);
                Render(app,Path.Combine(testRoot,"wide.png"),644,353);
                Test(Grid.GetColumn((Border)w.FindName("FileCard"))==2,"wide view uses adjacent panes");
                Render(app,Path.Combine(testRoot,"preview.png"),458,380);
                Test(Grid.GetColumn((Border)w.FindName("FileCard"))==0,"narrow view stacks the panes");
                Test(w.Icon!=null && ((BitmapSource)w.Icon).PixelWidth==64,"embedded application artwork in title bar");
                using(var trayIcon=Resources.LoadIcon(16)) {
                    Test(trayIcon.Width==16 && trayIcon.Height==16,"small tray icon available");
                }
                Render(app,Path.Combine(testRoot,"small.png"),452,340);
                var row=(DockPanel)((StackPanel)w.FindName("Rows")).Children[0];
                ((MenuItem)row.ContextMenu.Items[1]).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                Test(((TextBlock)w.FindName("FileInfo")).Text=="已选 1 / 3","right click choose only");
                ((Button)w.FindName("Toggle")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                ((Button)w.FindName("Toggle")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Test(!((Button)w.FindName("Both")).IsEnabled && !((Button)w.FindName("CopyFiles")).IsEnabled,"disable empty selection");
                ((Button)w.FindName("View")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Test(((TextBox)w.FindName("Text")).Text.Contains("]("),"view original");
                ((Button)w.FindName("Clear")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Test(((TextBox)w.FindName("Text")).Text=="" && !((Button)w.FindName("CopyText")).IsEnabled,"clear");
                Render(app,Path.Combine(testRoot,"empty.png"),458,380);
                Render(app,Path.Combine(testRoot,"empty-wide.png"),644,353);
                app.Example();
                app.Layout(true);
                Render(app,Path.Combine(testRoot,"popup.png"),386,223);
                app.LoadReply("下载 [进度]("+one+")");
                Render(app,Path.Combine(testRoot,"single.png"),386,163);
            } catch (Exception ex) { failed++; Console.WriteLine(ex.ToString()); }
            Console.WriteLine("Failures: "+failed);
            return failed==0?0:1;
        }
    }
}
