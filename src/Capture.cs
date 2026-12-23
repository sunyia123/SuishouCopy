using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media.Imaging;

namespace ReplyCopy {
    // Never deserialize arbitrary clipboard objects. Only accept bounded, expected formats.
    internal static class Capture {
        [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern uint RegisterClipboardFormat(string name);
        [DllImport("user32.dll")] static extern bool IsClipboardFormatAvailable(uint id);
        [DllImport("user32.dll")] static extern bool OpenClipboard(IntPtr owner);
        [DllImport("user32.dll")] static extern bool CloseClipboard();
        [DllImport("user32.dll")] static extern IntPtr GetClipboardData(uint id);
        [DllImport("kernel32.dll")] static extern UIntPtr GlobalSize(IntPtr handle);
        [DllImport("kernel32.dll")] static extern IntPtr GlobalLock(IntPtr handle);
        [DllImport("kernel32.dll")] static extern bool GlobalUnlock(IntPtr handle);
        static readonly uint Exclude=RegisterClipboardFormat("ExcludeClipboardContentFromMonitorProcessing"),
            Allow=RegisterClipboardFormat("CanIncludeInClipboardHistory"),
            Ignore=RegisterClipboardFormat("Clipboard Viewer Ignore"),
            Private=RegisterClipboardFormat("Deleted with KeePass"),
            Png=RegisterClipboardFormat("PNG"), MimePng=RegisterClipboardFormat("image/png");
        static readonly string[] Managers={"keepass","bitwarden","1password","enpass","dashlane","lastpass","protonpass","roboform","keeperpassword"};
        static byte[] Read(uint format,int limit,int max=Int32.MaxValue) {
            if (!OpenClipboard(IntPtr.Zero)) throw new ExternalException("剪贴板忙。");
            try {
                IntPtr handle=GetClipboardData(format);
                if (handle==IntPtr.Zero) return null;
                ulong n=GlobalSize(handle).ToUInt64();
                if (n==0 || n>(ulong)max) return null;
                IntPtr ptr=GlobalLock(handle);
                if (ptr==IntPtr.Zero) return null;
                try {
                    var buffer=new byte[(int)Math.Min(n,(ulong)limit)];
                    Marshal.Copy(ptr,buffer,0,buffer.Length);
                    return buffer;
                } finally {GlobalUnlock(handle);}
            } finally {CloseClipboard();}
        }
        public static bool IsPrivate(string source) {
            if (Managers.Any(m=>source.StartsWith(m,StringComparison.OrdinalIgnoreCase)) ||
                IsClipboardFormatAvailable(Exclude) || IsClipboardFormatAvailable(Ignore) || IsClipboardFormatAvailable(Private)) return true;
            if (!IsClipboardFormatAvailable(Allow)) return false;
            var value=Read(Allow,4);
            return value==null || value.Length!=4 || BitConverter.ToUInt32(value,0)!=1;
        }
        internal static bool HasHtml { get { return IsClipboardFormatAvailable(TextClipboard.Html); } }
        internal static string HtmlHeader() {
            if (!HasHtml) return null;
            byte[] data=Read(TextClipboard.Html,4096);
            return data==null?null:System.Text.Encoding.UTF8.GetString(data);
        }
        internal static string ReadText() {
            if (!IsClipboardFormatAvailable(13)) return null;
            byte[] bytes=Read(13,2000002,2000032);
            if (bytes==null) return null;
            var text=System.Text.Encoding.Unicode.GetString(bytes,0,bytes.Length & ~1);
            int end=text.IndexOf('\0');
            if (end>=0) text=text.Substring(0,end);
            return text.Length==0 || text.Length>1000000?null:text;
        }
        internal static bool HasFiles { get { return IsClipboardFormatAvailable(15); } }
        internal static bool HasImage { get { return IsClipboardFormatAvailable(2) || IsClipboardFormatAvailable(8) ||
            IsClipboardFormatAvailable(17) || IsClipboardFormatAvailable(Png) || IsClipboardFormatAvailable(MimePng); } }
        public static Clip ReadImage(string source,long budget) {
            uint format=IsClipboardFormatAvailable(Png)?Png:MimePng;
            if (IsClipboardFormatAvailable(format)) {
                byte[] bytes=Read(format,32*1024*1024,32*1024*1024);
                if (bytes!=null && bytes.Length>=33 && bytes[0]==137 && bytes[1]==80 && bytes[2]==78 && bytes[3]==71) {
                    long w=0,h=0;
                    for (int n=0;n<4;n++) { w=w*256+bytes[16+n]; h=h*256+bytes[20+n]; }
                    if (w==0 || h==0 || w>32768 || h>32768 || w*h*4>Math.Min(budget,128L*1024*1024)) return null;
                    using (var stream=new MemoryStream(bytes,false))
                        return Clip.Image(new PngBitmapDecoder(stream,BitmapCreateOptions.PreservePixelFormat,BitmapCacheOption.OnLoad).Frames[0],source,budget);
                }
            }
            if (IsClipboardFormatAvailable(8)) {
                var head=Read(8,40);
                if (head==null || head.Length<12 || BitConverter.ToUInt32(head,0)<40) return null;
                long w=Math.Abs((long)BitConverter.ToInt32(head,4)),h=Math.Abs((long)BitConverter.ToInt32(head,8));
                if (w>32768 || h>32768 || w*h*4>Math.Min(budget,128L*1024*1024)) return null;
            }
            return Clip.Image(Clipboard.GetImage(),source,budget);
        }
        public static void StoreOther(History history,string source,uint sequence) {
            if (history.Preferences.Paused || CopySource.GetClipboardSequenceNumber()!=sequence) return;
            Clip item=null;
            if (HasFiles) {
                var files=Clipboard.GetFileDropList();
                if (files.Count==0 || files.Count>80) return;
                var paths=files.Cast<string>().Distinct(StringComparer.OrdinalIgnoreCase).Where(Reply.Allowed).ToArray();
                if (paths.Length!=files.Count) return; // do not silently replay an incomplete group
                item=new Clip {Source=source,Files=paths.Select(p=>new Candidate {Path=p,Chosen=true}).ToArray()};
            } else if (HasImage) item=ReadImage(source,history.Budget);
            else {
                string text=ReadText();
                if (text==null) return;
                item=new Clip {Source=source,Body=text};
            }
            if (item!=null && CopySource.GetClipboardSequenceNumber()==sequence) history.Add(item);
        }
        public static void RestoreImage(Clip item) {
            var image=item.Picture();
            if (image==null) return;
            using (var stream=new MemoryStream()) {
                var encoder=new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(image));
                encoder.Save(stream); stream.Position=0;
                var data=new DataObject();
                data.SetImage(image);
                data.SetData("PNG",stream,false);
                Clipboard.SetDataObject(data,true);
            }
        }
    }
}
