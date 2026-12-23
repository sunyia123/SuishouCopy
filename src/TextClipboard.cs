using System;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Interop;

namespace ReplyCopy {
    // Publish Unicode text immediately, without delayed OLE rendering or a second flush.
    internal static class TextClipboard {
        const uint UnicodeText=13, Moveable=2;
        [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern uint RegisterClipboardFormat(string name);
        internal static readonly uint Html=RegisterClipboardFormat("HTML Format");
        [DllImport("user32.dll")] static extern bool OpenClipboard(IntPtr owner);
        [DllImport("user32.dll")] static extern bool CloseClipboard();
        [DllImport("user32.dll")] static extern IntPtr GetClipboardOwner();
        [DllImport("user32.dll")] static extern bool EmptyClipboard();
        [DllImport("user32.dll")] static extern IntPtr SetClipboardData(uint format, IntPtr handle);
        [DllImport("kernel32.dll")] static extern IntPtr GlobalAlloc(uint flags, UIntPtr bytes);
        [DllImport("kernel32.dll")] static extern IntPtr GlobalLock(IntPtr handle);
        [DllImport("kernel32.dll")] static extern bool GlobalUnlock(IntPtr handle);
        [DllImport("kernel32.dll")] static extern IntPtr GlobalFree(IntPtr handle);

        static IntPtr Buffer(byte[] data) {
            IntPtr handle=GlobalAlloc(Moveable,(UIntPtr)(uint)data.Length);
            if (handle==IntPtr.Zero) throw new ExternalException("没有足够内存。");
            try {
                IntPtr ptr=GlobalLock(handle);
                if (ptr==IntPtr.Zero) throw new ExternalException("无法写入正文。");
                try { Marshal.Copy(data,0,ptr,data.Length); }
                finally { GlobalUnlock(handle); }
                return handle;
            } catch { GlobalFree(handle); throw; }
        }
        internal static bool PublishTracked(Window window,string body,Func<bool> current,bool rich,out uint written) {
            written=0;
            if(!Publish(window,body,current,rich)) return false;
            // Windows can synthesize additional text formats during CloseClipboard.
            written=CopySource.GetClipboardSequenceNumber();
            return GetClipboardOwner()==new WindowInteropHelper(window).Handle && written==CopySource.GetClipboardSequenceNumber();
        }
        internal static bool Publish(Window window,string body,Func<bool> current,bool rich=false) {
            if (String.IsNullOrWhiteSpace(body) || !current()) return false;
            IntPtr hwnd=new WindowInteropHelper(window).EnsureHandle();
            if (hwnd==IntPtr.Zero) throw new ExternalException("窗口未就绪。");
            IntPtr handle=Buffer(Encoding.Unicode.GetBytes(body+"\0")), formatted=IntPtr.Zero;
            try {
                if (rich && Html!=0) {
                    // Fall back to the exact Markdown when a fragment cannot be rendered.
                    try {
                        byte[] html=MarkdownBody.Format(body);
                        if (html!=null) formatted=Buffer(html);
                    } catch (Exception ex) { System.Diagnostics.Debug.WriteLine(ex.GetType().Name); }
                }
                if (!OpenClipboard(hwnd)) throw new ExternalException("剪贴板正忙。");
                try {
                    // Recheck after acquiring the clipboard to avoid overwriting a newer copy.
                    if (!current()) return false;
                    if (!EmptyClipboard() || SetClipboardData(UnicodeText,handle)==IntPtr.Zero)
                        throw new ExternalException("未能更新剪贴板。");
                    handle=IntPtr.Zero;
                    if (formatted!=IntPtr.Zero && SetClipboardData(Html,formatted)!=IntPtr.Zero) formatted=IntPtr.Zero;
                    return true;
                } finally { CloseClipboard(); }
            } finally {
                if (handle!=IntPtr.Zero) GlobalFree(handle);
                if (formatted!=IntPtr.Zero) GlobalFree(formatted);
            }
        }
    }
}
