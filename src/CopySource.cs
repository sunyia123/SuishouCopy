using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;

namespace ReplyCopy {
    // Browser copies never enter the local file parser.
    internal sealed class CopySource : IDisposable {
        [DllImport("user32.dll")] static extern bool AddClipboardFormatListener(IntPtr h);
        [DllImport("user32.dll")] static extern bool RemoveClipboardFormatListener(IntPtr h);
        [DllImport("user32.dll")] static extern IntPtr GetClipboardOwner();
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr window, out uint pid);
        [DllImport("user32.dll")] internal static extern uint GetClipboardSequenceNumber();

        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern int GetWindowText(IntPtr window,System.Text.StringBuilder text,int length);

        readonly HwndSource source;
        readonly Action<uint,string,bool> action;
        readonly Func<string,bool> acceptOwner;
        readonly bool testing;
        readonly Func<bool> monitorGemini;
        static readonly int Self=Process.GetCurrentProcess().Id;
        int retry;
        readonly DispatcherTimer pause = new DispatcherTimer { Interval=TimeSpan.FromMilliseconds(35) };
        bool enabled;
        uint sequence;
        uint geminiPid;

        internal CopySource(Window window, Action<uint,string,bool> callback,Func<string,bool> ownerFilter, Func<bool> geminiEnabled) {
            monitorGemini=geminiEnabled;
            acceptOwner=ownerFilter ?? Accepted;
            testing=ownerFilter!=null;
            action = callback;
            source = HwndSource.FromHwnd(new WindowInteropHelper(window).EnsureHandle());
            if (!AddClipboardFormatListener(source.Handle)) throw new InvalidOperationException("无法启用跟随，请使用「粘贴回复」。");
            enabled = true;
            source.AddHook(Watch);
            pause.Tick += delegate {
                pause.Stop();
                if (!enabled || sequence!=GetClipboardSequenceNumber()) return;
                string owner; bool self;
                GetSource(out owner,out self);
                bool codex=acceptOwner(owner);
                if (self && !(testing && codex)) return;
                try { action(sequence,owner,codex); }
                catch (ExternalException) {
                    if (++retry<=4 && sequence==GetClipboardSequenceNumber()) pause.Start();
                }
            };
        }
        internal static bool Accepted(string name) {
            return String.Equals(name,"Codex",StringComparison.OrdinalIgnoreCase) ||
                   String.Equals(name,"ChatGPT",StringComparison.OrdinalIgnoreCase);
        }
        internal bool IsCurrent(uint expected) {
            string name; bool self;
            GetSource(out name,out self);
            return (!self || testing) && expected==GetClipboardSequenceNumber() && acceptOwner(name);
        }
        internal static string Owner {
            get { string name;bool self;GetSource(out name,out self);return name; }
        }
        // Check the foreground title at copy time, before the user switches to the paste target.
        // Only retain a matching PID, never the title or a browsing history.
        static uint GeminiForeground() {
            uint pid,owner;
            IntPtr window=GetForegroundWindow();
            if (window==IntPtr.Zero || GetWindowThreadProcessId(window,out pid)==0 ||
                GetWindowThreadProcessId(GetClipboardOwner(),out owner)==0 || pid!=owner || pid==Self) return 0;
            try {
                using (var process=Process.GetProcessById((int)pid))
                    if (!Gemini.IsBrowser(process.ProcessName)) return 0;
                var title=new System.Text.StringBuilder(1024);
                if (GetWindowText(window,title,title.Capacity)>0 && Gemini.HasTitle(title.ToString())) return pid;
            } catch {}
            return 0;
        }
        internal bool FromGemini(string name,uint expected) {
            if (expected!=sequence || expected!=GetClipboardSequenceNumber()) return false;
            if (!Gemini.IsBrowser(name)) return Gemini.Matches(name,null,false);
            uint owner;
            bool matched=geminiPid!=0 && GetWindowThreadProcessId(GetClipboardOwner(),out owner)!=0 && geminiPid==owner;
            return Gemini.Matches(name,Capture.HtmlHeader(),matched);
        }
        static void GetSource(out string name,out bool self) {
            name="Windows"; self=false;
            try {
                uint pid;
                IntPtr owner=GetClipboardOwner();
                if (owner==IntPtr.Zero || GetWindowThreadProcessId(owner,out pid)==0 || pid==0) return;
                self=pid==Self;
                using (var process=Process.GetProcessById((int)pid)) name=process.ProcessName;
            } catch {}
        }
        IntPtr Watch(IntPtr hwnd, int msg, IntPtr a, IntPtr b, ref bool handled) {
            if (enabled && msg == 0x31D) {
                pause.Stop();
                retry=0;
                sequence = GetClipboardSequenceNumber();
                geminiPid=monitorGemini()?GeminiForeground():0;
                pause.Start();
            }
            return IntPtr.Zero;
        }
        public void Dispose() {
            enabled = false;
            pause.Stop();
            if (source != null && !source.IsDisposed) {
                RemoveClipboardFormatListener(source.Handle);
                source.RemoveHook(Watch);
            }
        }
    }
}
