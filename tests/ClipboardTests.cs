using System;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;

namespace ReplyCopy {
    internal static class ClipboardTests {
        [DllImport("user32.dll", CharSet=CharSet.Unicode, SetLastError=true)]
        static extern IntPtr CreateWindowStation(string name, uint flags, uint access, IntPtr security);
        [DllImport("user32.dll", SetLastError=true)] static extern bool SetProcessWindowStation(IntPtr station);
        [DllImport("user32.dll")] static extern IntPtr GetProcessWindowStation();
        [DllImport("user32.dll", CharSet=CharSet.Unicode, SetLastError=true)]
        static extern IntPtr CreateDesktop(string name,IntPtr device, IntPtr mode, uint flags, uint access, IntPtr security);
        [DllImport("user32.dll")] static extern IntPtr GetThreadDesktop(uint thread);
        [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();
        [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
        struct Startup {
            public int cb;
            public string reserved, desktop, title;
            public uint x,y,cx,cy,cols,rows,fill,flags;
            public ushort show,bytes;
            public IntPtr reserved2, stdin, stdout, stderr;
        }
        [StructLayout(LayoutKind.Sequential)]
        struct Child { public IntPtr process,thread; public uint pid,tid; }
        [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
        static extern bool CreateProcess(string path, StringBuilder args,IntPtr p,IntPtr t,bool inherit,uint flags,IntPtr env,string cwd,ref Startup si,out Child child);
        [DllImport("kernel32.dll")] static extern uint WaitForSingleObject(IntPtr handle,uint ms);
        [DllImport("kernel32.dll")] static extern bool GetExitCodeProcess(IntPtr handle,out uint code);
        [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr handle);
        [DllImport("user32.dll")] static extern int CountClipboardFormats();
        [DllImport("user32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
        static extern bool GetUserObjectInformation(IntPtr station, int index, StringBuilder info, int bytes, out int needed);
        static string Name(IntPtr station) {
            int size;
            var buf=new StringBuilder(260);
            if (!GetUserObjectInformation(station,2,buf,buf.Capacity*2,out size)) throw new Exception("Cannot identify station");
            return buf.ToString();
        }
        static void Check(bool ok, string action) {
            if (!ok) throw new Exception(action+" failed, error "+Marshal.GetLastWin32Error());
            Console.WriteLine("PASS "+action);
        }
        // Use an empty noninteractive station, never the input desktop. Fail closed before clipboard writes.
        [STAThread] public static int Main(string[] args) {
            try {
                var initial=GetProcessWindowStation();
                if (args.Length>0) {
                    Check(Name(initial)==args[0] && !Name(initial).Equals("WinSta0",StringComparison.OrdinalIgnoreCase) && !Environment.UserInteractive,"isolated from interactive session");
                    Check(Name(GetThreadDesktop(GetCurrentThreadId()))==args[1] && args[1].StartsWith("Test"),"dedicated test desktop");
                    if (args.Length==3 && args[2]=="external") {
                        Clipboard.SetText(@"文件 D:\项目\报告.pdf，保留原文。");
                        System.Threading.Thread.Sleep(500);
                        return 0;
                    }
                    if (CountClipboardFormats()!=0 && Clipboard.ContainsData("ExcludeClipboardContentFromMonitorProcessing") &&
                        Clipboard.ContainsText() && Clipboard.GetText()=="skip this") Clipboard.Clear();
                    // A failed run may leave our own synthetic text on the noninteractive station.
                    if (Clipboard.ContainsText() && (Clipboard.GetText()=="保留当前草稿" || Clipboard.GetText()=="停止插入"))
                        Clipboard.Clear();
                    Check(CountClipboardFormats()==0,"empty test clipboard");
                    try {return RunTest();} finally {Clipboard.Clear();}
                }
                var station=CreateWindowStation(null,0,0x02000000,IntPtr.Zero);
                Check(station!=IntPtr.Zero && station!=initial && !Name(initial).Equals(Name(station),StringComparison.OrdinalIgnoreCase)
                    && Name(station).Length>0 && !Name(station).Equals("WinSta0",StringComparison.OrdinalIgnoreCase),"separate noninteractive test station");
                Check(SetProcessWindowStation(station),"private test window station");
                string name="Test"+Guid.NewGuid().ToString("N");
                var desktop=CreateDesktop(name,IntPtr.Zero,IntPtr.Zero,0,0x0083,IntPtr.Zero);
                Check(desktop!=IntPtr.Zero,"create isolated desktop");
                var si=new Startup { cb=Marshal.SizeOf(typeof(Startup)), desktop=Name(station)+"\\"+name };
                string exe=Assembly.GetExecutingAssembly().Location;
                var command=new StringBuilder("\""+exe+"\" \""+Name(station)+"\" "+name);
                Child child;
                Check(CreateProcess(exe,command,IntPtr.Zero,IntPtr.Zero,false,0,IntPtr.Zero,null,ref si,out child),"run on isolated desktop");
                CloseHandle(child.thread);
                uint exitCode;
                if (WaitForSingleObject(child.process,90000)!=0 || !GetExitCodeProcess(child.process,out exitCode)) throw new Exception("Test timed out");
                CloseHandle(child.process);
                Console.WriteLine("Clipboard test exit code "+exitCode);
                return (int)exitCode;
            } catch (Exception ex) { Console.WriteLine(ex); return 1; }
        }
        static void ExternalCopy() {
            string station=Name(GetProcessWindowStation()), name=Name(GetThreadDesktop(GetCurrentThreadId()));
            var si=new Startup { cb=Marshal.SizeOf(typeof(Startup)),desktop=station+"\\"+name };
            var exe=Assembly.GetExecutingAssembly().Location;
            var command=new StringBuilder("\""+exe+"\" \""+station+"\" "+name+" external");
            Child child;
            Check(CreateProcess(exe,command,IntPtr.Zero,IntPtr.Zero,false,0,IntPtr.Zero,null,ref si,out child),"separate clipboard producer");
            CloseHandle(child.thread);
            for(int n=0;n<35 && WaitForSingleObject(child.process,0)!=0;n++) Pump(80);
            CloseHandle(child.process);Pump(150);
        }
        [DllImport("user32.dll")] static extern bool PostMessage(IntPtr hwnd,uint message,IntPtr w,IntPtr l);
        static void Shortcut(Window window,int id) {
            var h=new System.Windows.Interop.WindowInteropHelper(window).Handle;
            Check(PostMessage(h,0x312,new IntPtr(id),IntPtr.Zero),"deliver local hotkey message");
            Pump(110);
        }
        static void Pump(int ms) {
            var frame=new System.Windows.Threading.DispatcherFrame();
            var timer=new System.Windows.Threading.DispatcherTimer { Interval=TimeSpan.FromMilliseconds(ms) };
            timer.Tick+=delegate { timer.Stop(); frame.Continue=false; };
            timer.Start();
            System.Windows.Threading.Dispatcher.PushFrame(frame);
        }
        static void Capture(Window window,string filename) {
            window.UpdateLayout();
            var root=(FrameworkElement)window.Content;
            // The native title bar and resize frame are not rendered by WPF.
            var client=System.Windows.Controls.Primitives.LayoutInformation.GetLayoutSlot(root);
            int width=(int)Math.Ceiling(client.Width), height=(int)Math.Ceiling(client.Height);
            var picture=new System.Windows.Media.Imaging.RenderTargetBitmap(width,height,96,96,System.Windows.Media.PixelFormats.Pbgra32);
            var backdrop=new System.Windows.Media.DrawingVisual();
            using(var dc=backdrop.RenderOpen()) dc.DrawRectangle(window.Background,null,new Rect(0,0,width,height));
            picture.Render(backdrop);
            picture.Render(root);
            var encoder=new System.Windows.Media.Imaging.PngBitmapEncoder();
            encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(picture));
            var dir=System.IO.Path.GetFullPath(System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"checks"));
            System.IO.Directory.CreateDirectory(dir);
            using(var output=System.IO.File.Create(System.IO.Path.Combine(dir,filename))) encoder.Save(output);
        }
        static void GeminiCopies(App app) {
            string fence=new string('\x60',3);
            string prefix=fence+"python\r\nprint(1)\r\n"+fence+"\r\n\r\n"+fence+"text\r\n1\r\n"+fence+"\r\n";
            string body="## 说明 👍\r\n**重点** 和 \x60value\x60\r\n\r\n"+fence+"js\r\nlet n = 3;\r\n"+fence+"\r\n结束";
            string source=prefix+body;
            Action<string> browser=url=>{
                var data=new DataObject();
                data.SetText(source);
                data.SetText("Version:1.0\r\nSourceURL:"+url+"\r\n<html><body>old</body></html>",TextDataFormat.Html);
                Clipboard.SetDataObject(data,true);
                Pump(95);
                app.ProcessCopy(CopySource.GetClipboardSequenceNumber(),"chrome",false);
                Pump(100);
            };
            string gemini="https://gemini.google.com/app/test";
            app.Recent.Clear();
            app.Following=true;
            browser("https://docs.example.net/");
            Check(Clipboard.GetText()==source && app.Recent.Items.Single().Body==source,"other browser page left untouched");
            app.Recent.Clear();
            browser(gemini);
            string html=Clipboard.GetText(TextDataFormat.Html);
            Check(Clipboard.GetText()==body && html.Contains("<strong>") && html.Contains("let n = 3;") &&
                html.Contains("<pre>") && !html.Contains("print(1)") && !html.Contains("old"),"Gemini cleaned Unicode and formatted HTML without stale prefix");
            Check(!app.Window.IsVisible && app.Recent.Items.Count==1 && app.Recent.Items[0].Body==body &&
                app.Recent.Items[0].Markdown && app.Recent.Items[0].Source=="Gemini","Gemini history only contains cleaned response, no popup");
            Clipboard.SetText("other copy");
            app.OpenHistory();
            ((Button)app.HistoryWindow.FindName("Use")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(Clipboard.GetText()==body && Clipboard.GetText(TextDataFormat.Html)==html,"restored history retains Markdown and CF_HTML");
            app.Recent.Preferences.FilterGemini=false;
            browser(gemini);
            Check(Clipboard.GetText()==source && Clipboard.GetText(TextDataFormat.Html).Contains("old"),"disabled filter preserves original content and HTML");
            app.Recent.Preferences.FilterGemini=true;
            app.Following=false;
            browser(gemini);
            Check(Clipboard.GetText()==source,"paused auto-processing respects browser content");
            app.CleanOnce();
            Check(Clipboard.GetText()==body && Clipboard.ContainsText(TextDataFormat.Html),"manual cleanup when origin is not recognized");
            app.Following=true;
            app.Recent.Preferences.Paused=true;
            app.Recent.Clear();
            app.Recent.Preferences.RichMarkdown=false;
            browser(gemini);
            Check(Clipboard.GetText()==body && !Clipboard.ContainsText(TextDataFormat.Html) && app.Recent.Items.Count==0,
                "paused history and disabled rich text still allow cleanup");
            app.Recent.Preferences.RichMarkdown=true;
            Clipboard.SetText(body);
            Pump(80);
            app.ProcessCopy(CopySource.GetClipboardSequenceNumber(),"Gemini",false);
            Check(Clipboard.GetText()==body && Clipboard.GetText(TextDataFormat.Html).Contains("let n = 3;"),"Gemini without a prefix keeps middle code and adds rich text");
            foreach (string raw in new[]{prefix,prefix+fence+"py\r\nbroken"}) {
                Clipboard.SetText(raw);
                Pump(80);
                uint seq=CopySource.GetClipboardSequenceNumber();
                app.ProcessCopy(seq,"Gemini",false);
                Check(CopySource.GetClipboardSequenceNumber()==seq && Clipboard.GetText()==raw,"code-only or malformed copy keeps all original formats");
            }
            var excluded=new DataObject();
            excluded.SetText(source);
            excluded.SetData("ExcludeClipboardContentFromMonitorProcessing",new System.IO.MemoryStream(new byte[4]),false);
            Clipboard.SetDataObject(excluded,true);
            Pump(80);
            app.ProcessCopy(CopySource.GetClipboardSequenceNumber(),"Gemini",false);
            app.CleanOnce();
            Check(Clipboard.GetText()==source && !Clipboard.ContainsText(TextDataFormat.Html),"private clipboard not touched by Gemini rule");
            app.Recent.Preferences.Paused=false;
            app.AcceptCopy("## 标题\r\n**附件** [文件](D:/missing/foo.pdf)",null,true,()=>true);
            Check(Clipboard.GetText()=="## 标题\r\n**附件** foo.pdf" && Clipboard.GetText(TextDataFormat.Html).Contains("<strong>") &&
                !Clipboard.GetText(TextDataFormat.Html).Contains("missing"),"Codex Markdown and rich text do not re-expose removed paths");
            app.Recent.Clear();
        }
        static int RunTest() {
            bool acceptTestCopy=false;
            uint sourceSequence=0;
            string registration=null;
            var login=new LoginStart(@"D:\测试 应用\随手复制.exe",()=>registration,v=>registration=v);
            var app=new App(name=>acceptTestCopy && name=="ClipboardTests" &&
                (sourceSequence==0 || CopySource.GetClipboardSequenceNumber()==sourceSequence),null,login);
            app.Start();
            Check(app.Following && !app.Window.IsVisible,"hidden startup with automatic following");
            app.Example();
            Window window=app.Window;
            Action<string> click=name=>((Button)window.FindName(name)).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            click("CopyFiles");
            var list=Clipboard.GetFileDropList();
            Check(list.Count==3 && list.Cast<string>().All(System.IO.File.Exists),"actual Windows file-drop clipboard round trip");
            click("CopyText");
            string text=Clipboard.GetText();
            Check(text.Contains("例会材料") && !text.Contains(":\\") && !text.Contains(":/") && !Clipboard.ContainsFileDropList(),"actual Windows cleaned text clipboard round trip");
            click("Clear");
            Clipboard.SetText("新的回复\r\n[下载]("+list[0]+")");
            click("Paste");
            string expected="新的回复\r\n"+System.IO.Path.GetFileName(list[0]);
            Check(((TextBox)window.FindName("Text")).Text==expected && ((StackPanel)window.FindName("Rows")).Children.Count==1,"manual paste preserves names");
            Check(Clipboard.GetText()==expected,"manual paste immediately writes cleaned text");
            var chatPaths=list.Cast<string>().ToArray();
            string chatReply="附件\r\n"+String.Join(" ｜ ",chatPaths.Select((p,i)=>"[材料"+(i+1)+"](sandbox:/"+p.Replace('\\','/')+")"));
            app.AcceptCopy(chatReply,null,true,()=>true,"ChatGPT");
            Check(window.IsVisible && app.Compact && app.VisibleFiles.Count(f=>f.Chosen)==3 &&
                !Clipboard.GetText().Contains("sandbox:") && app.VisibleFiles.First().Alias=="材料1",
                "ChatGPT desktop popup auto-selects all local sandbox attachments");
            click("QuickCopy");
            Check(Clipboard.GetFileDropList().Cast<string>().SequenceEqual(chatPaths),
                "ChatGPT one click produces original files, not paths or downloads");
            app.OnDropResult(DragDropEffects.Copy);
            app.Recent.Clear();
            string sample="明天用[本周进度汇总]("+list[0]+")。\r\n[会议要点]("+list[1]+")\r\n[待确认问题]("+list[2]+")";
            string clean="明天用进度表.csv。\r\n会前提要.md\r\n讨论清单.txt";
            Clipboard.SetText(sample);
            sourceSequence=CopySource.GetClipboardSequenceNumber();
            acceptTestCopy=true;
            Pump(420);
            acceptTestCopy=false;
            Check(Clipboard.GetText()==clean,"automatic rewrite with three real filenames");
            Check(window.IsVisible && !window.ShowActivated && app.Compact && window.Topmost,"non-activating popup");
            Check(((StackPanel)window.FindName("Rows")).Children.Count==3,"popup lists files");
            Check(app.Recent.Items.Count==1 && app.Recent.Items[0].Body==clean && app.Recent.Items[0].Files.Length==3,"one rich reply record, no duplicate");
            Capture(window,"live-popup.png");
            var fileScroll=(ScrollViewer)window.FindName("FileScroll");
            Check(fileScroll.ScrollableHeight<1 && fileScroll.ViewportHeight>=90 && window.Width<=390 && window.Height<=265,
                "three full rows in compact popup without scrolling");
            var filter=(TextBox)window.FindName("Filter");
            filter.Text="会议要点";
            Check(app.VisibleFiles.Count()==1 && app.VisibleFiles.Single().Name=="会前提要.md","search within popup by alias");
            Check(((Button)window.FindName("QuickCopy")).Content.ToString()=="复制文件 (1)","quick action count follows filter");
            filter.Text="清单.txt";
            Check(Batch.Check(app.VisibleFiles).SequenceEqual(new[]{list[2]}),"only filtered files are eligible for drag or staging");
            filter.Text="nothing-matches";
            Check(!((Button)window.FindName("QuickCopy")).IsEnabled,"no matches disable file actions");
            filter.Clear();
            app.OnDropResult(DragDropEffects.None);
            Check(window.IsVisible && Clipboard.GetText()==clean,"cancelled drag leaves popup and text");
            window.UpdateLayout();
            Check(fileScroll.ScrollableHeight<1 && ((DockPanel)window.FindName("Footer")).IsVisible,"cancelled drag hint preserves file rows");
            app.OnDropResult(DragDropEffects.Copy);
            Check(!window.IsVisible && app.Following && Clipboard.GetText()==clean,"successful drag hides popup and keeps text");
            app.AcceptCopy("再发[另一份]("+list[1]+")。",null,true,()=>true);
            Check(window.IsVisible && Clipboard.GetText()=="再发会前提要.md。","ready for next copy");
            Capture(window,"live-single.png");
            Check(fileScroll.ScrollableHeight<1 && fileScroll.ViewportHeight>=30 && window.Height<=205,
                "single file fits compact popup without scrolling");
            window.Close();
            Check(!window.IsVisible && app.Following,"close to tray");
            Clipboard.SetText("普通文字");
            app.AcceptCopy("普通文字",null,true,()=>true);
            Check(!window.IsVisible && Clipboard.GetText()=="普通文字","plain text stays silent");
            app.AcceptCopy(sample,null,true,()=>false);
            Check(Clipboard.GetText()=="普通文字" && !window.IsVisible,"stale event ignored");
            int checks=0;
            app.AcceptCopy(sample,null,true,()=>++checks==1);
            Check(Clipboard.GetText()=="普通文字" && !window.IsVisible,"new clipboard wins during parsing");
            app.AcceptCopy(@"请看 D:\不存在的目录\提要.docx。",null,true,()=>true);
            Check(!window.IsVisible && Clipboard.GetText()=="请看 提要.docx。","unavailable file cleaned silently");
            Clipboard.SetText(sample);
            Pump(180);
            Check(Clipboard.GetText()==sample && !window.IsVisible,"non-matching source ignored by live listener");
            var writer=app.PublishText;
            int attempts=0;
            app.PublishText=(w,body,valid)=>{
                attempts++;
                if (attempts<=2) throw new ExternalException("busy");
                return writer(w,body,valid);
            };
            uint current=CopySource.GetClipboardSequenceNumber();
            app.AcceptCopy(sample,null,true,()=>current==CopySource.GetClipboardSequenceNumber());
            Check(window.IsVisible && app.Compact && ((StackPanel)window.FindName("Rows")).Children.Count==3,"busy clipboard cannot suppress popup");
            Pump(400);
            Check(attempts==3 && Clipboard.GetText()==clean,"retry writes clean text when available");
            app.OnDropResult(DragDropEffects.Copy);
            app.PublishText=(w,body,valid)=>{
                writer(w,body,valid);
                throw new ExternalException("failure after publishing");
            };
            current=CopySource.GetClipboardSequenceNumber();
            app.AcceptCopy("请看[详情]("+list[2]+")。",null,true,()=>current==CopySource.GetClipboardSequenceNumber());
            Check(window.IsVisible && ((StackPanel)window.FindName("Rows")).Children.Count==1 && Clipboard.GetText()=="请看讨论清单.txt。","failure after write still shows a draggable file");
            app.OnDropResult(DragDropEffects.Copy);
            app.PublishText=(w,body,valid)=>{ throw new ExternalException("busy"); };
            current=CopySource.GetClipboardSequenceNumber();
            app.AcceptCopy(sample,null,true,()=>current==CopySource.GetClipboardSequenceNumber());
            Clipboard.SetText("new clipboard");
            Pump(300);
            Check(window.IsVisible && Clipboard.GetText()=="new clipboard","retry cannot overwrite newer copy");
            app.PublishText=writer;
            app.OnDropResult(DragDropEffects.Copy);
            app.AcceptCopy(@"请看 D:\不存在的目录\提要.docx。",null,true,()=>true);
            app.OpenFull(true);
            Check(window.IsVisible && !app.Compact && ((TextBox)window.FindName("Text")).Text.Contains(@":\"),"view original via tray");
            click("Example");
            app.OpenFull();
            Pump(120);
            Capture(window,"main-wide.png");
            Check(fileScroll.ViewportHeight>=180 && window.Width<=650 && window.Height<=400,"default main window fits six complete file rows");
            window.Width=466;window.Height=423;Pump(100);
            Check(Grid.GetColumn((Border)window.FindName("FileCard"))==0,"resized main window stacks correctly");
            Capture(window,"main-small.png");
            app.Following=false;
            Check(!app.Following,"disable following");
            app.Recent.Clear();
            app.TuckAway();
            app.RegisterHistoryKey();
            ExternalCopy();
            Check(app.Recent.Items.Count==1 && app.Recent.Items[0].Body==@"文件 D:\项目\报告.pdf，保留原文。" &&
                Clipboard.GetText()==app.Recent.Items[0].Body && !window.IsVisible,"live cross-process copy with Codex following off and no rewrite");
            app.Recent.Clear();
            Clipboard.SetText("这周五下午开会，请大家提前看一下会议材料。");
            ReplyCopy.Capture.StoreOther(app.Recent,"记事本",CopySource.GetClipboardSequenceNumber());
            Check(app.Recent.Items.Single().Body.StartsWith("这周五"),"ordinary clipboard text retained");
            app.Recent.AddText("周报初稿已更新，重点看第二节。","Word");
            app.Recent.AddText("会议室 B203，周五 14:00","日历");
            app.Recent.AddText("请在周四下班前确认分工。","记事本");
            var fileSet=new System.Collections.Specialized.StringCollection();
            fileSet.AddRange(list.Cast<string>().ToArray());
            Clipboard.SetFileDropList(fileSet);
            ReplyCopy.Capture.StoreOther(app.Recent,"资源管理器",CopySource.GetClipboardSequenceNumber());
            Check(app.Recent.Items.First().Files.Length==3,"real file drop retained");
            var pixels=new byte[360*230*4];
            for (int y=0;y<230;y++) for(int x=0;x<360;x++) {
                int i=(360*y+x)*4;
                pixels[i]=(byte)(118+x/4);pixels[i+1]=(byte)(125+y/2);pixels[i+2]=(byte)(30+(x+y)/4);pixels[i+3]=255;
            }
            var pic=new Clip{W=360,H=230,Pixels=pixels};
            Clipboard.SetImage(pic.Picture());
            ReplyCopy.Capture.StoreOther(app.Recent,"截图工具",CopySource.GetClipboardSequenceNumber());
            Check(app.Recent.Items.First().IsPicture && app.Recent.Items.First().W==360,"Windows bitmap retained");
            ReplyCopy.Capture.RestoreImage(pic);
            ReplyCopy.Capture.StoreOther(app.Recent,"截图工具",CopySource.GetClipboardSequenceNumber());
            Check(app.Recent.Items.First().Pixels.SequenceEqual(pixels),"PNG pixel round trip");
            Check(ReplyCopy.Capture.IsPrivate("KeePassXC"),"password manager skipped");
            var privateData=new DataObject();
            privateData.SetText("skip this");
            privateData.SetData("ExcludeClipboardContentFromMonitorProcessing",new System.IO.MemoryStream(new byte[4]),false);
            Clipboard.SetDataObject(privateData,true);
            Check(ReplyCopy.Capture.IsPrivate("notepad"),"Windows opt-out marker");
            Clipboard.Clear();
            app.Recent.AddText(clean,"ChatGPT",Reply.Parse(sample).Files);
            for (int round=0;round<3;round++) {
                var dialogCheck=new System.Windows.Threading.DispatcherTimer {Interval=TimeSpan.FromMilliseconds(180)};
                bool seenSettings=false;
                dialogCheck.Tick+=delegate {
                    dialogCheck.Stop();
                    var wnd=(Window)typeof(App).GetField("settings",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(app);
                    if (wnd!=null) {
                        seenSettings=true;
                        var check=(CheckBox)wnd.FindName("LoginStart");
                        Check(check.IsChecked==(round==2) && check.IsEnabled,"login switch shows saved state");
                        if (round==0) {
                            Capture(wnd,"settings.png");
                            var picker=(ComboBox)wnd.FindName("HistoryLimit");
                            picker.IsDropDownOpen=true;
                            wnd.UpdateLayout();
                            var pop=(System.Windows.Controls.Primitives.Popup)picker.Template.FindName("PART_Popup",picker);
                            Check(pop!=null && pop.IsOpen && picker.Items.Count==Options.Counts.Length,"open settings limit menu");
                            picker.IsDropDownOpen=false;
                        }
                        check.IsChecked=round!=2;
                        if (round==0) wnd.Close();
                        else {
                            ((Button)wnd.FindName("SaveSettings")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                            if(wnd.IsVisible) wnd.Close();
                        }
                    }
                };
                dialogCheck.Start();
                app.Settings();
                Check(seenSettings && (registration!=null)==(round==1),"cancel, save and disable login via settings, simulated registration only");
            }
            Console.WriteLine("Noninteractive key availability H/J: "+app.HistoryKey+" / "+app.LatestKey);
            Shortcut(window,0x4268);
            Check(window.IsVisible && app.Compact && app.VisibleFiles.Count()==3,"last copied group opens directly");
            ((TextBox)window.FindName("Filter")).Text="会议要点";
            click("SearchPast");
            Check(app.HistoryWindow.IsVisible && ((TextBox)app.HistoryWindow.FindName("Query")).Text=="会议要点","carry popup query into history");
            app.HistoryWindow.Close();
            Shortcut(window,0x4268);
            Shortcut(window,0x4268);
            Check(app.HistoryWindow.IsVisible && ((Image)app.HistoryWindow.FindName("Photo")).Source!=null,"press again previews prior image");
            Capture(app.HistoryWindow,"latest.png");
            app.HistoryWindow.Close();
            Shortcut(window,0x4267);
            Pump(100);
            Check(app.HistoryWindow!=null && app.HistoryWindow.IsVisible,"history opens");
            var hw=app.HistoryWindow;
            Action<string> historyClick=idName=>((Button)hw.FindName(idName)).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Capture(hw,"history-list.png");
            var feed=(ListBox)hw.FindName("Entries");
            var seventh=feed.ItemContainerGenerator.ContainerFromIndex(6) as ListBoxItem;
            Check(seventh!=null && seventh.ActualHeight>0 &&
                seventh.TranslatePoint(new Point(0,seventh.ActualHeight),feed).Y<=feed.ActualHeight &&
                hw.Width<=670 && hw.Height<=450,"seven complete rows in default history");
            var search=(TextBox)hw.FindName("Query");
            search.Text="未命中的历史记录示例";
            Check(((ListBox)hw.FindName("Entries")).Items.Count==0,"blank search state");
            historyClick("ResetQuery");
            Check(search.Text=="" && ((ListBox)hw.FindName("Entries")).Items.Count>0,"clear history query");

            historyClick("Tab2");
            Capture(hw,"history-image.png");
            historyClick("Use");
            Check(!hw.IsVisible && ReplyCopy.Capture.HasImage,"restore image via history window");
            app.OpenHistory();historyClick("Tab3");
            ((TextBox)hw.FindName("Query")).Text="会议要点";
            Check(((ListBox)hw.FindName("Entries")).Items.Count==1,"search attachment alias");
            historyClick("OpenFiles");
            Check(window.IsVisible && app.Compact,"reopen files from clipboard history");
            app.TuckAway();
            app.OpenHistory();historyClick("Tab1");historyClick("Use");
            Check(Clipboard.GetText()==clean,"restore grouped text");
            app.OpenHistory();int size=app.Recent.Items.Count;
            historyClick("Forget");
            Check(app.Recent.Items.Count==size-1,"remove one clip");
            app.HistoryWindow.Close();
            try { GeminiCopies(app); } finally { Clipboard.Clear(); }
            var promptPath=System.IO.Path.Combine(System.IO.Path.GetTempPath(),"prompts-"+Guid.NewGuid().ToString("N")+".xml");
            app.BookFile=promptPath;
            Shortcut(window,0x4269);
            var palette=app.PromptWindow;
            Check(palette!=null && palette.IsVisible,"shortcut shows Prompt palette");
            var items=(ListBox)palette.FindName("Items");
            var q=(TextBox)palette.FindName("Search");
            Action<string> hit=id=>((Button)palette.FindName(id)).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(items.Items.Count==1 && !System.IO.File.Exists(promptPath),"one starter Prompt");
            Capture(palette,"prompt-list.png");
            q.Text="不存在的条目";
            Check(items.Items.Count==0,"Prompt empty result");
            q.Text="截止日期";
            Check(items.Items.Count==1,"Prompt search inside text");
            var firstRow=(DockPanel)((ListBoxItem)items.Items[0]).Content;
            ((Button)firstRow.Children[0]).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(((TextBox)palette.FindName("BodyBox")).Text.Contains("负责人和截止日期"),"edit starter Prompt");
            Pump(70);Capture(palette,"prompt-edit.png");
            hit("Cancel");hit("New");
            ((TextBox)palette.FindName("TitleBox")).Text="多行测试";
            string originalPrompt="第一行\r\n保留 **Markdown** 与 < >。";
            ((TextBox)palette.FindName("BodyBox")).Text=originalPrompt;
            hit("Save");
            Check(items.Items.Count==2 && new PromptBook(promptPath).Items.First().Body==originalPrompt,"add and save Prompt via UI");
            var topLine=(DockPanel)((ListBoxItem)items.Items[0]).Content;
            ((Button)topLine.Children[2]).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(!palette.IsVisible && Clipboard.GetText()==originalPrompt,"management mode copies exact Prompt once");
            var editTarget=new TextBox {Text="前文后文",AcceptsReturn=true,CaretIndex=2};
            editTarget.Paste();
            Check(editTarget.Text=="前文"+originalPrompt+"后文","Windows paste inserts at caret with surrounding draft intact");
            uint published;
            Check(TextClipboard.PublishTracked(window,"保留当前草稿",()=>true,false,out published) && published==CopySource.GetClipboardSequenceNumber(),
                "clipboard sequence remains valid through close");
            int pastes=0;
            editTarget.Text="原有草稿";
            editTarget.CaretIndex=2;
            Func<bool> pastePrompt=()=>{pastes++;editTarget.Paste();return true;};
            Check(PromptTarget.Commit(window,originalPrompt,published,()=>false,pastePrompt)!=null && pastes==0 && Clipboard.GetText()=="保留当前草稿",
                "lost focus prevents Prompt write and paste");
            Check(PromptTarget.Commit(window,originalPrompt,published,()=>true,pastePrompt)==null && pastes==1 &&
                editTarget.Text=="原有"+originalPrompt+"草稿","Prompt commit pastes once at cursor");
            Check(PromptTarget.Commit(window,"过期",published,()=>true,pastePrompt)!=null && pastes==1 && Clipboard.GetText()==originalPrompt,
                "stale Prompt cannot overwrite newer copy");
            int focusChecks=0;
            Check(PromptTarget.Commit(window,"停止插入",CopySource.GetClipboardSequenceNumber(),()=>++focusChecks<3,pastePrompt)!=null && pastes==1,
                "loss of focus after publication cancels Prompt paste");
            System.IO.File.Delete(promptPath);
            var dataTable=new DataObject();
            const string tableHeader="| 标签 | 日期 |\r\n| --- | --- |\r\n";
            dataTable.SetText(tableHeader+"| DOC-A<br>\r\n\r\n<br>正文 | 今日。\r\n\r\n |");
            dataTable.SetText("<p>旧格式</p>",TextDataFormat.Html);
            Clipboard.SetDataObject(dataTable,true);
            Check(app.CopyObsidianMarkdown().Contains("修复 1 行") && Clipboard.GetText()==tableHeader+"| DOC-A<br>正文 | 今日。 |" &&
                !Clipboard.ContainsText(TextDataFormat.Html),"Obsidian explicit Markdown command repairs and removes HTML");
            Clipboard.SetDataObject(privateData,true);
            Check(app.CopyObsidianMarkdown().Contains("已跳过") && Clipboard.GetText()=="skip this","Obsidian command skips private content");
            Clipboard.SetFileDropList(fileSet);
            Check(app.CopyObsidianMarkdown().Contains("已跳过") && Clipboard.ContainsFileDropList(),"Obsidian command skips files");
            Clipboard.SetImage(pic.Picture());
            Check(app.CopyObsidianMarkdown().Contains("已跳过") && Clipboard.ContainsImage(),"Obsidian command skips images");
            app.Quit();
            Check(app.Recent.Items.Count==0 && app.Recent.Used==0,"exit clears history");
            return 0;
        }
    }
}
