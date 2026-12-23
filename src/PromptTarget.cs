using System;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Interop;

namespace ReplyCopy {
    // A destination exists only for the lifetime of a palette opened via the hotkey.
    internal sealed class PromptTarget {
        [StructLayout(LayoutKind.Sequential)]
        struct GuiInfo {
            public int size,flags;
            public IntPtr active,focus,capture,menu,move,caret;
            public int left,top,right,bottom;
        }
        [StructLayout(LayoutKind.Sequential)]
        struct KeyInput {
            public ushort code,scan;
            public uint flags,time;
            public UIntPtr extra;
        }
        [StructLayout(LayoutKind.Sequential)]
        struct MouseInput {
            public int dx,dy;
            public uint data,flags,time;
            public UIntPtr extra;
        }
        [StructLayout(LayoutKind.Explicit)]
        struct Payload {
            [FieldOffset(0)] public KeyInput key;
            [FieldOffset(0)] public MouseInput mouse;
        }
        [StructLayout(LayoutKind.Sequential)]
        struct Input { public uint type; public Payload data; }
        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr hwnd);
        [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr hwnd);
        [DllImport("user32.dll")] static extern bool IsIconic(IntPtr hwnd);
        [DllImport("user32.dll")] static extern bool GetGUIThreadInfo(uint thread,ref GuiInfo info);
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hwnd,out uint process);
        [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern int GetClassName(IntPtr hwnd,StringBuilder buffer,int size);
        [DllImport("user32.dll",EntryPoint="GetWindowLongW")] static extern int GetWindowStyle(IntPtr hwnd,int index);
        [DllImport("user32.dll")] static extern short GetAsyncKeyState(int key);
        [DllImport("user32.dll",SetLastError=true)] static extern uint SendInput(uint count,Input[] inputs,int size);
        readonly IntPtr window,focus;
        readonly uint thread,pid;
        public readonly string Name;
        PromptTarget(IntPtr handle,IntPtr field,uint tid,uint process,string app) {
            window=handle; focus=field; thread=tid;pid=process;Name=app;
        }
        static bool CanPaste(IntPtr child) {
            var cls=new StringBuilder(128);
            if(GetClassName(child,cls,cls.Capacity)==0) return false;
            string kind=cls.ToString().ToLowerInvariant();
            if(kind=="edit" || kind.StartsWith("richedit"))
                return (GetWindowStyle(child,-16)&(0x20|0x800))==0;
            return kind!="consolewindowclass" && kind!="progman" && kind!="workerw" && kind!="shell_traywnd";
        }
        public static PromptTarget Current() {
            try {
                var handle=GetForegroundWindow();
                uint process;
                uint tid=GetWindowThreadProcessId(handle,out process);
                if(tid==0 || process==0 || process==Process.GetCurrentProcess().Id) return null;
                var info=new GuiInfo{size=Marshal.SizeOf(typeof(GuiInfo))};
                if(!GetGUIThreadInfo(tid,ref info) || info.active!=handle || info.focus==IntPtr.Zero || !CanPaste(info.focus)) return null;
                string name;
                using(var app=Process.GetProcessById((int)process)) name=app.ProcessName;
                if(new[]{"explorer","WindowsTerminal","OpenConsole","conhost","cmd","powershell","pwsh","KeePass","KeePassXC","1Password","Bitwarden"}.Contains(name,StringComparer.OrdinalIgnoreCase)) return null;
                return new PromptTarget(handle,info.focus,tid,process,name);
            } catch {return null;}
        }
        bool ValidWindow() {
            uint process;
            return GetWindowThreadProcessId(window,out process)==thread && process==pid && IsWindowVisible(window) && !IsIconic(window);
        }
        bool IsReady() {
            var info=new GuiInfo{size=Marshal.SizeOf(typeof(GuiInfo))};
            return ValidWindow() && GetForegroundWindow()==window && GetGUIThreadInfo(thread,ref info) &&
                info.active==window && info.focus==focus && info.menu==IntPtr.Zero && CanPaste(focus);
        }
        static bool Released() {
            foreach(int key in new[]{0x10,0x11,0x12,0x5B,0x5C,0x0D,0x50,0x01})
                if((GetAsyncKeyState(key)&0x8000)!=0) return false;
            return true;
        }
        static Input Key(ushort key,bool up) {
            var input=new Input{type=1};input.data.key=new KeyInput{code=key,flags=up?2u:0u};return input;
        }
        static bool Paste() {
            var keys=new[]{Key(0x11,false),Key(0x56,false),Key(0x56,true),Key(0x11,true)};
            int bytes=Marshal.SizeOf(typeof(Input));
            uint sent=SendInput(4,keys,bytes);
            if(sent>0 && sent<4) {
                var release=sent==2?new[]{keys[2],keys[3]}:new[]{keys[3]};
                SendInput((uint)release.Length,release,bytes);
            }
            return sent==4;
        }
        // Never synthesize Enter or read the contents of the user's draft.
        public async Task<string> Insert(Window palette,Window owner,string text,Func<bool> current) {
            IntPtr panel=new WindowInteropHelper(palette).Handle;
            if(panel!=GetForegroundWindow() || !ValidWindow()) return "原窗口已切换，请重新呼出或用复制按钮。";
            uint sequence=CopySource.GetClipboardSequenceNumber();
            // Keep key repeats in this palette until Enter and all modifiers are up.
            for(int i=0;!Released() && i<65;i++) {
                await Task.Delay(20);
                if(!current() || GetForegroundWindow()!=panel) return "焦点已切换，已取消插入。";
            }
            if(!Released()) return "请先松开按键，再重新呼出列表。";
            if(!current() || !ValidWindow() || GetForegroundWindow()!=panel || !SetForegroundWindow(window))
                return "未能返回原输入框，请使用复制按钮。";
            palette.Hide();
            for(int i=0;i<32;i++) {
                await Task.Delay(20);
                if(!current() || GetForegroundWindow()!=window) return "焦点已切换，已取消插入。";
                if(!IsReady() || !Released()) continue;
                return Commit(owner,text,sequence,()=>current() && IsReady() && Released(),Paste);
            }
            return "未确认原输入框，请用右侧复制按钮。";
        }
        internal static string Commit(Window owner,string text,uint sequence,Func<bool> focused,Func<bool> paste) {
            uint written;
            if(!TextClipboard.PublishTracked(owner,text,()=>focused() && sequence==CopySource.GetClipboardSequenceNumber(),false,out written))
                return "焦点或剪贴板已更改，已取消插入。";
            bool ready=focused();
            if(written!=CopySource.GetClipboardSequenceNumber()) return "剪贴板已更新，已取消插入。";
            if(!ready || !paste()) return "已复制，请在目标输入框按 Ctrl + V。";
            return null;
        }
    }
}
