using System;
using System.IO;
using System.Linq;
using System.Text;

using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;

namespace ReplyCopy {
    internal partial class App {
        internal readonly History Recent;
        internal Window HistoryWindow;
        bool dismiss, rebuilding;
        int tab;
        HwndSource hotTarget;
        bool hotkey, lastkey, quick;
        int lastIndex;
        long lastTime;
        internal string HistoryKey {get{return hotkey?"Ctrl + Alt + H":"快捷键不可用";}}
        internal string LatestKey {get{return lastkey?"Ctrl + Alt + J":"快捷键不可用";}}
        const int KeyId=0x4267;
        [DllImport("user32.dll",SetLastError=true)] static extern bool RegisterHotKey(IntPtr hwnd,int id,uint modifiers,uint key);
        [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr hwnd,int id);
        internal void RegisterHistoryKey() {
            hotTarget=HwndSource.FromHwnd(new WindowInteropHelper(Window).EnsureHandle());
            hotkey=RegisterHotKey(hotTarget.Handle,KeyId,0x4003,0x48);
            if (!hotkey) Console.WriteLine("History hotkey unavailable: "+Marshal.GetLastWin32Error());
            lastkey=RegisterHotKey(hotTarget.Handle,KeyId+1,0x4003,0x4A);
            if (!lastkey) Console.WriteLine("Latest hotkey unavailable: "+Marshal.GetLastWin32Error());
            promptKey=RegisterHotKey(hotTarget.Handle,KeyId+2,0x4003,0x50)?1:
                RegisterHotKey(hotTarget.Handle,KeyId+2,0x4007,0x50)?2:0;
            Btn("Prompts").ToolTip="常用 Prompt    "+PromptKey;
            hotTarget.AddHook(HotMessage);
            hotTarget.AddHook(PopupResizeMessage);
            Btn("QuickHistory").ToolTip=HistoryKey+"  历史    "+LatestKey+"  上次复制";
            Btn("History").ToolTip=hotkey?"Ctrl + Alt + H":"快捷键被占用，可从托盘打开";
        }
        IntPtr HotMessage(IntPtr hwnd,int msg,IntPtr w,IntPtr l,ref bool handled) {
            if (msg==0x312 && w.ToInt32()==KeyId+2) {
                handled=true;
                var target=PromptTarget.Current();
                Window.Dispatcher.BeginInvoke(new Action(()=>TogglePrompts(target)));
                return IntPtr.Zero;
            }
            if (msg==0x312 && (w.ToInt32()==KeyId || w.ToInt32()==KeyId+1)) {
                handled=true;
                Window.Dispatcher.BeginInvoke(new Action(delegate {
                    if (w.ToInt32()==KeyId+1) OpenLatest();
                    else if (HistoryWindow!=null && HistoryWindow.IsActive && !quick) HideHistory(); else OpenHistory();
                }));
            }
            return IntPtr.Zero;
        }
        internal void StopHistory() {
            if (hotTarget!=null && !hotTarget.IsDisposed) {
                if(promptKey!=0) UnregisterHotKey(hotTarget.Handle,KeyId+2);
                hotTarget.RemoveHook(PopupResizeMessage);
                hotTarget.RemoveHook(HotMessage); if(hotkey) UnregisterHotKey(hotTarget.Handle,KeyId);
                if(lastkey) UnregisterHotKey(hotTarget.Handle,KeyId+1);
            }
            hotTarget=null;
            promptKey=0;
            ClosePrompts();
            lastkey=hotkey=false; dismiss=true;
            Recent.Changed-=Rebuild;
            if (HistoryWindow!=null) { HideHistory(); HistoryWindow.Close(); HistoryWindow=null; }
            Recent.Clear();
        }
        internal static TextBlock Line(string value,string ink,double size,bool bold=false) {
            return new TextBlock{Text=value,Foreground=Color(ink),FontSize=size,TextTrimming=TextTrimming.CharacterEllipsis,
                FontWeight=bold?FontWeights.SemiBold:FontWeights.Normal,VerticalAlignment=VerticalAlignment.Center};
        }
        internal static StackPanel FileCaption(Candidate file,bool drag) {
            var block=new StackPanel {Margin=new Thickness(drag?6:0,0,0,0),Background=Brushes.Transparent,
                Cursor=drag?Cursors.Hand:Cursors.Arrow, VerticalAlignment=VerticalAlignment.Center,ToolTip=file.Path};
            if (String.IsNullOrWhiteSpace(file.Alias) || file.Alias==file.Name) block.Children.Add(Line(file.Name,"#183942",13));
            else {
                var pair=new Grid();
                pair.ColumnDefinitions.Add(new ColumnDefinition {Width=new GridLength(.86,GridUnitType.Star)});
                pair.ColumnDefinitions.Add(new ColumnDefinition {Width=GridLength.Auto});
                pair.ColumnDefinitions.Add(new ColumnDefinition {Width=new GridLength(1.15,GridUnitType.Star)});
                var alias=Line(file.Alias,"#066658",13,true);
                var separator=Line(" → ","#637980",13);
                var real=Line(file.Name,"#183942",13);
                alias.ToolTip=real.ToolTip=block.ToolTip="对话名称  "+file.Alias+Environment.NewLine+"原文件名  "+file.Name+Environment.NewLine+file.Path;
                Grid.SetColumn(separator,1);Grid.SetColumn(real,2);
                pair.Children.Add(alias);pair.Children.Add(separator);pair.Children.Add(real);
                block.Children.Add(pair);
            }
            ToolTipService.SetInitialShowDelay(block,250);
            return block;
        }
        T H<T>(string name) where T:class { return (T)HistoryWindow.FindName(name); }
        Button HB(string name) {return H<Button>(name);}
        TextBlock HT(string name) {return H<TextBlock>(name);}
        ListBox Entries { get {return H<ListBox>("Entries");} }
        Clip Active {get {var row=Entries.SelectedItem as ListBoxItem;return row==null ? null : row.Tag as Clip;}}
        void Tip(string message,bool warning=false) {
            HT("Stats").Visibility=warning||quick?Visibility.Collapsed:Visibility.Visible;
            HT("Tip").Text=message; HT("Tip").ToolTip=message;
            HT("Tip").Foreground=Color(warning?"#A14722":"#526B73");
        }
        void HideHistory() {
            if (HistoryWindow==null) return;
            HistoryWindow.Hide();
            H<TextBox>("Query").Clear();
            Entries.Items.Clear();
            Preview();
        }
        internal void OpenHistory(string search="") {
            if (dismiss || dragging) return;
            if (settings!=null) {settings.Activate();return;}
            Try(delegate {
                EnsureHistory();
                lastTime=0;
                if (Compact && Window.IsVisible) TuckAway();
                ConfigureHistory(false);
                tab=0;
                H<TextBox>("Query").Text=search;
                HistoryWindow.WindowState=WindowState.Normal;
                HistoryWindow.MaxHeight=Math.Max(318,SystemParameters.WorkArea.Height-8);
                HistoryWindow.Show();
                Rebuild();
                if (Entries.Items.Count>0) Entries.SelectedIndex=0;
                HistoryWindow.Activate();
                H<TextBox>("Query").Focus();
                H<TextBox>("Query").SelectAll();
            });
        }
        internal void EnsureHistory() {
            if (HistoryWindow!=null) return;
            using (var stream=Resources.Open("History.xaml"))
                HistoryWindow=(Window)XamlReader.Load(stream);
            HistoryWindow.Icon=Window.Icon;
            HistoryWindow.Resources.MergedDictionaries.Add(Window.Resources);
            HistoryWindow.Closing+=(s,e)=>{if (!dismiss) {e.Cancel=true;HideHistory();}};
            HistoryWindow.PreviewKeyDown+=(s,e)=>{
                if (e.Key==Key.Escape) {e.Handled=true;HideHistory();}
                else if (quick && e.Key==Key.F && Keyboard.Modifiers==ModifierKeys.Control) {e.Handled=true; OpenHistory();}
                else if (e.Key==Key.Enter && !(Keyboard.FocusedElement is Button)) {e.Handled=true;UseActive();}
                else if (e.Key==Key.F && Keyboard.Modifiers==ModifierKeys.Control) {H<TextBox>("Query").Focus(); H<TextBox>("Query").SelectAll();e.Handled=true;}
                else if (e.Key==Key.Delete && Entries.IsKeyboardFocusWithin && Active!=null) { Recent.Remove(Active);e.Handled=true; }
                else if ((e.Key==Key.Up || e.Key==Key.Down) && H<TextBox>("Query").IsKeyboardFocused && Entries.Items.Count>0) {
                    Entries.SelectedIndex=Math.Max(0,Math.Min(Entries.Items.Count-1,Entries.SelectedIndex+(e.Key==Key.Up?-1:1)));
                    Entries.ScrollIntoView(Entries.SelectedItem);
                    e.Handled=true;
                }
            };
            for(int i=0;i<4;i++) {
                int chosen=i;
                HB("Tab"+i).Click+=delegate {tab=chosen; Rebuild();};
            }
            H<TextBox>("Query").TextChanged+=delegate {if(HistoryWindow.IsVisible) Rebuild();};
            HB("ResetQuery").Click+=delegate {H<TextBox>("Query").Clear();H<TextBox>("Query").Focus();};
            Entries.SelectionChanged+=delegate {if (!rebuilding) Preview();};
            HB("ShowAll").Click+=delegate { OpenHistory(); };
            HB("Older").Click+=delegate { OpenLatest(true); };
            HB("Use").Click+=delegate {UseActive();};
            HB("OpenFiles").Click+=delegate {RecallFiles();};
            HB("Pause").Click+=delegate {ToggleRecording();};
            HB("Config").Click+=delegate {Settings();};
            HB("Forget").Click+=delegate {if(Active!=null) Recent.Remove(Active);};
            HB("ForgetAll").Click+=delegate {
                if (Recent.Items.Count>0 && MessageBox.Show(HistoryWindow,"清空本次运行保存的全部历史？原文件和系统剪贴板会保留。","清空历史",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)==MessageBoxResult.Yes)
                    Recent.Clear();
            };
            Recent.Changed+=Rebuild;
        }
        void Rebuild() {
            if (HistoryWindow==null || !HistoryWindow.IsVisible || rebuilding) return;
            rebuilding=true;
            try {
                string search=H<TextBox>("Query").Text.Trim();
                HT("Placeholder").Visibility=search.Length==0?Visibility.Visible:Visibility.Collapsed;
                HB("ResetQuery").Visibility=search.Length>0?Visibility.Visible:Visibility.Collapsed;
                Clip prior=Active;
                var prefs=Recent.Preferences;
                HT("Stats").Text=String.Format("{0}/{1} 条  ·  {2:0.#}/{3} MB",Recent.Items.Count,prefs.Count,Recent.Used/1048576.0,prefs.MB);
                HB("Pause").Tag=prefs.Paused?"\uE768":"\uE769";
                HB("Pause").ToolTip=prefs.Paused?"恢复记录":"暂停记录";
                System.Windows.Automation.AutomationProperties.SetName(HB("Pause"),(string)HB("Pause").ToolTip);
                HB("ForgetAll").IsEnabled=Recent.Items.Count>0;
                for(int i=0;i<4;i++) {
                    var btn=HB("Tab"+i);
                    btn.Background=tab==i?Brushes.White:Brushes.Transparent;
                    btn.Foreground=Color(tab==i?"#00695E":"#415861");
                    btn.FontWeight=tab==i?FontWeights.SemiBold:FontWeights.Normal;
                }
                Entries.Items.Clear();
                int selected=0;
                foreach (Clip clip in Recent.Items.Where(c=>c.Matches(tab,search))) {
                    var c=clip;
                    var line=new DockPanel {Height=37,LastChildFill=true};
                    var badge=new Border{CornerRadius=new CornerRadius(7),Background=Color(c.IsPicture?"#EDF0F5":c.Files.Length==0?"#EDF1FA":"#DBEFE7"),Width=30,Height=30, Margin=new Thickness(0,0,7,0)};
                    if (c.IsPicture) {
                        badge.Background=new ImageBrush(c.Picture(92)) {Stretch=Stretch.UniformToFill};
                        badge.BorderBrush=Color("#1A000000");badge.BorderThickness=new Thickness(1);
                    }
                    else {
                        var mark=Line(c.Files.Length>0?"\uE8B7":"\uE8A5",c.Files.Length>0?"#006557":"#395984",16);
                        mark.FontFamily=(FontFamily)Window.Resources["Icons"];
                        mark.HorizontalAlignment=HorizontalAlignment.Center;
                        badge.Child=mark;
                    }
                    line.Children.Add(badge);
                    var column=new StackPanel {VerticalAlignment=VerticalAlignment.Center};
                    column.Children.Add(Line(c.Caption,"#183238",13,true));
                    var meta=new DockPanel {Margin=new Thickness(0,1,0,0)};
                    var stamp=Line(c.When.ToString(c.When.Date==DateTime.Today?"HH:mm":"MM/dd HH:mm"),"#536A75",12);
                    DockPanel.SetDock(stamp,Dock.Right); meta.Children.Add(stamp);
                    meta.Children.Add(Line(c.Source+(c.Files.Length==0?"":"  ·  "+c.Files.Length+" 个文件"),"#536A75",12));
                    column.Children.Add(meta); line.Children.Add(column);
                    var row=new ListBoxItem {Content=line,Tag=c};
                    row.MouseDoubleClick+=(s,e)=>{if(e.ChangedButton==MouseButton.Left){e.Handled=true;UseActive();}};
                    System.Windows.Automation.AutomationProperties.SetName(row,c.Kind+" "+c.Caption);
                    if (c==prior) selected=Entries.Items.Count;
                    Entries.Items.Add(row);
                }
                HT("NoResults").Visibility=Entries.Items.Count==0?Visibility.Visible:Visibility.Collapsed;
                HT("NoResults").Text=Recent.Items.Count>0?"没有匹配的记录":prefs.Paused?"已暂停记录":"复制文字、截图或文件后，\n这里会显示最近的记录。";
                if (Entries.Items.Count>0) Entries.SelectedIndex=selected;
                HT("Keys").Text=quick?"Enter 复制    Esc 收起":(hotkey?"Ctrl + Alt + H 历史    ":"")+(lastkey?"Ctrl + Alt + J 上次复制    ":"")+"Enter 复制";
                HT("LatestTitle").Text=lastIndex==0?"上次复制":"最近第 "+(lastIndex+1)+" 条";
                HB("Older").IsEnabled=Entries.Items.Count>1;
                Tip(quick?"内存记录":prefs.Paused?"已暂停记录":"退出即清空");
            } finally { rebuilding=false; }
            Preview();
        }
        void Preview() {
            var c=Active;
            var files=H<StackPanel>("SavedFiles");
            var read=H<TextBox>("Read");
            var photo=H<Image>("Photo");
            files.Children.Clear(); read.Clear(); photo.Source=null;
            H<Grid>("Detail").Visibility=c==null?Visibility.Collapsed:Visibility.Visible;
            H<StackPanel>("BlankPreview").Visibility=c==null?Visibility.Visible:Visibility.Collapsed;
            if (c==null) return;
            HT("Info").Text=c.Kind+" · "+c.Source+" · "+c.When.ToString(c.When.Date==DateTime.Today?"HH:mm:ss":"MM-dd HH:mm");
            H<ScrollViewer>("Scroll").Visibility=c.IsPicture?Visibility.Collapsed:Visibility.Visible;
            H<ScrollViewer>("Scroll").ScrollToTop();
            read.Visibility=c.Body.Length==0?Visibility.Collapsed:Visibility.Visible;
            read.Text=c.Body.Length>30000?c.Body.Substring(0,30000)+"\n… 预览已截短，复制时保留全文。":c.Body;
            if (c.IsPicture) {
                photo.Source=c.Picture(1300);
                photo.ToolTip=c.Caption;
            }
            if (c.Files.Length>0) {
                var count=Line(c.Files.Length+" 个文件   ·   对话名称 → 原文件名","#55707B",12);
                count.Margin=new Thickness(0,5,0,4); files.Children.Add(count);
                foreach (var file in c.Files) {
                    var caption=FileCaption(file,false);
                    files.Children.Add(new Border{Child=caption,Padding=new Thickness(7,4,7,4),
                        Background=Color("#F4F7F8"),CornerRadius=new CornerRadius(6),Margin=new Thickness(0,0,0,2)});
                }
            }
            HB("OpenFiles").Visibility=c.Files.Length>0?Visibility.Visible:Visibility.Collapsed;
            HB("Use").Content=c.IsPicture?"复制图片":c.Body.Length>0?"复制正文":"复制文件";
        }
        void UseActive() {
            var c=Active; if(c==null) return;
            try {
                if (c.IsPicture) Capture.RestoreImage(c);
                else if (c.Body.Length>0) {
                    uint seq=CopySource.GetClipboardSequenceNumber();
                    if(!TextClipboard.Publish(HistoryWindow,c.Body,()=>seq==CopySource.GetClipboardSequenceNumber(),c.Markdown && Recent.Preferences.RichMarkdown))
                        throw new IOException("剪贴板已更新，请再试一次。");
                } else CopyFiles(c.Files);
                HideHistory();
            } catch (Exception ex) { Tip("未复制。"+ex.Message,true); }
        }
        void ConfigureHistory(bool small) {
            bool change=small!=quick;
            quick=small;
            H<DockPanel>("LatestBar").Visibility=small?Visibility.Visible:Visibility.Collapsed;
            H<DockPanel>("HistoryHeader").Visibility=H<Grid>("HistorySearch").Visibility=H<Border>("Feed").Visibility=small?Visibility.Collapsed:Visibility.Visible;
            HT("Stats").Visibility=small?Visibility.Collapsed:Visibility.Visible;
            Grid panes=H<Grid>("Panes");
            panes.ColumnDefinitions[0].Width=small?new GridLength(0):new GridLength(.88,GridUnitType.Star);
            panes.ColumnDefinitions[1].Width=new GridLength(small?0:7);
            H<Grid>("HistoryRoot").RowDefinitions[3].Height=new GridLength(6);
            if (change) {
                HistoryWindow.WindowState=WindowState.Normal;
                HistoryWindow.MinWidth=small?332:547;
                HistoryWindow.MinHeight=small?215:318;
                HistoryWindow.Width=small?372:668;
                HistoryWindow.Height=small?280:448;
                var work=SystemParameters.WorkArea;
                HistoryWindow.Left=work.Left+(work.Width-HistoryWindow.Width)/2;
                HistoryWindow.Top=work.Top+Math.Max(0,(work.Height-HistoryWindow.Height)/2);
            }
        }
        internal void OpenLatest(bool older=false) {
            if (dismiss || busy || dragging) return;
            if (settings!=null) {settings.Activate();return;}
            Try(delegate {
                if (Recent.Items.Count==0) { OpenHistory();return; }
                long now=DateTime.UtcNow.Ticks;
                bool step=older || (now-lastTime<TimeSpan.TicksPerSecond*4 &&
                    ((HistoryWindow!=null && HistoryWindow.IsVisible && quick) || (Window.IsVisible && Compact)));
                lastIndex=step?(lastIndex+1)%Recent.Items.Count:0;
                lastTime=now;
                Clip c=Recent.Items[lastIndex];
                if (c.Files.Length>0 && !(edited && Window.IsVisible && !Compact) && c.Files.Any(f=>Reply.Allowed(f.Path))) {
                    RecallFiles(c);
                    Window.Activate();
                    return;
                }
                if (Window.IsVisible && Compact) TuckAway();
                EnsureHistory();
                ConfigureHistory(true);
                tab=0; H<TextBox>("Query").Clear();
                HistoryWindow.WindowState=WindowState.Normal;
                HistoryWindow.Show();Rebuild();
                Entries.SelectedIndex=lastIndex;
                HT("LatestTitle").Text=lastIndex==0?"上次复制":"最近第 "+(lastIndex+1)+" 条";
                HistoryWindow.Activate();
                if (c.Files.Length>0) Tip("原文件不可用或正在编辑，可查看内容。",true);
            });
        }
        void RecallFiles(Clip requested=null) {
            var c=requested??Active;
            if (c==null || busy || dragging) return;
            if (edited && Window.IsVisible && !Compact) {Tip("请先完成正文编辑，收起主窗口后再打开文件。",true);return;}
            var old=new Reply {Body=c.Body};
            foreach (var f in c.Files) old.AddFile(f.Path,f.Chosen,f.Alias);
            if (old.Files.Count==0) {OpenHistory();Tip("文件已移动、删除或不可访问。原文件没有被另存。",true);return;}
            HideHistory();
            DisplayReply(c.Body,old);
            OpenPopup(false);
            Notice(old.Ignored>0?"部分文件不可用，已跳过。":"已恢复历史中的文件，可直接拖出。",old.Ignored>0,true);
        }
        internal void ToggleRecording() {
            Recent.Preferences.Paused=!Recent.Preferences.Paused;
            Recent.Prune();
            Notice(Recent.Preferences.Paused?"已暂停记录历史。":"已恢复记录历史。");
            try {Recent.Preferences.Save();} catch {Notice("当前已生效，无法保存下次启动的偏好。",true);}
        }
    }
}
