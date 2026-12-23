using System;
using System.Drawing;

using System.Threading;
using System.Windows;
using Forms = System.Windows.Forms;

namespace ReplyCopy {
    internal sealed class Tray : IDisposable {
        readonly App app;
        readonly Forms.NotifyIcon icon;
        readonly Icon picture;
        readonly Forms.ContextMenuStrip menu;
        readonly RegisteredWaitHandle secondLaunch;
        internal Tray(App instance,EventWaitHandle wake) {
            app=instance;
            picture=Resources.LoadIcon(Forms.SystemInformation.SmallIconSize.Width);
            menu=new Forms.ContextMenuStrip();
            var all=menu.Items.Add("剪贴板历史");
            all.Click+=delegate { app.OpenHistory(); };
            var last=menu.Items.Add("上次复制");
            last.Click+=delegate { app.OpenLatest(); };
            var prompts=menu.Items.Add("常用 Prompt");
            prompts.Click+=delegate { app.OpenPrompts(null); };
            var show=menu.Items.Add("打开随手复制");
            show.Click+=delegate { app.OpenFull(); };
            var original=menu.Items.Add("查看原文");
            original.Click+=delegate { app.OpenFull(true); };
            var markdown=menu.Items.Add("复制为 Obsidian Markdown");
            markdown.ToolTipText="仅处理当前剪贴板中的文字，修复表格后复制 Markdown 原文";
            markdown.Click+=delegate {
                string result=app.CopyObsidianMarkdown();
                icon.ShowBalloonTip(2000,"随手复制",result,Forms.ToolTipIcon.Info);
            };
            menu.Items.Add("仅清理本次开头代码").Click+=delegate {
                string result=app.CleanOnce();
                icon.ShowBalloonTip(2000,"随手复制",result,Forms.ToolTipIcon.Info);
            };
            var follow=menu.Items.Add("暂停自动处理");
            follow.Click+=delegate { app.Following=!app.Following; Update(); };
            var history=menu.Items.Add("暂停记录历史");
            history.Click+=delegate { app.ToggleRecording(); };
            menu.Items.Add(new Forms.ToolStripSeparator());
            var login=new Forms.ToolStripMenuItem("开机自动启动");
            menu.Items.Add(login);
            string previous=null;
            login.Click+=delegate {
                try {
                    bool enable=!login.Checked;
                    app.Startup.Apply(previous,enable,delegate {});
                    login.Checked=enable;
                } catch(Exception ex) {
                    icon.ShowBalloonTip(4000,"无法更改开机启动",ex.Message,Forms.ToolTipIcon.Warning);
                }
            };
            menu.Items.Add("设置").Click+=delegate { app.Settings(); };
            menu.Items.Add("打开暂存目录").Click+=delegate { app.OpenStorage(); };
            menu.Items.Add(new Forms.ToolStripSeparator());
            menu.Items.Add("退出").Click+=delegate { app.Quit(); };
            menu.Opening+=delegate {
                all.Text="剪贴板历史    "+app.HistoryKey;
                last.Text="上次复制    "+app.LatestKey;
                prompts.Text="常用 Prompt    "+app.PromptKey;
                follow.Text=app.Following?"暂停自动处理":"恢复自动处理";
                original.Enabled=app.HasOriginal;
                try {
                    previous=app.Startup.Read();
                    login.Enabled=true;
                    login.Checked=app.Startup.IsCurrent(previous);
                    login.Text=previous!=null && !login.Checked?"开机自动启动（改用当前版本）":"开机自动启动";
                    login.ToolTipText="当前用户登录 Windows 后自动运行，默认收在托盘。";
                } catch (Exception ex) {
                    login.Enabled=login.Checked=false;
                    login.Text="开机自动启动（不可用）";
                    login.ToolTipText=ex.Message;
                }
                history.Text=app.Recent.Preferences.Paused?"恢复记录历史":"暂停记录历史";
            };
            icon=new Forms.NotifyIcon { Icon=picture, ContextMenuStrip=menu, Text="随手复制", Visible=true };
            icon.MouseClick+=(s,e)=>{ if (e.Button==Forms.MouseButtons.Left) app.OpenFull(); };
            secondLaunch=ThreadPool.RegisterWaitForSingleObject(wake,delegate {
                if (!app.Window.Dispatcher.HasShutdownStarted)
                    app.Window.Dispatcher.BeginInvoke(new Action(()=>app.OpenFull()));
            },null,Timeout.Infinite,false);
            app.PromptWarning=message=>icon.ShowBalloonTip(3200,"常用 Prompt",message,Forms.ToolTipIcon.Info);
            app.FollowChanged+=Update;
            Update();
        }
        void Update() {
            icon.Text=app.Following ? "随手复制 · 正在自动处理" : "随手复制 · 已暂停";
        }
        public void Dispose() {
            app.PromptWarning=null;
            app.FollowChanged-=Update;
            secondLaunch.Unregister(null);
            icon.Visible=false;
            icon.Dispose();
            menu.Dispose();
            if (picture!=null) picture.Dispose();
        }
        internal static void Run() {
            bool first;
            using (var wake=new EventWaitHandle(false,EventResetMode.AutoReset,@"Local\SuishouCopy.Open.1",out first)) {
                if (!first) {
                    if (Array.IndexOf(Environment.GetCommandLineArgs(),LoginStart.Argument)<0) wake.Set();
                    return;
                }
                var application=new Application { ShutdownMode=ShutdownMode.OnExplicitShutdown };
                var app=new App(null,Options.Read());
                using (var tray=new Tray(app,wake)) {
                    app.Start();
                    app.RegisterHistoryKey();
                    try { application.Run(); }
                    finally { app.StopWatching(); app.StopHistory(); }
                }
            }
        }
    }
}
