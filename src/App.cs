using System;
using System.IO;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using Microsoft.Win32;
using Path = System.IO.Path;

[assembly: AssemblyTitle("随手复制")]
[assembly: AssemblyProduct("随手复制")]
[assembly: AssemblyVersion("1.3.6.0")]
namespace ReplyCopy {
    internal partial class App {
        internal readonly Window Window;
        internal readonly LoginStart Startup;
        readonly TextBox box;
        readonly StackPanel rows;
        string storage {get {return Options.CheckFolder(Recent.Preferences.Folder);} }
        Reply reply = new Reply { Body="" };
        string original = "";
        bool raw, loading, busy, edited, dragging, resident;
        CopySource watcher;
        T Find<T>(string name) where T:class { return (T)Window.FindName(name); }
        Button Btn(string name) { return Find<Button>(name); }
        TextBlock Label(string name) { return Find<TextBlock>(name); }
        CheckBox Check(string name) { return Find<CheckBox>(name); }
        static Brush Color(string hex) { return (Brush)new BrushConverter().ConvertFromString(hex); }
        internal App(Func<string,bool> ownerFilter=null,Options options=null,LoginStart startup=null) {
            Startup=startup??new LoginStart();
            Recent=new History(options??new Options());
            PublishText=(w,body,current)=>TextClipboard.Publish(w,body,current,Recent.Preferences.RichMarkdown);
            using (var stream = Resources.Open("Main.xaml"))
                Window = (Window)XamlReader.Load(stream);
            Window.Icon=Resources.WindowIcon();
            box = Find<TextBox>("Text");
            rows = Find<StackPanel>("Rows");
            Window.SizeChanged+=delegate { ArrangePanels(Window.ActualWidth); };
            Window.AllowDrop = true;
            Window.PreviewDragOver += (s,e) => {
                if (e.Data.GetDataPresent(DataFormats.FileDrop)) {
                    e.Effects = dragging || busy ? DragDropEffects.None : DragDropEffects.Copy; e.Handled=true;
                }
            };
            Window.PreviewDrop += (s,e) => {
                if (e.Data.GetDataPresent(DataFormats.FileDrop)) {
                    e.Handled=true;
                    if (!dragging && !busy) Try(() => Add((string[])e.Data.GetData(DataFormats.FileDrop)));
                }
            };
            Window.PreviewKeyDown += (s,e) => {
                if (busy) return;
                if (e.Key==Key.F && Keyboard.Modifiers==ModifierKeys.Control) {
                    e.Handled=true; Filter.Focus(); Filter.SelectAll(); return;
                }
                if (e.Key==Key.Escape && Filter.Text.Length>0) { Filter.Clear(); e.Handled=true; return; }
                if (Filter.IsKeyboardFocused && e.Key==Key.Enter && FileQuery!="") { e.Handled=true; OpenHistory(FileQuery); return; }
                if (Filter.IsKeyboardFocused && e.Key==Key.V && Keyboard.Modifiers==ModifierKeys.Control) return;
                if (e.Key==Key.Escape && resident) { e.Handled=true; TuckAway(); return; }
                if (e.Key==Key.V && (Keyboard.Modifiers== (ModifierKeys.Control | ModifierKeys.Shift) ||
                    (Keyboard.Modifiers==ModifierKeys.Control && (original=="" || !box.IsKeyboardFocused || raw)))) {
                    e.Handled=true; Try(()=>Paste(false));
                }
            };
            box.TextChanged += delegate {
                if (!loading && !raw) { reply.Body=box.Text; edited=true; Refresh(); }
            };
            Filter.TextChanged+=delegate {
                Find<TextBlock>("FilterHint").Visibility=Filter.Text.Length==0?Visibility.Visible:Visibility.Collapsed;
                Btn("SearchPast").Visibility=Btn("ResetFilter").Visibility=FileQuery==""?Visibility.Collapsed:Visibility.Visible;
                foreach (FrameworkElement row in rows.Children) row.Visibility=MatchesFile((Candidate)row.Tag)?Visibility.Visible:Visibility.Collapsed;
                Find<StackPanel>("Rows").BringIntoView(new Rect(0,0,1,1));
                Refresh();
            };
            Btn("ResetFilter").Click+=delegate { Filter.Clear(); Filter.Focus(); };
            Btn("SearchPast").Click+=delegate { OpenHistory(FileQuery); };
            Btn("Prompts").Click += delegate { OpenPrompts(null); };
            Btn("History").Click += delegate { OpenHistory(); };
            Btn("QuickHistory").Click += delegate { OpenHistory(); };
            Btn("Preferences").Click += delegate { Settings(); };
            Btn("Expand").Click += delegate { OpenFull(); };
            Btn("QuickFolder").Click+=delegate { OpenStorage(); };
            Btn("QuickCopy").Click += delegate { Try(()=>CopyFiles(VisibleFiles)); };
            Btn("QuickSave").Click += async delegate { await Save(false); };
            Btn("Paste").Click += delegate { Try(()=>Paste(false)); };
            Btn("Example").Click += delegate { Try(Example); };
            Btn("Clear").Click += delegate { LoadReply(""); Notice("已清空本次内容。"); };
            Btn("View").Click += delegate { raw=!raw; DisplayText(); };
            Btn("Toggle").Click += delegate {
                bool next = !VisibleFiles.All(f=>f.Chosen);
                foreach (var item in VisibleFiles) item.Chosen=next;
                DrawFiles();
            };
            Btn("Add").Click += delegate { Try(delegate {
                var dialog = new OpenFileDialog { Title="选择本地文件", Multiselect=true, CheckFileExists=true, DereferenceLinks=false };
                if (dialog.ShowDialog(Window)==true) Add(dialog.FileNames);
            }); };
            Btn("CopyText").Click += delegate { Try(delegate {
                uint version=CopySource.GetClipboardSequenceNumber();
                PublishBody(reply,()=>version==CopySource.GetClipboardSequenceNumber(),false,"可直接粘贴。",0);
            }); };
            Btn("CopyFiles").Click += delegate { Try(()=>CopyFiles(VisibleFiles)); };
            Btn("Save").Click += async delegate { await Save(false); };
            Btn("Both").Click += async delegate { await Save(true); };
            Btn("Folder").Click += delegate { OpenStorage(); };
            Check("Pin").Checked += delegate { Window.Topmost=true; };
            Check("Pin").Unchecked += delegate { Window.Topmost=false; };
            Check("Follow").Checked += delegate {
                try {
                    if (watcher==null) watcher = new CopySource(Window, ProcessCopy,ownerFilter,
                        ()=>Following && (Recent.Preferences.FilterGemini || Recent.Preferences.RichMarkdown));
                    if (FollowChanged!=null) FollowChanged();
                    Notice("自动处理已开启");
                } catch (Exception ex) { Check("Follow").IsChecked=false; Error(ex); }
            };
            Check("Follow").Unchecked += delegate { if (FollowChanged!=null) FollowChanged(); Notice("已暂停自动处理。剪贴板历史可单独暂停。"); };
            Window.Closing += (s,e) => {
                if (busy) { e.Cancel=true; Notice("正在暂存，请等待复制完成。"); }
                else if (resident) { e.Cancel=true; TuckAway(); }
                else StopWatching();
            };
            LoadReply("");
        }
        internal bool Following {
            get { return Check("Follow").IsChecked==true; }
            set { Check("Follow").IsChecked=value; }
        }
        internal bool HasOriginal { get { return original.Length!=0; } }
        internal bool Compact { get; private set; }
        internal event Action FollowChanged;
        internal void Start() {
            resident=true;
            Following=true;
            if (!Following) OpenFull();
        }
        internal void OpenStorage() { Try(delegate { Directory.CreateDirectory(storage); Reveal(storage); }); }
        internal void Quit() {
            if (busy || dragging) { Notice("请等文件操作完成再退出。"); return; }
            resident=false;
            StopWatching();
            StopHistory();
            Window.Close();
            if (Application.Current!=null) Application.Current.Shutdown();
        }
        internal void TuckAway() {
            Window.Hide();
            Window.Topmost=false;
        }
        internal void OnDropResult(DragDropEffects effect) {
            if ((effect & DragDropEffects.Copy)!=0) TuckAway();
            else Notice("拖放未完成，可以再次拖动文件。");
        }
        bool? wideLayout;
        internal void ArrangePanels(double width) {
            Btn("Example").Content=width>=535?"示例":null;
            Btn("Prompts").Content=width>=505?"Prompt":null;
            bool wide=!Compact && width>=590;
            if (wideLayout.HasValue && wideLayout.Value==wide) return;
            wideLayout=wide;
            var grid=Find<Grid>("Root");
            var files=Find<Border>("FileCard");
            grid.ColumnDefinitions[0].Width=new GridLength(1,GridUnitType.Star);
            grid.ColumnDefinitions[1].Width=new GridLength(wide?7:0);
            grid.ColumnDefinitions[2].Width=wide?new GridLength(1.22,GridUnitType.Star):new GridLength(0);
            Grid.SetRow(files,wide?3:5);Grid.SetColumn(files,wide?2:0);
            grid.RowDefinitions[3].MinHeight=Compact?0:83;
            grid.RowDefinitions[3].Height=Compact?new GridLength(0):new GridLength(1,GridUnitType.Star);
            grid.RowDefinitions[4].Height=new GridLength(wide||Compact?0:6);
            grid.RowDefinitions[5].MinHeight=wide?0:Compact?73:90;
            grid.RowDefinitions[5].Height=wide?new GridLength(0):new GridLength(1.3,GridUnitType.Star);
        }
        int resizeWidth,resizeHeight;
        bool sizingPopup;
        // WM_SIZING marks user resizing, unlike automatic layout, moving and maximizing.
        IntPtr PopupResizeMessage(IntPtr hwnd,int msg,IntPtr w,IntPtr l,ref bool handled) {
            if (msg==0x231) {
                sizingPopup=false;
                resizeWidth=(int)Math.Round(Window.ActualWidth);
                resizeHeight=(int)Math.Round(Window.ActualHeight);
            } else if (msg==0x214 && Compact) sizingPopup=true;
            else if (msg==0x232 && sizingPopup) {
                sizingPopup=false;
                if (Compact && Window.WindowState==WindowState.Normal && Window.IsVisible) {
                    try { SavePopupResize(resizeWidth,resizeHeight,(int)Math.Round(Window.ActualWidth),
                        (int)Math.Round(Window.ActualHeight),o=>o.Save()); }
                    catch(Exception) { Notice("未能记住窗口大小，请检查程序目录写入权限。",true); }
                }
            }
            return IntPtr.Zero;
        }
        internal void SavePopupResize(int oldWidth,int oldHeight,int width,int height,Action<Options> save) {
            var pref=Recent.Preferences;
            int originalWidth=pref.PopupWidth,originalHeight=pref.PopupHeight;
            if(width!=oldWidth && width>=346) pref.PopupWidth=width;
            if(height!=oldHeight && height>=202) pref.PopupHeight=height;
            if(pref.PopupWidth==originalWidth && pref.PopupHeight==originalHeight) return;
            try { save(pref); } catch { pref.PopupWidth=originalWidth; pref.PopupHeight=originalHeight; throw; }
        }
        double PopupHeight {get { return 172+Math.Min(9,Math.Max(1,reply.Files.Count))*30; }}
        internal void Layout(bool small) {
            Compact=small;
            var grid=Find<Grid>("Root");
            foreach (var name in new[]{"MainHeader","BodyCard","Actions","Footer"})
                Find<FrameworkElement>(name).Visibility=small?Visibility.Collapsed:Visibility.Visible;
            foreach (var name in new[]{"PopupHeader","QuickActions"})
                Find<FrameworkElement>(name).Visibility=small?Visibility.Visible:Visibility.Collapsed;
            grid.Margin=small?new Thickness(8,4,8,8):new Thickness(10,7,10,3);
            if (small) {
                Label("PopupHint").Text="拖出后收起";
                Label("PopupHint").ToolTip="按住文件名拖出已选文件，成功后自动收起";
            }
            Btn("Folder").Visibility=small?Visibility.Collapsed:Visibility.Visible;
            Window.Title=small?"文件暂存  ·  随手复制":"随手复制";
            Window.MinWidth=small?346:450;
            Window.MinHeight=small?202:336;
            var options=Recent.Preferences;
            Window.Width=small?(options.PopupWidth>0?options.PopupWidth:386):644;
            Window.Height=small?(options.PopupHeight>0?options.PopupHeight:PopupHeight):392;
            wideLayout=null;
            ArrangePanels(Window.Width);
            Window.ShowActivated=!small;
            Window.Topmost=small || Check("Pin").IsChecked==true;
        }
        void Position(bool small) {
            var screen=System.Windows.Forms.Screen.FromPoint(System.Windows.Forms.Cursor.Position);
            var area=screen.WorkingArea;
            var source=PresentationSource.FromVisual(Window);
            Matrix toDip=source==null ? Matrix.Identity : source.CompositionTarget.TransformFromDevice;
            Point start=toDip.Transform(new Point(area.Left,area.Top));
            Point end=toDip.Transform(new Point(area.Right,area.Bottom));
            Window.Width=Math.Min(Window.Width,Math.Max(Window.MinWidth,end.X-start.X-20));
            Window.Height=Math.Min(Window.Height,Math.Max(Window.MinHeight,end.Y-start.Y-16));
            Window.WindowStartupLocation=WindowStartupLocation.Manual;
            Window.Left=Math.Max(start.X,small ? end.X-Window.Width-18 : (start.X+end.X-Window.Width)/2);
            Window.Top=Math.Max(start.Y,small ? end.Y-Window.Height-16 : (start.Y+end.Y-Window.Height)/2);
        }
        internal void OpenFull(bool showOriginal=false) {
            if (dragging || busy) return;
            bool reposition=!Window.IsVisible || Compact;
            if (Window.WindowState==WindowState.Minimized) Window.WindowState=WindowState.Normal;
            if (reposition) { Layout(false); Position(false); }
            if (showOriginal!=raw) { raw=showOriginal && HasOriginal; DisplayText(); }
            Window.Show();
            Window.Activate();
        }
        [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr hwnd);
        [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool ShowWindow(IntPtr hwnd,int command);
        internal void OpenPopup(bool copied) {
            if (Window.WindowState!=WindowState.Normal) Window.WindowState=WindowState.Normal;
            Layout(true);
            Label("PopupTitle").Text=copied?"正文已复制":"文件已就绪";
            Position(true);
            Window.Show();
            IntPtr handle=new System.Windows.Interop.WindowInteropHelper(Window).Handle;
            if (handle!=IntPtr.Zero && !IsWindowVisible(handle)) ShowWindow(handle,4);
        }
        internal void StopWatching() { if (watcher!=null) watcher.Dispose(); watcher=null; }
        internal void ProcessCopy(uint sequence,string origin,bool codex) {
            try {
                if (watcher==null || (!Following && Recent.Preferences.Paused) || Capture.IsPrivate(origin) ||
                    sequence!=CopySource.GetClipboardSequenceNumber()) return;
                if (codex && Following && !Capture.HasFiles && Clipboard.ContainsText() && watcher.IsCurrent(sequence) && !busy && !dragging)
                    Paste(true,sequence,origin);
                else if (!codex && Following && !Capture.HasFiles && !Capture.HasImage &&
                    (Recent.Preferences.FilterGemini || Recent.Preferences.RichMarkdown) && watcher.FromGemini(origin,sequence)) {
                    ProcessGemini(sequence,true);
                } else if (!Recent.Preferences.Paused) Capture.StoreOther(Recent,origin,sequence);
            } catch (System.Runtime.InteropServices.ExternalException) { throw; }
            catch (Exception ex) { Error(ex); }
        }
        internal string CopyObsidianMarkdown() {
            try {
                uint sequence=CopySource.GetClipboardSequenceNumber();
                if (Capture.IsPrivate(CopySource.Owner) || Capture.HasFiles || Capture.HasImage)
                    return "已跳过受保护内容、文件或图片。";
                string rawText=Capture.ReadText();
                if (String.IsNullOrWhiteSpace(rawText)) return "请先复制 Markdown 文本。";
                if (rawText.Length>Gemini.MaxLength) return "超过 18 万字，已保留原剪贴板。";
                int count;
                string repaired=ObsidianMarkdown.Repair(rawText,out count);
                if (!TextClipboard.Publish(Window,repaired,()=>sequence==CopySource.GetClipboardSequenceNumber()))
                    return "剪贴板已更新，未覆盖新内容。";
                return count>0?"已修复 "+count+" 行表格，复制为纯 Markdown。":"已复制纯 Markdown，可直接粘贴。";
            } catch (Exception) {return "未能复制 Markdown，请稍后重试。";}
        }
        internal string CleanOnce() {
            try {
                uint sequence=CopySource.GetClipboardSequenceNumber();
                if (Capture.IsPrivate(CopySource.Owner) || Capture.HasFiles || Capture.HasImage)
                    return "已跳过受保护内容、文件或图片。";
                return ProcessGemini(sequence,false);
            } catch (Exception) { return "剪贴板暂时不可用，请再试一次。"; }
        }
        string ProcessGemini(uint sequence,bool auto) {
            string input=Capture.ReadText();
            if (String.IsNullOrWhiteSpace(input)) return "请先复制带有开头代码块的回答。";
            var prefs=Recent.Preferences;
            bool preserve;
            string body=Gemini.Clean(input,out preserve);
            if (auto && !prefs.FilterGemini && body!=input) { body=input; preserve=true; }
            bool changed=body!=input;
            if (!auto && !changed) return input.Length>Gemini.MaxLength?"超过 18 万字，已保留原文。":"没有可移除的开头代码块，已保留原文。";
            bool enrich=auto && !changed && !preserve && prefs.RichMarkdown && !Capture.HasHtml && MarkdownBody.LooksLikeMarkdown(body);
            Func<bool> current=()=>sequence==CopySource.GetClipboardSequenceNumber() &&
                (!auto || (Following && watcher!=null && Recent.Preferences==prefs));
            if (!current()) return "剪贴板已更新，跳过旧内容。";
            if (!prefs.Paused) Recent.AddText(body,auto?"Gemini":"手动清理",null,!preserve);
            if (!changed && !enrich) return null;
            if (!PublishText(Window,body,current)) return "剪贴板已更新，跳过旧内容。";
            return "已去掉开头代码块，可以直接粘贴正文。";
        }
        void Notice(string message, bool error=false, bool quietInPopup=false) {
            var status=Label("Status");
            if (Compact) {
                var footer=Find<DockPanel>("Footer");
                bool show=error || !quietInPopup;
                if (show && footer.Visibility!=Visibility.Visible && Window.IsVisible && Window.WindowState==WindowState.Normal &&
                    (Recent.Preferences.PopupHeight==0 || Window.Height<Window.MinHeight+22)) {
                    // Keep the action buttons and all visible files available when a warning appears.
                    var screen=System.Windows.Forms.Screen.FromHandle(new System.Windows.Interop.WindowInteropHelper(Window).Handle);
                    var source=PresentationSource.FromVisual(Window);
                    if (source!=null) {
                        double top=source.CompositionTarget.TransformFromDevice.Transform(new Point(0,screen.WorkingArea.Top)).Y;
                        double extra=Math.Max(0,Math.Min(Math.Min(22,PopupHeight+22-Window.Height),Window.Top-top));
                        Window.Top-=extra;
                        Window.Height+=extra;
                    }
                }
                footer.Visibility=show?Visibility.Visible:Visibility.Collapsed;
                Btn("Folder").Visibility=Visibility.Collapsed;
            }
            status.Text=message;
            status.ToolTip=message;
            status.Foreground=Color(error ? "#A14722" : "#46636C");
        }
        void Error(Exception ex) {
            Notice(ex is System.Runtime.InteropServices.ExternalException ? "剪贴板暂时被占用，请重试。" : ex.Message,true);
        }
        void Try(Action f) { try { f(); } catch (Exception ex) { Error(ex); } }
        void CopyFiles(IEnumerable<Candidate> files) {
            string[] paths=Batch.Check(files);
            var list=new StringCollection();
            list.AddRange(paths);
            Clipboard.SetFileDropList(list);
            if (Compact) Label("PopupTitle").Text="已复制 "+paths.Length+" 个文件";
            Notice("已复制 " + paths.Length + " 个文件，可在支持文件的窗口按 Ctrl + V。",false,true);
        }
        void Paste(bool auto,uint expected=0,string origin="Codex") {
            if (busy || dragging) return;
            if (!Clipboard.ContainsText()) { if (!auto) Notice("请先复制一条含有文字或本地路径的回复。",true); return; }
            uint sequence=auto ? expected : CopySource.GetClipboardSequenceNumber();
            if (sequence!=CopySource.GetClipboardSequenceNumber()) return;
            string input=Clipboard.GetText();
            string html=null;
            try {
                if (Clipboard.ContainsText(TextDataFormat.Html)) html=Clipboard.GetText(TextDataFormat.Html);
            } catch (System.Runtime.InteropServices.ExternalException) { }
            if (String.IsNullOrWhiteSpace(input)) { if (!auto) Notice("剪贴板中没有可用正文。",true); return; }
            AcceptCopy(input,html,auto,()=>sequence==CopySource.GetClipboardSequenceNumber() &&
                (!auto || (Following && watcher!=null && watcher.IsCurrent(sequence))),origin);
        }
        internal void AcceptCopy(string input,string html,bool auto,Func<bool> current,string origin="Codex") {
            if (!current()) return;
            Reply parsed=Reply.Parse(input,Recent.Preferences.RichMarkdown);
            int recovered=0;
            if (!String.IsNullOrEmpty(html)) {
                try { recovered=parsed.RecoverLinks(input,html); }
                catch (System.Text.RegularExpressions.RegexMatchTimeoutException) { }
            }
            bool changed=parsed.HasPaths || recovered>0;
            if (!current()) return;
            if (auto && !Recent.Preferences.Paused) {
                try { Recent.AddText(changed ? parsed.Body : input,origin,parsed.Files,true); }
                catch (Exception ex) { Error(ex); }
            }
            if (auto && !changed) {
                if (Compact && Window.IsVisible) TuckAway();
                if (Recent.Preferences.RichMarkdown && String.IsNullOrEmpty(html) && !Capture.HasImage &&
                    MarkdownBody.LooksLikeMarkdown(input)) PublishText(Window,input,current);
                return;
            }
            // File availability and text publication are independent. Never let a clipboard
            // failure (including a successful write followed by an error) suppress the popup.
            bool protectDraft=auto && edited && Window.IsVisible && !Compact;
            if (!protectDraft) {
                DisplayReply(input,parsed);
                if (auto && reply.Files.Count>0) OpenPopup(false);
                else if (auto && Compact && Window.IsVisible) TuckAway();
            }
            string hint=recovered>0 ? "从富文本补回 "+recovered+" 个文件，请核对后勾选。" :
                parsed.Ignored>0 ? "有 "+parsed.Ignored+" 处文件不可用，已保留名称。" :
                parsed.Files.Count==0 ? "没有识别到可拖出的文件。" : parsed.Files.Any(f=>f.Alias.Length>0) ? "左侧为对话名称，右侧为原文件名。" : "保留原文件名，已去掉目录。";
            if (!String.IsNullOrWhiteSpace(parsed.Body))
                PublishBody(parsed, current, protectDraft, hint, 0, recovered==0 && parsed.Ignored==0);
            else Notice(hint,false,recovered==0 && parsed.Ignored==0);
        }
        internal Func<Window,string,Func<bool>,bool> PublishText;
        void PublishBody(Reply parsed,Func<bool> current,bool protectDraft,string hint,int attempt,bool quietInPopup=false) {
            if (!protectDraft && reply!=parsed) return;
            bool copied=false;
            try {
                copied=PublishText(Window,parsed.Body,current);
            } catch (System.Runtime.InteropServices.ExternalException) {
                if (attempt<5 && current()) {
                    Notice("剪贴板暂时被占用，正在重试。");
                    var timer=new System.Windows.Threading.DispatcherTimer {
                        Interval=TimeSpan.FromMilliseconds(40*(attempt+1))
                    };
                    timer.Tick+=delegate {
                        timer.Stop();
                        Try(()=>PublishBody(parsed,current,protectDraft,hint,attempt+1,quietInPopup));
                    };
                    timer.Start();
                    return;
                }
            }
            if (!protectDraft && reply!=parsed) return;
            Label("PopupTitle").Text=copied?"正文已复制":"文件已就绪";
            if (!copied) Notice("未更新剪贴板。可直接拖出文件，或点「正文」再复制。",true);
            else if (protectDraft) Notice("新正文已复制，当前编辑稿仍保留。收起窗口后可继续跟随。");
            else Notice((Compact?"":"正文已复制。")+hint,false,quietInPopup);
        }
        internal void Example() {
            string dir=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"示例");
            string[] names = { "会前提要.md","进度表.csv","讨论清单.txt" };
            string[] urls=names.Select(n=>Path.Combine(dir,n).Replace('\\','/')).ToArray();
            LoadReply("**明天的例会材料已整理好。**\r\n\r\n请先看[进度表]("+urls[1]+")，标出需要协调的事项。会上留十分钟讨论下周分工。\r\n\r\n[会前提要]("+urls[0]+")\r\n[进度表]("+urls[1]+")\r\n[讨论清单]("+urls[2]+")");
            Notice(reply.Files.Count==3 ? "示例已载入，可直接拖出勾选的文件。" : "示例文件不完整，请把软件和「示例」文件夹放在一起。");
        }
        internal void LoadReply(string input) { DisplayReply(input,Reply.Parse(input,Recent.Preferences.RichMarkdown)); }
        void DisplayReply(string input,Reply parsed) {
            Filter.Clear();
            reply=parsed;
            original=input;
            edited=false; raw=false;
            DisplayText();
            DrawFiles();
        }
        void DisplayText() {
            loading=true;
            try {
                box.IsUndoEnabled=false;
                box.Text=raw ? original : reply.Body;
                box.IsReadOnly=raw;
                box.IsUndoEnabled=!raw;
                box.ScrollToHome();
                Label("Heading").Text=raw?"原文":"正文";
                Btn("View").Content=raw?"返回正文":"查看原文";
            } finally { loading=false; }
            Refresh();
        }
        void Add(IEnumerable<string> files) {
            Filter.Clear();
            int before=reply.Files.Count;
            foreach (string file in files) reply.AddFile(file,true);
            DrawFiles();
            int added=reply.Files.Count-before;
            Notice("已添加 "+added+" 个文件。相同路径、文件夹和受限文件会跳过。");
        }

