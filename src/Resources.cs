using System;
using System.Drawing;
using System.IO;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media.Imaging;

namespace ReplyCopy {
    internal static class Resources {
        // Compressed managed resources are read directly into memory on demand.
        internal static Stream Open(string name) {
            var stream=typeof(Resources).Assembly.GetManifestResourceStream(name+".deflate");
            if(stream==null) throw new FileNotFoundException(name);
            return new DeflateStream(stream,CompressionMode.Decompress);
        }
        internal static byte[] Read(string name) {
            using(var data=new MemoryStream())
            using(var stream=Open(name)) {
                stream.CopyTo(data);
                return data.ToArray();
            }
        }

        // The native executable already carries the multi-resolution application icon.
        [DllImport("shell32.dll",CharSet=CharSet.Unicode,ExactSpelling=true)]
        static extern int SHDefExtractIconW(string file,int index,uint flags,out IntPtr large,IntPtr small,uint size);
        [DllImport("user32.dll")] static extern bool DestroyIcon(IntPtr icon);
        internal static Icon LoadIcon(int pixels) {
            IntPtr handle;
            if(SHDefExtractIconW(typeof(Resources).Assembly.Location,0,0,out handle,IntPtr.Zero,(uint)pixels)!=0 || handle==IntPtr.Zero)
                return (Icon)SystemIcons.Application.Clone();
            try {
                using(var icon=Icon.FromHandle(handle)) return (Icon)icon.Clone();
            } finally { DestroyIcon(handle); }
        }
        internal static BitmapSource WindowIcon() {
            using(var icon=LoadIcon(64)) {
                var bitmap=Imaging.CreateBitmapSourceFromHIcon(icon.Handle,Int32Rect.Empty,BitmapSizeOptions.FromEmptyOptions());
                bitmap.Freeze();
                return bitmap;
            }
        }
    }
}
