using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ReplyCopy {
    internal sealed class Options {
        public const int DefaultCount=100;
        public int Count=DefaultCount, MB=128, PopupWidth, PopupHeight;
        public string Folder=DefaultFolder();
        public bool Paused;
        public bool FilterGemini=true,RichMarkdown=true;
        public static readonly int[] Counts={10,20,30,50,100,200};
        public static readonly int[] Sizes={32,64,128,256,512};
        public static string DefaultFolder() {
            var disk=DriveInfo.GetDrives().Where(d=>d.DriveType==DriveType.Fixed && d.Name[0]!='C' && d.IsReady)
                .OrderBy(d=>d.Name[0]=='D'?0:1).FirstOrDefault();
            return disk==null ? "" : Path.Combine(disk.Name,"随手复制","暂存");
        }
        static string Config { get { return Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"随手复制设置.ini"); } }
        public static Options Read() { return ReadFrom(Config); }
        internal static Options ReadFrom(string location) {
            var result=new Options();
            try {
                if (!File.Exists(location) || new FileInfo(location).Length>4096) return result;
                foreach (string line in File.ReadAllLines(location,Encoding.UTF8)) {
                    var pair=line.Split(new[]{'='},2);
                    if (pair.Length!=2) continue;
                    int n;
                    if (pair[0]=="Count" && Int32.TryParse(pair[1],out n) && Counts.Contains(n)) result.Count=n;
                    if (pair[0]=="MB" && Int32.TryParse(pair[1],out n) && Sizes.Contains(n)) result.MB=n;
                    if (pair[0]=="PopupWidth" && Int32.TryParse(pair[1],out n) && n>=346 && n<=32768) result.PopupWidth=n;
                    if (pair[0]=="PopupHeight" && Int32.TryParse(pair[1],out n) && n>=202 && n<=32768) result.PopupHeight=n;
                    if (pair[0]=="Folder" && IsLocal(pair[1])) result.Folder=Path.GetFullPath(pair[1]);
                    if (pair[0]=="FilterGemini") result.FilterGemini=pair[1]!="0";
                    if (pair[0]=="RichMarkdown") result.RichMarkdown=pair[1]!="0";
                    if (pair[0]=="Paused") result.Paused=pair[1]=="1";
                }
            } catch {}
            return result;
        }
        internal static bool IsLocal(string path) {
            if (String.IsNullOrWhiteSpace(path) || path.Length<3 || !Char.IsLetter(path[0]) ||
                path[1]!=':' || (path[2]!='\\' && path[2]!='/') || path.IndexOfAny(new[]{'\r','\n','*','?','"','|','<','>'})>=0) return false;
            return path.IndexOf(':',2)<0;
        }
        public static string CheckFolder(string path) {
            if (!IsLocal(path)) throw new IOException("请选择本机磁盘上的暂存目录。");
            var full=Path.GetFullPath(path);
            if (new DriveInfo(Path.GetPathRoot(full)).DriveType!=DriveType.Fixed)
                throw new IOException("暂存盘不可用，请选择本机固定磁盘。");
            if (File.Exists(full)) throw new IOException("请选择文件夹。");
            return full;
        }
        public void Save() { SaveTo(Config); }
        internal void SaveTo(string location) {
            // Only these preferences are written. Clipboard data never enters this file.
            string temp=location+"."+Guid.NewGuid().ToString("N")+".tmp";
            File.WriteAllLines(temp,new[]{"Count="+Count,"MB="+MB,"Folder="+Folder,"Paused="+(Paused?"1":"0"),
                "PopupWidth="+PopupWidth,"PopupHeight="+PopupHeight,
                "FilterGemini="+(FilterGemini?"1":"0"),"RichMarkdown="+(RichMarkdown?"1":"0")},new UTF8Encoding(true));
            if (File.Exists(location)) File.Replace(temp,location,null); else File.Move(temp,location);
        }
    }

    internal sealed class Clip {
        public DateTime When=DateTime.Now;
        public string Source="",Body="";
        public Candidate[] Files=new Candidate[0];
        // Keep one representation. Only expand a compressed image for preview or replay.
        byte[] raw, packed;
        BitmapSource thumbnail;
        public byte[] Pixels {
            get {
                if(packed==null) return raw;
                var bytes=new byte[W*H*4];
                using(var input=new MemoryStream(packed,false))
                using(var decoder=new DeflateStream(input,CompressionMode.Decompress)) {
                    for(int at=0;at<bytes.Length;) {
                        int n=decoder.Read(bytes,at,bytes.Length-at);
                        if(n==0) throw new InvalidDataException("图片数据不完整。");
                        at+=n;
                    }
                }
                return bytes;
            }
            set {raw=value;packed=null;thumbnail=null;}
        }
        void CompactImage() {
            // Skip small icons and very large bitmaps to bound work on the clipboard thread.
            if(raw.Length<256*1024 || raw.Length>16*1024*1024) return;
            using(var output=new MemoryStream()) {
                using(var encoder=new DeflateStream(output,CompressionLevel.Fastest,true)) {
                    const int sample=128*1024;
                    encoder.Write(raw,0,sample);
                    if(output.Length>sample*0.85) return;
                    encoder.Write(raw,sample,raw.Length-sample);
                }
                if(output.Length+65536>=raw.Length*0.9) return;
                thumbnail=Picture(92);
                packed=output.ToArray();
                raw=null;
            }
        }
        public bool Markdown;
        public int W,H;
        public bool IsPicture {get {return raw!=null || packed!=null;}}
        public string Kind { get { return IsPicture?"图片":Files.Length==0?"文字":Body.Length==0?"文件":"正文和文件"; } }
        public long Cost {
            get {return 768L+2L*(Source.Length+Body.Length)+Files.Sum(f=>256L+2L*(f.Path.Length+f.Alias.Length))+
                (packed!=null?packed.LongLength+65536L:raw!=null?raw.LongLength+24576L:0L);}
        }
        public string Caption {
            get {
                if (IsPicture) return W+" × "+H+" 像素";
                if (Body.Length>0) return Body.Substring(0,Math.Min(140,Body.Length)).Replace("\r","").Replace("\n"," ").Trim();
                return Files.Length==0?"":Files[0].Name+(Files.Length>1?" 等 "+Files.Length+" 个文件":"");
            }
        }
        public bool Matches(int tab,string term) {
            if ((tab==1 && Body.Length==0)||(tab==2 && !IsPicture)||(tab==3 && Files.Length==0)) return false;
            return term.Length==0 || Source.IndexOf(term,StringComparison.OrdinalIgnoreCase)>=0 ||
                Body.IndexOf(term,StringComparison.OrdinalIgnoreCase)>=0 || (IsPicture && Caption.Contains(term)) ||
                Files.Any(f=>f.Path.IndexOf(term,StringComparison.OrdinalIgnoreCase)>=0 || f.Alias.IndexOf(term,StringComparison.OrdinalIgnoreCase)>=0);
        }
        public bool Same(Clip other) {
            if (other.W!=W || other.H!=H || Files.Length!=other.Files.Length || other.Body!=Body || IsPicture!=other.IsPicture) return false;
            for (int n=0;n<Files.Length;n++)
                if (Files[n].Path!=other.Files[n].Path || Files[n].Alias!=other.Files[n].Alias) return false;
            if (IsPicture) {
                bool encoded=packed!=null && other.packed!=null;
                var a=encoded?packed:Pixels;
                var b=encoded?other.packed:other.Pixels;
                if(a.Length!=b.Length) return false;
                for (int i=a.Length-1;i>=0;i--) if (a[i]!=b[i]) return false;
            }
            return true;
        }
        public BitmapSource Picture(int edge=0) {
            if (!IsPicture) return null;
            if(edge==92 && thumbnail!=null) return thumbnail;
            int w=W,h=H;
            byte[] data=Pixels;
            if (edge>0 && Math.Max(W,H)>edge) {
                double scale=(double)edge/Math.Max(W,H);
                w=Math.Max(1,(int)(W*scale)); h=Math.Max(1,(int)(H*scale));
                var original=data;
                data=new byte[w*h*4];
                for (int y=0;y<h;y++) for (int x=0;x<w;x++)
                    Buffer.BlockCopy(original,((int)((long)y*H/h)*W+(int)((long)x*W/w))*4,data,(y*w+x)*4,4);
            }
            BitmapSource result=BitmapSource.Create(w,h,96,96,PixelFormats.Bgra32,null,data,w*4);
            result.Freeze(); return result;
        }
        public static Clip Image(BitmapSource bitmap,string source,long budget) {
            if (bitmap==null) return null;
            int w=bitmap.PixelWidth,h=bitmap.PixelHeight;
            if (w<1 || h<1 || w>32768 || h>32768 || (long)w*h*4+32768>Math.Min(budget,128L*1024*1024)) return null;
            var converted=bitmap.Format==PixelFormats.Bgra32 ? bitmap : new FormatConvertedBitmap(bitmap,PixelFormats.Bgra32,null,0);
            byte[] data=new byte[w*h*4];
            converted.CopyPixels(data,w*4,0);
            var clip=new Clip{W=w,H=h,Pixels=data,Source=source};
            clip.CompactImage();
            return clip;
        }
    }

    internal sealed class History {
        internal readonly List<Clip> Items=new List<Clip>();
        internal Options Preferences;
        internal long Used;
        internal long Budget {get {return Preferences.MB*1024L*1024;}}
        internal event Action Changed;
        internal History(Options options) { Preferences=options; }
        public void Add(Clip clip) {
            if (Preferences.Paused || clip==null || clip.Cost>Budget || (clip.Body.Length==0 && !clip.IsPicture && clip.Files.Length==0)) return;
            var existing=Items.FirstOrDefault(i=>i.Same(clip));
            if (existing!=null) Items.Remove(existing);
            Items.Insert(0,clip);
            Prune();
        }
        public void AddText(string body,string source,IEnumerable<Candidate> files=null,bool markdown=false) {
            if (Preferences.Paused || body.Length>1000000) return;
            Add(new Clip { Body=body, Source=source, Markdown=markdown, Files=files==null ? new Candidate[0] : files.Take(80).Select(f=>f.Clone()).ToArray() });
        }
        public void Remove(Clip item) {Items.Remove(item); Prune();}
        public void Clear() { Items.Clear(); Prune(); }
        public void Prune() {
            Used=Items.Sum(i=>i.Cost);
            while (Items.Count>0 && (Items.Count>Preferences.Count || Used>Budget)) {
                Used-=Items.Last().Cost;
                Items.RemoveAt(Items.Count-1);
            }
            if (Changed!=null) Changed();
        }
    }
}