        TextBox Filter { get {return Find<TextBox>("Filter");} }
        string FileQuery {get {return Filter.Text.Trim();}}
        bool MatchesFile(Candidate f) {
            string term=FileQuery;
            return term.Length==0 || f.Alias.IndexOf(term,StringComparison.OrdinalIgnoreCase)>=0 || f.Path.IndexOf(term,StringComparison.OrdinalIgnoreCase)>=0;
        }
        internal IEnumerable<Candidate> VisibleFiles {get {return reply.Files.Where(MatchesFile);}}
        void Refresh() {
            int count=VisibleFiles.Count(f=>f.Chosen);
            bool hasText=!String.IsNullOrWhiteSpace(reply.Body);
            int all=VisibleFiles.Count();
            Label("FileInfo").Text=FileQuery!="" ? "选 "+count+" / "+all : all==0 ? "" : "已选 "+count+" / "+all;
            Label("NoFiles").Text=FileQuery!=""?"没有匹配的文件，可按 Enter 搜索历史":"拖入文件，或点右上角的 ＋";
            Btn("Clear").IsEnabled=original.Length>0 || hasText || reply.Files.Count>0;
            Btn("Toggle").Visibility=all==0 ? Visibility.Collapsed:Visibility.Visible;
            Btn("Toggle").Content=count==all ? "取消全选":"全选";
            Label("NoFiles").Visibility=all==0 ? Visibility.Visible:Visibility.Collapsed;
            Find<StackPanel>("Empty").Visibility=original.Length==0 && box.Text.Length==0 ? Visibility.Visible:Visibility.Collapsed;
            Label("BodyInfo").Text=raw ? "只读" : hasText ? reply.Body.Length+" 字符" : original.Length>0 ? "未提取到正文":"";
            Btn("View").Visibility=original=="" ? Visibility.Collapsed:Visibility.Visible;
            Btn("CopyText").IsEnabled=hasText;
            Btn("QuickCopy").IsEnabled=Btn("QuickSave").IsEnabled=Btn("CopyFiles").IsEnabled=Btn("Save").IsEnabled=count>0;
            Btn("QuickCopy").Content=count>0 ? "复制文件 ("+count+")":"复制文件";
            Btn("Both").IsEnabled=hasText && count>0;
            Btn("CopyFiles").Content=count>0 ? "复制文件 ("+count+")":"复制文件";
        }
        static Border FileBadge(string ext) {
            string fg="#395C71",bg="#EDF2F7";
            switch(ext) {
                case "XLS":case "XLSX":case "CSV":case "TSV":fg="#117045";bg="#DEF4E8";break;
                case "PDF":fg="#B03131";bg="#FDEAE8";break;
                case "DOC":case "DOCX":case "MD":fg="#245EAE";bg="#E8F0FF";break;
                case "PPT":case "PPTX":case "ZIP":fg="#9B4B14";bg="#FDEADB";break;
                case "PNG":case "JPG":case "JPEG":case "WEBP":case "GIF":fg="#7143A4";bg="#F2E8FF";break;
            }
            var mark=Line(ext.Length>5 || ext.Length==0?"FILE":ext,fg,11,true);
            mark.HorizontalAlignment=HorizontalAlignment.Center;
            return new Border { Background=Color(bg), Width=34, Height=20, CornerRadius=new CornerRadius(4),Child=mark };
        }
        void DrawFiles() {
            rows.Children.Clear();
            foreach (Candidate file in reply.Files) {
                var row=new DockPanel { Background=Brushes.Transparent,Margin=new Thickness(0,0,1,0), ToolTip=file.Path,Tag=file,Visibility=MatchesFile(file)?Visibility.Visible:Visibility.Collapsed };
                var tick=new CheckBox { Style=(Style)Window.Resources["FileTick"],VerticalAlignment=VerticalAlignment.Center, IsChecked=file.Chosen, VerticalContentAlignment=VerticalAlignment.Center };
                System.Windows.Automation.AutomationProperties.SetName(tick, "选择 "+file.Name);
                tick.Click+=delegate { file.Chosen=tick.IsChecked==true; Refresh(); };
                row.Children.Add(tick);
                string ext=Path.GetExtension(file.Name).TrimStart('.').ToUpperInvariant();
                row.MouseEnter+=delegate { row.Background=Color("#F0F6F6"); };
                row.MouseLeave+=delegate { row.Background=Brushes.Transparent; };
                var badge=FileBadge(ext);
                badge.IsHitTestVisible=false;

                var label=FileCaption(file,true);
                row.ToolTip=(file.Alias.Length==0 ? "" : "对话名称  "+file.Alias+Environment.NewLine)+"原文件名  "+file.Name+Environment.NewLine+file.Path;
                var area=new DockPanel { Height=30, Background=Brushes.Transparent, Cursor=Cursors.Hand };
                area.Children.Add(badge);
                var menu=new ContextMenu();
                var copyOne=new MenuItem { Header="仅复制这个文件" };
                copyOne.Click+=delegate { Try(()=>CopyFiles(new[]{new Candidate { Path=file.Path, Chosen=true }})); };
                var chooseOne=new MenuItem { Header="只勾选这个文件" };
                chooseOne.Click+=delegate { foreach (var candidate in reply.Files) candidate.Chosen=candidate==file; DrawFiles(); };
                menu.Items.Add(copyOne); menu.Items.Add(chooseOne);
                row.ContextMenu=menu;
                var grip=new System.Windows.Controls.Primitives.UniformGrid { Rows=3,Columns=2,Width=8,Height=12,
                    VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(5,0,5,0), ToolTip="按住拖出已勾选文件" };
                for (int i=0;i<6;i++) grip.Children.Add(new System.Windows.Shapes.Ellipse {Width=2,Height=2,Fill=Color("#789096")});
                DockPanel.SetDock(grip,Dock.Right);
                area.Children.Add(grip); area.Children.Add(label); row.Children.Add(area);
                Point? origin=null;
                area.MouseLeftButtonDown+=(s,e)=>{ origin=e.GetPosition(area); area.CaptureMouse(); };
                area.MouseLeftButtonUp+=delegate {
                    area.ReleaseMouseCapture();
                    if (!origin.HasValue) return;
                    origin=null; file.Chosen=!file.Chosen; tick.IsChecked=file.Chosen; Refresh();
                };
                area.MouseMove+=(s,e)=>{
                    if (!origin.HasValue || e.LeftButton!=MouseButtonState.Pressed || dragging) return;
                    var delta=e.GetPosition(area)-origin.Value;
                    if (Math.Abs(delta.X)<SystemParameters.MinimumHorizontalDragDistance && Math.Abs(delta.Y)<SystemParameters.MinimumVerticalDragDistance) return;
                    origin=null; area.ReleaseMouseCapture();
                    if (!file.Chosen) { Notice("请先勾选这个文件，再从文件名拖出。"); return; }
                    Try(delegate {
                        string[] paths=Batch.Check(VisibleFiles);
                        dragging=true;
                        try {
                            OnDropResult(DragDrop.DoDragDrop(area,new DataObject(DataFormats.FileDrop,paths),DragDropEffects.Copy));
                        } finally { dragging=false; }
                    });
                };
                rows.Children.Add(row);
            }
            Refresh();
        }
        static void Reveal(string directory) {
            string explorer=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),"explorer.exe");
            Process.Start(new ProcessStartInfo(explorer, "\"" + directory + "\"") { UseShellExecute=false });
        }
        async Task Save(bool withBody) {
            if (busy) return;
            var grid=Find<Grid>("Root");
            try {
                string root=storage;
                string[] selected=Batch.Check(VisibleFiles);
                string text=reply.Body;
                if (withBody && String.IsNullOrWhiteSpace(text)) return;
                uint before=CopySource.GetClipboardSequenceNumber();
                busy=true; grid.IsEnabled=false;
                Notice("正在暂存 "+selected.Length+" 个文件…");
                string folder=await Task.Run(()=>Batch.Save(root,selected));
                string info="已暂存 "+selected.Length+" 个文件。";
                bool skipped=false;
                if (withBody) {
                    if (CopySource.GetClipboardSequenceNumber()!=before) {
                        skipped=true; info+="剪贴板已有新内容，请另点「复制正文」。";
                    } else {
                        try {
                            if (TextClipboard.Publish(Window,text,()=>CopySource.GetClipboardSequenceNumber()==before,Recent.Preferences.RichMarkdown)) info+="正文已复制，可直接粘贴。";
                            else { skipped=true; info+="剪贴板已有新内容。"; }
                        }
                        catch { skipped=true; info+="剪贴板被占用，请另点「复制正文」。"; }
                    }
                }
                try { Reveal(folder); } catch { info+=" 打开目录失败，请点「暂存目录」。"; skipped=true; }
                Notice(info, skipped);
            } catch (Exception ex) { Error(ex); }
            finally { busy=false; grid.IsEnabled=true; }
        }
        [STAThread] public static void Main() {
            try {
                Tray.Run();
            } catch (Exception ex) {
                MessageBox.Show(ex.GetBaseException().Message,"随手复制",MessageBoxButton.OK,MessageBoxImage.Warning);
            }
        }
    }
}
