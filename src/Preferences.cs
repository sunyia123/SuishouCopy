using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Forms=System.Windows.Forms;

namespace ReplyCopy {
    internal partial class App {
        Window settings;
        internal void Settings() {
            if (settings!=null) {settings.Activate();return;}
            Try(delegate {
                Window owner=HistoryWindow!=null && HistoryWindow.IsVisible?HistoryWindow:Window;
                var options=Recent.Preferences;
                var dialog=new Window {Title="设置  ·  随手复制", Icon=Window.Icon, Width=424, SizeToContent=SizeToContent.Height,
                    MaxHeight=Math.Max(320,SystemParameters.WorkArea.Height-18), ResizeMode=ResizeMode.NoResize,
                    Background=Window.Background,FontFamily=Window.FontFamily,FontSize=13,ShowInTaskbar=false,
                    UseLayoutRounding=true,WindowStartupLocation=WindowStartupLocation.CenterScreen};
                if (owner.IsVisible) { dialog.Owner=owner;dialog.WindowStartupLocation=WindowStartupLocation.CenterOwner; }
                dialog.Resources.MergedDictionaries.Add(Window.Resources);
                NameScope.SetNameScope(dialog,new NameScope());
                var shell=new DockPanel();
                dialog.Content=shell;
                var footer=new DockPanel {LastChildFill=false,Margin=new Thickness(10,8,10,10)};
                DockPanel.SetDock(footer,Dock.Bottom);
                shell.Children.Add(footer);
                var message=new TextBlock {Foreground=Color("#A14722"),TextWrapping=TextWrapping.Wrap,FontSize=12,Margin=new Thickness(11,0,11,0)};
                DockPanel.SetDock(message,Dock.Bottom);shell.Children.Add(message);
                var body=new StackPanel { Margin=new Thickness(10,9,10,0) };
                shell.Children.Add(new ScrollViewer {Content=body,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,
                    HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled});
                Func<string,StackPanel> section=title=>{
                    var group=new StackPanel();
                    var panel=new Border {Style=(Style)Window.Resources["Card"],Padding=new Thickness(10,1,10,1),Child=group,
                        Margin=new Thickness(0,title==""?0:6,0,0)};
                    System.Windows.Automation.AutomationProperties.SetName(panel,title);
                    body.Children.Add(panel);
                    return group;
                };
                Func<StackPanel,string,string,string,bool,CheckBox> toggle=(group,symbol,title,hint,on)=>{
                    if (group.Children.Count>0) group.Children.Add(new Border{Height=1, Background=Color("#E4EBEC")});
                    var row=new DockPanel {Margin=new Thickness(0,2,0,2)};
                    var glyph=Line(symbol,"#007569",15);
                    glyph.FontFamily=(System.Windows.Media.FontFamily)Window.Resources["Icons"];glyph.Width=25;
                    row.Children.Add(glyph);
                    var value=new CheckBox {Style=(Style)Window.Resources["Switch"],IsChecked=on,Margin=new Thickness(6,0,0,0),
                        VerticalAlignment=VerticalAlignment.Center};
                    System.Windows.Automation.AutomationProperties.SetName(value,title);
                    DockPanel.SetDock(value,Dock.Right);
                    row.Children.Add(value);
                    var labels=new DockPanel { VerticalAlignment=VerticalAlignment.Center,Background=System.Windows.Media.Brushes.Transparent };
                    var caption=Line(title,"#193238",13,true);
                    caption.Margin=new Thickness(0,0,8,0);
                    labels.Children.Add(caption);
                    var detail=Line(hint,"#50656E",12);
                    detail.ToolTip=hint;
                    labels.Children.Add(detail);value.Tag=detail;
                    row.Children.Add(labels);group.Children.Add(row);
                    labels.Cursor=Cursors.Hand;
                    labels.MouseLeftButtonUp+=(sender,e)=>{ if (value.IsEnabled) {value.Focus();value.IsChecked=value.IsChecked!=true;e.Handled=true;} };
                    return value;
                };
                var login=toggle(section(""),"\uE7E8","开机自动启动","登录后收至托盘",false);
                dialog.RegisterName("LoginStart",login);
                string previous=null;
                try {
                    previous=Startup.Read();
                    login.IsChecked=Startup.IsCurrent(previous);
                    if (previous!=null && login.IsChecked!=true)
                        ((TextBlock)login.Tag).Text="开启后替换旧路径";
                } catch(Exception ex) {
                    login.IsEnabled=false;
                    ((TextBlock)login.Tag).Text="启动项不可用";
                    ((TextBlock)login.Tag).ToolTip=ex.Message;
                }
                var history=section("剪贴板历史");
                var enabled=toggle(history,"\uE81C","剪贴板历史","仅存在内存，退出即清空",!options.Paused);
                history.Children.Add(new Border { Height=1,Background=Color("#E4EBEC") });
                var columns=new System.Windows.Controls.Primitives.UniformGrid { Columns=2,Margin=new Thickness(0,6,0,6) };
                history.Children.Add(columns);
                Func<string,int[],int,string,ComboBox> option=(title,choices,value,unit)=>{
                    var pane=new DockPanel { Margin=new Thickness(columns.Children.Count==0?0:6,0,columns.Children.Count==0?6:0,0) };
                    var label=Line(title,"#3F565F",13);label.Margin=new Thickness(0,0,6,0);pane.Children.Add(label);
                    var combo=new ComboBox {Style=(Style)Window.Resources["Picker"],Height=30};
                    System.Windows.Automation.AutomationProperties.SetName(combo,title);
                    foreach (var n in choices) combo.Items.Add(n+unit);
                    combo.SelectedIndex=Array.IndexOf(choices,value);
                    pane.Children.Add(combo);columns.Children.Add(pane);return combo;
                };
                var count=option("记录上限",Options.Counts,options.Count," 条");
                var mb=option("内存上限",Options.Sizes,options.MB," MB");
                dialog.RegisterName("HistoryLimit",count);
                var rules=section("复制规则");
                var filter=toggle(rules,"\uE71C","过滤 Gemini 开头代码","保留文中代码",options.FilterGemini);
                var rich=toggle(rules,"\uE8D2","Markdown 富文本","保留源文和排版",options.RichMarkdown);
                var folderGroup=section("文件暂存");
                var pathRow=new DockPanel { Margin=new Thickness(0,5,0,5) };
                var browse=new Button {Content="更改",Padding=new Thickness(8,0,8,0),Margin=new Thickness(6,0,0,0)};
                var folderTitle=Line("暂存目录","#193238",13,true);
                folderTitle.Margin=new Thickness(0,0,8,0);pathRow.Children.Add(folderTitle);
                DockPanel.SetDock(browse,Dock.Right);pathRow.Children.Add(browse);
                var path=new TextBox {Text=options.Folder,VerticalContentAlignment=VerticalAlignment.Center,Background=System.Windows.Media.Brushes.Transparent,
                    Padding=new Thickness(10,0,10,0),BorderThickness=new Thickness(0),FontSize=13};
                System.Windows.Automation.AutomationProperties.SetName(path,"暂存目录");
                pathRow.Children.Add(new Border {Style=(Style)Window.Resources["Search"],Height=31,Child=path});folderGroup.Children.Add(pathRow);
                path.ToolTip="只在手动暂存时创建副本。更改目录不会移动已有文件。";
                var save=new Button {Content="保存设置",IsDefault=true,Style=(Style)Window.Resources["Main"]};
                dialog.RegisterName("SaveSettings",save);
                var cancel=new Button {Content="取消", IsCancel=true, Margin=new Thickness(0,0,8,0)};
                var reset=new Button {Content="恢复默认", Style=(Style)Window.Resources["Link"]};
                DockPanel.SetDock(save,Dock.Right);DockPanel.SetDock(cancel,Dock.Right);
                footer.Children.Add(save);footer.Children.Add(cancel);footer.Children.Add(reset);
                bool autoSize=false;
                var resetPopup=new Button {Content="重置文件框大小",Style=(Style)Window.Resources["Link"],
                    ToolTip="保存后，文件暂存框恢复默认宽度，高度随文件数量自动变化。"};
                resetPopup.IsEnabled=options.PopupWidth>0 || options.PopupHeight>0;
                dialog.RegisterName("ResetPopup",resetPopup);
                footer.Children.Add(resetPopup);
                resetPopup.Click+=delegate {autoSize=true;resetPopup.Content="已选自动大小";resetPopup.IsEnabled=false;};
                reset.Click+=delegate {
                    count.SelectedIndex=Array.IndexOf(Options.Counts,Options.DefaultCount);
                    autoSize=true;resetPopup.Content="已选自动大小";resetPopup.IsEnabled=false;
                    mb.SelectedIndex=Array.IndexOf(Options.Sizes,128);
                    enabled.IsChecked=true;
                    if (login.IsEnabled) login.IsChecked=false;
                    path.Text=Options.DefaultFolder();
                    filter.IsChecked=rich.IsChecked=true;
                };
                browse.Click+=delegate {
                    using(var select=new Forms.FolderBrowserDialog {Description="选择手动暂存文件的目录",ShowNewFolderButton=true}) {
                        if (Options.IsLocal(path.Text) && Directory.Exists(path.Text)) select.SelectedPath=path.Text;
                        if (select.ShowDialog(new ParentHandle(dialog))==Forms.DialogResult.OK) path.Text=select.SelectedPath;
                    }
                };
                save.Click+=delegate {
                    try {
                        string folder=path.Text==options.Folder?options.Folder:Options.CheckFolder(path.Text.Trim());
                        var changed=new Options {Count=Options.Counts[count.SelectedIndex],MB=Options.Sizes[mb.SelectedIndex],
                            PopupWidth=autoSize?0:options.PopupWidth,PopupHeight=autoSize?0:options.PopupHeight,
                            Folder=folder,Paused=enabled.IsChecked!=true,FilterGemini=filter.IsChecked==true,RichMarkdown=rich.IsChecked==true};
                        if ((changed.Count<Recent.Items.Count || changed.MB*1048576L<Recent.Used) &&
                            MessageBox.Show(dialog,"应用较小的上限会立即移除超出的旧记录，继续吗？","调整上限",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)!=MessageBoxResult.Yes) return;
                        bool needSave=changed.PopupWidth!=options.PopupWidth || changed.PopupHeight!=options.PopupHeight ||
                            changed.Folder!=options.Folder || changed.MB!=options.MB || changed.Count!=options.Count ||
                            changed.Paused!=options.Paused || changed.RichMarkdown!=options.RichMarkdown || changed.FilterGemini!=options.FilterGemini;
                        Action persist=delegate { if (needSave) changed.Save(); };
                        if (login.IsEnabled) Startup.Apply(previous,login.IsChecked==true,persist);
                        else persist();
                        if (needSave) { Recent.Preferences=changed; Recent.Prune(); }
                        Notice("设置已保存。");dialog.DialogResult=true;
                    } catch(Exception ex) {message.Text=ex.Message;}
                };
                settings=dialog;
                try {dialog.ShowDialog();} finally {settings=null;}
            });
        }
        sealed class ParentHandle : Forms.IWin32Window {
            public IntPtr Handle {get;private set;}
            public ParentHandle(Window window) {Handle=new System.Windows.Interop.WindowInteropHelper(window).Handle;}
        }
    }
}
