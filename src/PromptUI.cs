using System;
using System.IO;
using System.Linq;

using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using Forms=System.Windows.Forms;

namespace ReplyCopy {
    internal partial class App {
        int promptKey,promptSession;
        internal string PromptKey {get{return promptKey==1?"Ctrl + Alt + P":promptKey==2?"Ctrl + Alt + Shift + P":"快捷键被占用";}}
        internal Action<string> PromptWarning;
        internal Window PromptWindow;
        internal string BookFile=PromptBook.LocalPath;
        PromptBook prompts;
        PromptItem editingItem;
        bool editingPrompt,usingPrompt,confirming;
        PromptTarget destination;
        Rect promptArea;
        Point promptOrigin;
        T P<T>(string id) where T:class {return PromptWindow.FindName(id) as T;}
        Button PB(string id) {return P<Button>(id);}
        TextBox Query {get{return P<TextBox>("Search");}}
        ListBox PromptList {get{return P<ListBox>("Items");}}
        void PromptError(string error) {
            var msg=P<TextBlock>("Message");
            msg.Text=error??"";
            msg.Visibility=String.IsNullOrEmpty(error)?Visibility.Collapsed:Visibility.Visible;
        }
        void ClosePrompts() {
            promptSession++;
            if (PromptWindow==null) return;
            var old=PromptWindow;PromptWindow=null;
            old.Close();destination=null;
        }
        void HidePrompts() {
            promptSession++;
            destination=null;
            if(PromptWindow!=null) PromptWindow.Hide();
        }
        void TogglePrompts(PromptTarget target) {
            if(PromptWindow!=null && PromptWindow.IsVisible && !editingPrompt) HidePrompts();
            else OpenPrompts(target);
        }
        internal void OpenPrompts(PromptTarget target) {
            if(dismiss || dragging || usingPrompt) return;
            if(settings!=null) {settings.Activate();return;}
            if(editingPrompt) {PromptWindow.Activate();return;}
            try {
                if(prompts==null) prompts=new PromptBook(BookFile);
                EnsurePrompts();
                promptSession++;
                destination=target;
                PromptWindow.Title="常用 Prompt  ·  "+PromptKey;
                Query.Clear();
                PromptError(null);
                FillPrompts();
                var cursor=Forms.Cursor.Position;
                var bounds=Forms.Screen.FromPoint(cursor).WorkingArea;
                var hwnd=new WindowInteropHelper(PromptWindow).EnsureHandle();
                var scale=HwndSource.FromHwnd(hwnd).CompositionTarget.TransformFromDevice;
                promptArea=new Rect(scale.Transform(new Point(bounds.Left,bounds.Top)),scale.Transform(new Point(bounds.Right,bounds.Bottom)));
                promptOrigin=scale.Transform(new Point(cursor.X+8,cursor.Y+10));
                PromptWindow.Width=Math.Min(414,Math.Max(320,promptArea.Width-16));
                PromptList.MaxHeight=Math.Min(324,Math.Max(54,promptArea.Height-166));
                PromptWindow.Topmost=true;
                FitPrompts();
                PromptWindow.Show();
                PromptWindow.Activate();
                Query.Focus();
                FitPrompts();
            } catch(Exception ex) {
                if(PromptWarning!=null) PromptWarning("打开失败，原文件未更改。"+ex.Message);
                else throw;
            }
        }
        void FitPrompts() {
            if(PromptWindow==null || promptArea.Width==0) return;
            PromptWindow.Left=Math.Max(promptArea.Left+4,Math.Min(promptOrigin.X,promptArea.Right-PromptWindow.Width-6));
            PromptWindow.Top=Math.Max(promptArea.Top+4,Math.Min(promptOrigin.Y,promptArea.Bottom-Math.Max(150,PromptWindow.ActualHeight)-6));
        }
        void EnsurePrompts() {
            if(PromptWindow!=null) return;
            using(var stream=Resources.Open("Prompts.xaml"))
                PromptWindow=(Window)XamlReader.Load(stream);
            var panel=PromptWindow;
            panel.Resources.MergedDictionaries.Add(Window.Resources);
            panel.Icon=Window.Icon;
            panel.SizeChanged+=delegate {FitPrompts();};
            panel.Closing+=(s,e)=>{
                if(PromptWindow==null) return;
                e.Cancel=true;
                if(editingPrompt && !CancelPrompt()) return;
                HidePrompts();
            };
            panel.Deactivated+=delegate {
                if(panel.IsVisible && !usingPrompt && !confirming && !editingPrompt) HidePrompts();
                if(editingPrompt) {destination=null;panel.Topmost=false;}
            };
            panel.PreviewKeyDown+=(s,e)=>{
                if(editingPrompt) {
                    if(e.Key==Key.Escape) {e.Handled=true;CancelPrompt();}
                    else if(e.Key==Key.Enter && Keyboard.Modifiers==ModifierKeys.Control) {e.Handled=true;SavePrompt();}
                    return;
                }
                if(e.Key==Key.Escape) {e.Handled=true;if(Query.Text.Length>0) Query.Clear();else HidePrompts();return;}
                if(e.Key==Key.N && Keyboard.Modifiers==ModifierKeys.Control) {e.Handled=true;EditPrompt(null);return;}
                if(e.Key==Key.F && Keyboard.Modifiers==ModifierKeys.Control) {e.Handled=true;Query.Focus();Query.SelectAll();return;}
                if(PromptList.Items.Count==0) return;
                if(e.Key==Key.Up || e.Key==Key.Down) {
                    e.Handled=true;
                    PromptList.SelectedIndex=Math.Max(0,Math.Min(PromptList.Items.Count-1,PromptList.SelectedIndex+(e.Key==Key.Up?-1:1)));
                    PromptList.ScrollIntoView(PromptList.SelectedItem);
                }
                var row=PromptList.SelectedItem as ListBoxItem;
                if(row==null) return;
                if(e.Key==Key.Enter && !(Keyboard.FocusedElement is Button) && Keyboard.Modifiers==ModifierKeys.None) {
                    e.Handled=true;UsePrompt((PromptItem)row.Tag,false);
                } else if(e.Key==Key.F2) {e.Handled=true;EditPrompt((PromptItem)row.Tag);}
            };
            Query.TextChanged+=delegate {FillPrompts();};
            PB("ClearQuery").Click+=delegate {Query.Clear();Query.Focus();};
            PB("New").Click+=delegate {EditPrompt(null);};
            PB("Cancel").Click+=delegate {CancelPrompt();};
            PB("Save").Click+=delegate {SavePrompt();};
            PB("Remove").Click+=delegate {
                if(editingItem!=null && ConfirmPrompt("删除「"+editingItem.Title+"」？")) UpdatePrompt(null);
            };
            P<TextBox>("BodyBox").TextChanged+=delegate {
                P<TextBlock>("Length").Text=P<TextBox>("BodyBox").Text.Length+" / 20000";
            };
        }
        Button PromptTool(string glyph,string label,Action action) {
            var button=new Button {Style=(Style)Window.Resources["Link"],Tag=glyph,Padding=new Thickness(0),ToolTip=label};
            System.Windows.Automation.AutomationProperties.SetName(button,label);
            button.Click+=delegate {action();};
            DockPanel.SetDock(button,Dock.Right);
            return button;
        }
        void FillPrompts(PromptItem selected=null) {
            string term=Query.Text.Trim();
            P<TextBlock>("Hint").Visibility=Query.Text.Length==0?Visibility.Visible:Visibility.Collapsed;
            PB("ClearQuery").Visibility=Query.Text.Length==0?Visibility.Collapsed:Visibility.Visible;
            PromptList.Items.Clear();
            int pick=0;
            foreach(var item in prompts.Items.Where(p=>p.Matches(term))) {
                var entry=item;
                var line=new DockPanel {LastChildFill=true};
                line.Children.Add(PromptTool("\uE70F","编辑    F2",()=>EditPrompt(entry)));
                line.Children.Add(PromptTool("\uE8C8","仅复制",()=>UsePrompt(entry,true)));
                var text=new StackPanel {VerticalAlignment=VerticalAlignment.Center};
                text.Children.Add(Line(entry.Title,"#123833",14,true));
                string preview=entry.Body.Substring(0,Math.Min(320,entry.Body.Length)).Replace("\r","").Replace("\n","  ").Trim();
                var sub=Line(preview,"#4B636B",12);
                sub.Margin=new Thickness(0,2,0,0);text.Children.Add(sub);
                var button=new Button {Style=(Style)PromptWindow.Resources["PromptAction"],Content=text,
                    ToolTip=new TextBlock {Text=entry.Body,MaxWidth=420,MaxHeight=260,TextWrapping=TextWrapping.Wrap}};
                ToolTipService.SetInitialShowDelay(button,350);
                System.Windows.Automation.AutomationProperties.SetName(button,(destination==null?"复制 ":"插入 ")+entry.Title);
                button.Click+=delegate {UsePrompt(entry,false);};
                line.Children.Add(button);
                var row=new ListBoxItem {Content=line,Tag=entry};
                if(entry==selected) pick=PromptList.Items.Count;
                PromptList.Items.Add(row);
            }
            var blank=P<TextBlock>("Blank");
            blank.Visibility=PromptList.Items.Count==0?Visibility.Visible:Visibility.Collapsed;
            blank.Text=term.Length>0?"没有匹配项，换个关键词试试":"点击「新增」保存第一条常用 Prompt";
            if(PromptList.Items.Count>0) {
                PromptList.SelectedIndex=pick;
                PromptList.ScrollIntoView(PromptList.SelectedItem);
            }
            P<TextBlock>("Mode").Text=destination==null?"单击复制":"单击插入  ·  "+destination.Name;
            P<TextBlock>("Keys").Text=destination!=null?"↑ ↓ 选择    Enter 插入    Esc 收起":
                promptKey==0?"↑ ↓ 选择    Enter 复制    Esc 收起":"在输入框按 "+PromptKey+" 插入";
        }
        async void UsePrompt(PromptItem item,bool copyOnly) {
            if(usingPrompt || editingPrompt || !PromptWindow.IsVisible) return;
            int session=promptSession;
            usingPrompt=true;
            string failure=null;
            try {
                var target=destination;
                if(copyOnly || target==null) {
                    uint seq=CopySource.GetClipboardSequenceNumber();
                    if(TextClipboard.Publish(Window,item.Body,()=>seq==CopySource.GetClipboardSequenceNumber())) HidePrompts();
                    else failure="剪贴板已变更，请重试。";
                } else {
                    failure=await target.Insert(PromptWindow,Window,item.Body,()=>session==promptSession && !dismiss);
                    if(failure==null) HidePrompts();
                }
            } catch(Exception ex) {failure="未能插入。"+ex.Message;}
            finally {usingPrompt=false;}
            if(failure==null || session!=promptSession || dismiss) return;
            destination=null;
            if(PromptWindow.IsVisible) {FillPrompts(item);PromptError(failure);}
            else if(PromptWarning!=null) PromptWarning(failure);
        }
        void EditPrompt(PromptItem entry) {
            destination=null;
            editingPrompt=true;
            editingItem=entry;
            PromptError(null);
            P<StackPanel>("Browse").Visibility=Visibility.Collapsed;
            P<StackPanel>("Edit").Visibility=Visibility.Visible;
            PB("Remove").Visibility=entry==null?Visibility.Collapsed:Visibility.Visible;
            PromptWindow.Title=entry==null?"新增 Prompt":"编辑 Prompt";
            P<TextBox>("TitleBox").Text=entry==null?"":entry.Title;
            P<TextBox>("BodyBox").Text=entry==null?"":entry.Body;
            P<TextBlock>("Length").Text=P<TextBox>("BodyBox").Text.Length+" / 20000";
            P<TextBox>("TitleBox").Focus();
        }
        bool ConfirmPrompt(string question) {
            confirming=true;
            try { return MessageBox.Show(PromptWindow,question,"常用 Prompt",MessageBoxButton.YesNo,
                       MessageBoxImage.Question,MessageBoxResult.No)==MessageBoxResult.Yes; }
            finally {confirming=false;}
        }
        bool CancelPrompt() {
            if((P<TextBox>("TitleBox").Text!=(editingItem==null?"":editingItem.Title) ||
                P<TextBox>("BodyBox").Text!=(editingItem==null?"":editingItem.Body)) && !ConfirmPrompt("放弃未保存的修改？")) return false;
            FinishPrompt(editingItem,false);
            return true;
        }
        void FinishPrompt(PromptItem next,bool changed) {
            editingPrompt=false;editingItem=null;
            P<StackPanel>("Edit").Visibility=Visibility.Collapsed;
            P<StackPanel>("Browse").Visibility=Visibility.Visible;
            P<TextBox>("TitleBox").Clear();P<TextBox>("BodyBox").Clear();
            PromptWindow.Title="常用 Prompt  ·  "+PromptKey;
            PromptWindow.Topmost=true;
            PromptError(null);
            if(changed) Query.Clear();
            FillPrompts(next);
            Query.Focus();
        }
        void SavePrompt() {
            try {UpdatePrompt(new PromptItem(P<TextBox>("TitleBox").Text,P<TextBox>("BodyBox").Text));}
            catch(Exception ex) {PromptError(ex.Message);}
        }
        void UpdatePrompt(PromptItem after) {
            try {prompts.Change(editingItem,after);FinishPrompt(after,true);}
            catch(Exception ex) {PromptError("操作失败。"+ex.Message);}
        }
    }
}
